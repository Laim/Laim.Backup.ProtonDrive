namespace Laim.Backup.ProtonDrive.Internal
{
    /// <summary>
    /// Represents the result of a Proton Drive CLI command.
    /// </summary>
    internal sealed record ProtonDriveCliResult(int ExitCode, string StandardOutput, string StandardError)
    {
        public bool IsSuccess => ExitCode == 0;
    }
}
