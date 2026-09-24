# Backup.ProtonDrive
.NET Package for Backing up to Proton Drive

# Project Configuration

## Docker / Dockerfile

To ensure you can registry Proton, you need to modify the Dockerfile to use an entrypoint script that will run some code for key generation.  Copy the `docker-entrypoint.example` file into your main project and rename it to `docker-entrypoint.sh`.

Once you've done that, update your `Dockerfile` to use the entrypoint, for example:

```docker
COPY --from=publish /app/publish .

# copy our proton drive initialisation script
COPY ["OUS.Web/docker-entrypoint.sh", "/app/docker-entrypoint.sh"]

# Strip Windows CRLF line endings if Git has checked the file out that way,
# otherwise Linux can complain that the interpreter doesn't exist.
RUN sed -i 's/\r$//' /app/docker-entrypoint.sh && chmod +x /app/docker-entrypoint.sh

ENTRYPOINT ["/app/docker-entrypoint.sh"]

# run the app 
CMD ["dotnet", "OUS.Web.dll"]
```

## Your Actual Project
Add the following to `Program.cs` or your ServiceCollection

```csharp
services.AddProtonDriveBackup(builder.Configuration);
```

Then in your backup service, add a reference to `IProtonDriveBackupService` and upload the file with the following

```csharp
BackupUploadResult uploadResult = await _protonDriveBackupService.UploadAsync(zipPath, cancellationToken);
string driveLocation = _protonDriveBackupService.FormatProtonDriveLocation(uploadResult.RemoteFilePath);
```

If successful, the location will be under `uploadResult.RemoteFilePath`

Update your appsettings.json to have this as well

```json
"ProtonDriveBackup": {
    "Enabled": true,
    "ExecutablePath": "/usr/local/bin/proton-drive",
    "RemoteRoot": "/my-files",
    "RemoteFolder": "OUS Database",
    "FileConflictStrategy": "replace",
    "VerifyUpload": true,
    "CacheDirectory": "/data/proton-drive/cache",
    "CredentialsStore": "pass"
}
```

## First Use Registration

Run `proton-drive auth login`.  Login to your account and then you can test it with `proton-drive filesystem list /my-files`.

# Environmental Variables / Docker Compose Inclusions

```
# Proton Drive Backup Support
ProtonDriveBackup__Enabled: "true"
ProtonDriveBackup__ExecutablePath: "/usr/local/bin/proton-drive"
ProtonDriveBackup__RemoteRoot: "/my-files/Application-Backups"
ProtonDriveBackup__RemoteFolder: "AppName Database"
ProtonDriveBackup__FileConflictStrategy: "replace"
ProtonDriveBackup__VerifyUpload: "true"
ProtonDriveBackup__CacheDirectory: "/data/proton-drive/cache"
ProtonDriveBackup__CredentialsStore: "pass"

# The same values in the names the actual Proton CLI uses.  These are needed for the one-off
# `proton-drive auth login` command as well as the app itself.
PROTON_DRIVE_CACHE_DIR: "/data/proton-drive/cache"
PROTON_DRIVE_CREDENTIALS_STORE: "pass"

# pass/GPG state.  These all live under the existing persistent /data mount as well.
GNUPGHOME: "/data/proton-drive/home/.gnupg"
PASSWORD_STORE_DIR: "/data/proton-drive/home/.password-store"
```