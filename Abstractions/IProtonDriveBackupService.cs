using Laim.Backup.ProtonDrive.Results;

namespace Laim.Backup.ProtonDrive.Abstractions
{
    /// <summary>
    /// Provides Proton Drive backup upload behaviour.
    /// </summary>
    public interface IProtonDriveBackupService
    {
        /// <summary>
        /// Gets whether Proton Drive backup uploads are enabled.
        /// </summary>
        bool Enabled { get; }

        /// <summary>
        /// Uploads the supplied file to the configured Proton Drive directory.
        /// </summary>
        Task<BackupUploadResult> UploadAsync(string filePath, CancellationToken cancellationToken = default);

        /// <summary>
        /// Converts /my-files/Database/file.zip into something useful in the email/notification.
        /// </summary>
        string FormatProtonDriveLocation(string remoteFilePath);
    }
}
