using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Laim.Backup.ProtonDrive.Abstractions;
using Laim.Backup.ProtonDrive.Internal;
using Laim.Backup.ProtonDrive.Options;
using Laim.Backup.ProtonDrive.Services;

namespace Laim.Backup.ProtonDrive
{
    /// <summary>
    /// Provides Proton Drive service collection extensions.
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Adds Proton Drive backup services.
        /// </summary>
        public static IServiceCollection AddProtonDriveBackup(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<ProtonDriveBackupOptions>(configuration.GetSection(ProtonDriveBackupOptions.SectionName));

            services.AddSingleton<ProtonDriveCli>();
            services.AddSingleton<IProtonDriveBackupService, ProtonDriveBackupService>();

            return services;
        }
    }
}
