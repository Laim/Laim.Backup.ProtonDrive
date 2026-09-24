using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Laim.Backup.ProtonDrive.Internal;
using Laim.Backup.ProtonDrive.Abstractions;
using Laim.Backup.ProtonDrive.Options;
using Laim.Backup.ProtonDrive.Results;

namespace Laim.Backup.ProtonDrive.Services
{
    /// <summary>
    /// Uploads backup files to Proton Drive using Proton's official CLI.
    /// </summary>
    internal sealed class ProtonDriveBackupService : IProtonDriveBackupService
    {
        private static readonly SemaphoreSlim UploadLock = new(1, 1);

        private readonly ProtonDriveCli _cli;
        private readonly ProtonDriveBackupOptions _options;
        private readonly ILogger<ProtonDriveBackupService> _logger;

        public ProtonDriveBackupService(ProtonDriveCli cli, IOptions<ProtonDriveBackupOptions> options, ILogger<ProtonDriveBackupService> logger)
        {
            _cli = cli;
            _options = options.Value;
            _logger = logger;
        }

        /// <inheritdoc />
        public bool Enabled => _options.Enabled;

        /// <inheritdoc />
        public async Task<BackupUploadResult> UploadAsync(string filePath, CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled)
            {
                throw new InvalidOperationException("Proton Drive backups are disabled.");
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("A backup file path is required.", nameof(filePath));
            }

            string fullPath = Path.GetFullPath(filePath);

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("The backup file does not exist.", fullPath);
            }

            ValidateOptions();

            await UploadLock.WaitAsync(cancellationToken);

            try
            {
                string remoteDirectory = await EnsureRemoteDirectoryAsync(cancellationToken);
                FileInfo file = new(fullPath);

                _logger.LogInformation("Uploading backup {FileName} ({FileSize} bytes) to Proton Drive {RemoteDirectory}", file.Name, file.Length, remoteDirectory);

                int highestLoggedUploadPercent = 0;
                object uploadProgressLock = new();

                void LogUploadProgress(string cliOutput)
                {
                    foreach (Match match in Regex.Matches(cliOutput, @"(?<!\d)(?<percent>\d{1,3})(?:\.\d+)?\s*%"))
                    {
                        if (!int.TryParse(match.Groups["percent"].Value, out int reportedPercent))
                        {
                            continue;
                        }

                        int completedBucket = Math.Clamp(reportedPercent, 0, 100) / 10 * 10;
                        if (completedBucket < 10)
                        {
                            continue;
                        }

                        lock (uploadProgressLock)
                        {
                            while (highestLoggedUploadPercent + 10 <= completedBucket)
                            {
                                highestLoggedUploadPercent += 10;
                                _logger.LogInformation(
                                    "{UploadProgressBar} - uploaded {UploadProgressPercent}%",
                                    BuildUploadProgressBar(highestLoggedUploadPercent),
                                    highestLoggedUploadPercent);
                            }
                        }
                    }
                }

                await _cli.RunWithProgressAsync(
                    [
                        "filesystem",
                        "upload",
                        "--skip-thumbnails",
                        "-f",
                        _options.FileConflictStrategy,
                        fullPath,
                        remoteDirectory
                    ],
                    LogUploadProgress,
                    cancellationToken);

                // A successful process exit is authoritative even if the CLI did not render a final 100% frame
                // before replacing its progress line with the completion message.
                lock (uploadProgressLock)
                {
                    if (highestLoggedUploadPercent < 100)
                    {
                        highestLoggedUploadPercent = 100;
                        _logger.LogInformation(
                            "{UploadProgressBar} - uploaded {UploadProgressPercent}%",
                            BuildUploadProgressBar(100),
                            100);
                    }
                }

                bool verified = !_options.VerifyUpload ||
                    await VerifyUploadedFileAsync(remoteDirectory, file.Name, file.Length, cancellationToken);

                if (!verified)
                {
                    throw new InvalidOperationException($"Proton Drive reported that '{file.Name}' uploaded, but it could not be verified in '{remoteDirectory}'.");
                }

                string remoteFilePath = JoinRemotePath(remoteDirectory, file.Name);

                BackupUploadResult result = new(fullPath, remoteDirectory, remoteFilePath, file.Length, verified, DateTimeOffset.UtcNow);

                _logger.LogInformation("Backup uploaded and verified at {RemoteFilePath}", remoteFilePath);

                return result;
            }
            finally
            {
                UploadLock.Release();
            }
        }

        /// <inheritdoc />
        public string FormatProtonDriveLocation(string remoteFilePath)
        {
            string path = remoteFilePath.Trim();

            if (path.StartsWith("/my-files/", StringComparison.OrdinalIgnoreCase))
            {
                path = path["/my-files/".Length..];
            }
            else
            {
                path = path.TrimStart('/');
            }

            return $"My files > {path.Replace("/", " > ")}";
        }

        /// <summary>
        /// Creates the configured remote folder if it does not already exist.
        /// </summary>
        private async Task<string> EnsureRemoteDirectoryAsync(CancellationToken cancellationToken)
        {
            string currentPath = NormalizeRemotePath(_options.RemoteRoot);
            string folderPath = _options.RemoteFolder.Trim().Trim('/');

            // Check the root first.  This is also a useful auth/session check and means we don't
            // accidentally treat an auth failure as "folder doesn't exist".
            await ListDirectoryAsync(currentPath, cancellationToken);

            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return currentPath;
            }

            string[] segments = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (string segment in segments)
            {
                if (segment == "." || segment == "..")
                {
                    throw new InvalidOperationException("ProtonDriveBackup:RemoteFolder cannot contain '.' or '..' path segments.");
                }

                ProtonDriveCliResult directoryListing = await ListDirectoryAsync(currentPath, cancellationToken);

                bool exists;

                try
                {
                    exists = ProtonDriveJsonReader.ContainsFolder(directoryListing.StandardOutput, segment);
                }
                catch (JsonException ex)
                {
                    throw new InvalidOperationException($"Proton Drive returned invalid JSON while checking '{currentPath}'.", ex);
                }

                if (!exists)
                {
                    _logger.LogInformation("Creating Proton Drive backup folder {FolderName} under {ParentPath}", segment, currentPath);

                    await _cli.RunAsync(["filesystem", "create-folder",  currentPath, segment], cancellationToken);
                }

                currentPath = JoinRemotePath(currentPath, segment);
            }

            return currentPath;
        }

        /// <summary>
        /// Lists a Proton Drive directory.
        /// </summary>
        private async Task<ProtonDriveCliResult> ListDirectoryAsync(string remotePath, CancellationToken cancellationToken)
        {
            try
            {
                return await _cli.RunAsync(
                    new string[]
                    {
                        "filesystem",
                        "list",
                        "-j",
                        remotePath
                    },
                    cancellationToken);
            }
            catch (InvalidOperationException ex) when (ContainsAuthenticationFailure(ex.Message))
            {
                throw new InvalidOperationException(
                    "The Proton Drive CLI is not authenticated, or its saved session is unavailable. Run 'proton-drive auth login' using the same persistent CLI state as the app.",
                    ex);
            }
        }

        /// <summary>
        /// Checks the uploaded file exists in Proton Drive after the upload command has completed.
        /// </summary>
        private async Task<bool> VerifyUploadedFileAsync(string remoteDirectory, string fileName, long fileSize, CancellationToken cancellationToken)
        {
            ProtonDriveCliResult listResult = await ListDirectoryAsync(remoteDirectory, cancellationToken);

            try
            {
                return ProtonDriveJsonReader.ContainsFile(listResult.StandardOutput, fileName, fileSize);
            }
            catch (JsonException exception)
            {
                _logger.LogWarning(exception, "Could not parse Proton Drive JSON while verifying {FileName}", fileName);
                return false;
            }
        }

        /// <summary>
        /// Validates configured options before starting an upload.
        /// </summary>
        private void ValidateOptions()
        {
            string[] conflictStrategies = new string[] { "merge", "keep-both", "replace", "skip" };

            if (!conflictStrategies.Contains(_options.FileConflictStrategy, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"ProtonDriveBackup:FileConflictStrategy must be one of: {string.Join(", ", conflictStrategies)}.");
            }

            if (string.IsNullOrWhiteSpace(_options.RemoteRoot))
            {
                throw new InvalidOperationException("ProtonDriveBackup:RemoteRoot has not been configured.");
            }

            if (string.IsNullOrWhiteSpace(_options.ExecutablePath))
            {
                throw new InvalidOperationException("ProtonDriveBackup:ExecutablePath has not been configured.");
            }
        }

        /// <summary>
        /// Builds a ten-character upload progress bar for the structured backup log.
        /// </summary>
        private static string BuildUploadProgressBar(int percent)
        {
            int completedSegments = Math.Clamp(percent, 0, 100) / 10;
            return $"[{new string('x', completedSegments)}{new string('.', 10 - completedSegments)}]";
        }

        private static bool ContainsAuthenticationFailure(string value)
        {
            return value.Contains("auth", StringComparison.OrdinalIgnoreCase) ||
                   value.Contains("login", StringComparison.OrdinalIgnoreCase) ||
                   value.Contains("session", StringComparison.OrdinalIgnoreCase) ||
                   value.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
                   value.Contains("unauthorized", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeRemotePath(string path)
        {
            string normalized = "/" + path.Trim().Trim('/');
            return normalized == "/" ? "/" : normalized;
        }

        private static string JoinRemotePath(string parent, string child)
        {
            return $"{parent.TrimEnd('/')}/{child.Trim('/')}";
        }
    }
}
