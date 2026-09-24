using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Laim.Backup.ProtonDrive.Options;

namespace Laim.Backup.ProtonDrive.Internal
{
    /// <summary>
    /// Runs commands against Proton's official Proton Drive CLI.
    /// </summary>
    
    // NOTE: There is probably a better way of doing this?  But this does work from the testing I've done against WLS, GLS and the OUS-Template
    // and I'm happy with the performance so should be gud
    internal sealed class ProtonDriveCli
    {
        private readonly ProtonDriveBackupOptions _options;
        private readonly ILogger<ProtonDriveCli> _logger;

        public ProtonDriveCli(IOptions<ProtonDriveBackupOptions> options, ILogger<ProtonDriveCli> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        /// <summary>
        /// Runs a Proton Drive CLI command and throws if it fails.
        /// </summary>
        public Task<ProtonDriveCliResult> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
        {
            return RunAsync(arguments, true, null, false, cancellationToken);
        }

        /// <summary>
        /// Runs a Proton Drive CLI command and optionally streams its output while retaining the full result.
        /// </summary>
        public Task<ProtonDriveCliResult> RunAsync(IEnumerable<string> arguments, Action<string> outputReceived, CancellationToken cancellationToken)
        {
            return RunAsync(arguments, true, outputReceived, false, cancellationToken);
        }

        /// <summary>
        /// Runs a Proton Drive CLI command inside a pseudo terminal and streams its output.
        /// Proton only renders transfer progress when stdout is a TTY, so uploads need this path if we want real percentages.
        /// </summary>
        public Task<ProtonDriveCliResult> RunWithProgressAsync(IEnumerable<string> arguments, Action<string> outputReceived, CancellationToken cancellationToken)
        {
            return RunAsync(arguments, true, outputReceived, true, cancellationToken);
        }

        /// <summary>
        /// Runs a Proton Drive CLI command.
        /// </summary>
        public Task<ProtonDriveCliResult> RunAsync(IEnumerable<string> arguments, bool throwOnFailure, CancellationToken cancellationToken)
        {
            return RunAsync(arguments, throwOnFailure, null, false, cancellationToken);
        }

        /// <summary>
        /// Runs a Proton Drive CLI command and optionally streams its output while retaining the full result.
        /// </summary>
        private async Task<ProtonDriveCliResult> RunAsync(IEnumerable<string> arguments, bool throwOnFailure, Action<string>? outputReceived, bool usePseudoTerminal, CancellationToken cancellationToken)
        {
            List<string> argumentList = arguments.ToList();
            ProcessStartInfo startInfo = usePseudoTerminal
                ? CreatePseudoTerminalStartInfo(argumentList)
                : CreateDirectStartInfo(argumentList);

            ApplyEnvironment(startInfo);

            using Process process = new()
            {
                StartInfo = startInfo
            };

            _logger.LogDebug("Running Proton Drive CLI command: {Arguments}", string.Join(" ", argumentList));

            try
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException("The Proton Drive CLI process could not be started.");
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                string executable = usePseudoTerminal ? "script" : _options.ExecutablePath;
                throw new InvalidOperationException($"Unable to start '{executable}' while running the Proton Drive CLI.", exception);
            }

            using CancellationTokenRegistration cancellationRegistration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(true);
                    }
                }
                catch
                {
                    // Nothing useful to do here.  The original cancellation is what we care about.
                }
            });

            Task<string> standardOutputTask = ReadStreamAsync(process.StandardOutput, outputReceived, cancellationToken);
            Task<string> standardErrorTask = ReadStreamAsync(process.StandardError, outputReceived, cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            string standardOutput = await standardOutputTask;
            string standardError = await standardErrorTask;

            ProtonDriveCliResult result = new(process.ExitCode, standardOutput, standardError);

            if (!result.IsSuccess && throwOnFailure)
            {
                string error = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;

                throw new InvalidOperationException($"Proton Drive CLI failed with exit code {result.ExitCode}: {error.Trim()}");
            }

            return result;
        }

        /// <summary>
        /// Creates the normal redirected process used for JSON/listing commands where a TTY is not needed.
        /// </summary>
        private ProcessStartInfo CreateDirectStartInfo(IReadOnlyCollection<string> arguments)
        {
            ProcessStartInfo startInfo = CreateBaseStartInfo(_options.ExecutablePath);

            foreach (string argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            return startInfo;
        }

        /// <summary>
        /// Wraps Proton in util-linux 'script'.  The child gets a real pseudo terminal while we can still capture
        /// the copied output and turn Proton's own progress percentages into normal application log entries.
        /// </summary>
        private ProcessStartInfo CreatePseudoTerminalStartInfo(IReadOnlyCollection<string> arguments)
        {
            if (!OperatingSystem.IsLinux())
            {
                throw new PlatformNotSupportedException("Live Proton Drive upload progress requires the Linux util-linux 'script' command.");
            }

            ProcessStartInfo startInfo = CreateBaseStartInfo("script");
            string command = string.Join(" ", new[] { _options.ExecutablePath }.Concat(arguments).Select(QuoteShellArgument));

            // -q: no script start/stop banners
            // -e: return Proton's actual exit code
            // -f: flush each progress redraw immediately instead of buffering it
            // -c: run the supplied command inside the pseudo terminal
            startInfo.ArgumentList.Add("-q");
            startInfo.ArgumentList.Add("-e");
            startInfo.ArgumentList.Add("-f");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(command);
            startInfo.ArgumentList.Add("/dev/null");

            return startInfo;
        }

        private static ProcessStartInfo CreateBaseStartInfo(string executable)
        {
            return new ProcessStartInfo
            {
                FileName = executable,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
        }

        private void ApplyEnvironment(ProcessStartInfo startInfo)
        {
            if (!string.IsNullOrWhiteSpace(_options.CacheDirectory))
            {
                startInfo.Environment["PROTON_DRIVE_CACHE_DIR"] = _options.CacheDirectory;
            }

            if (!string.IsNullOrWhiteSpace(_options.CredentialsStore))
            {
                startInfo.Environment["PROTON_DRIVE_CREDENTIALS_STORE"] = _options.CredentialsStore;
            }
        }

        /// <summary>
        /// Quotes one value for the /bin/sh command used internally by 'script -c'.
        /// We never concatenate an unquoted path/argument into that command.
        /// </summary>
        private static string QuoteShellArgument(string value)
        {
            return $"'{value.Replace("'", "'\\''", StringComparison.Ordinal)}'";
        }

        /// <summary>
        /// Reads a redirected CLI stream while preserving the full output and surfacing progress redraws immediately.
        /// </summary>
        private async Task<string> ReadStreamAsync(StreamReader reader, Action<string>? outputReceived, CancellationToken cancellationToken)
        {
            StringBuilder completeOutput = new();
            StringBuilder fragment = new();
            char[] buffer = new char[256];

            while (true)
            {
                int read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                for (int index = 0; index < read; index++)
                {
                    char character = buffer[index];
                    completeOutput.Append(character);

                    if (character == '\r' || character == '\n')
                    {
                        EmitOutputFragment(fragment, outputReceived);
                        continue;
                    }

                    fragment.Append(character);
                }
            }

            EmitOutputFragment(fragment, outputReceived);
            return completeOutput.ToString();
        }

        /// <summary>
        /// Sends a completed CLI output fragment to the optional observer.
        /// </summary>
        private void EmitOutputFragment(StringBuilder fragment, Action<string>? outputReceived)
        {
            if (fragment.Length == 0)
            {
                return;
            }

            string value = fragment.ToString();
            fragment.Clear();

            if (outputReceived == null)
            {
                return;
            }

            try
            {
                outputReceived(value);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "A Proton Drive CLI output observer failed while processing live command output");
            }
        }
    }
}
