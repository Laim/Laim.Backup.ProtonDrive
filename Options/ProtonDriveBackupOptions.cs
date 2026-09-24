namespace Laim.Backup.ProtonDrive.Options
{
    /// <summary>
    /// Provides configuration for Proton Drive backup uploads.
    /// </summary>
    public sealed class ProtonDriveBackupOptions
    {
        public const string SectionName = "ProtonDriveBackup";

        /// <summary>
        /// Enables Proton Drive backup uploads.
        /// </summary>
        public bool Enabled { get; set; } = false;

        /// <summary>
        /// Path to Proton's official proton-drive CLI.
        /// </summary>
        public string ExecutablePath { get; set; } = "proton-drive";

        /// <summary>
        /// Root directory in Proton Drive.  /my-files is the normal location.
        /// </summary>
        public string RemoteRoot { get; set; } = "/my-files";

        /// <summary>
        /// Directory created underneath RemoteRoot for this application.
        /// Nested paths such as Backups/WLS Database also work.
        /// </summary>
        public string RemoteFolder { get; set; } = "Database Backups";

        /// <summary>
        /// File conflict behaviour passed to Proton Drive.
        /// Valid values are merge, keep-both, replace and skip.
        /// </summary>
        public string FileConflictStrategy { get; set; } = "replace";

        /// <summary>
        /// Lists the remote directory after upload to make sure the file is actually there.
        /// </summary>
        public bool VerifyUpload { get; set; } = true;

        /// <summary>
        /// Optional Proton Drive CLI cache/data directory.
        /// This should be persistent when the app runs in Docker.
        /// </summary>
        public string? CacheDirectory { get; set; }

        /// <summary>
        /// Optional credentials store used by the Proton Drive CLI.
        /// For Docker I use pass rather than putting the Proton password anywhere in config.
        /// </summary>
        public string? CredentialsStore { get; set; }
    }
}
