namespace Laim.Backup.ProtonDrive.Results
{
    /// <summary>
    /// Represents a completed Proton Drive backup upload.
    /// </summary>
    public sealed record BackupUploadResult
    (
        string LocalFilePath,
        string RemoteDirectory,
        string RemoteFilePath,
        long LocalFileSize,
        bool Verified,
        DateTimeOffset UploadedAtUtc
    );
}
