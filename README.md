# Laim.Backup.ProtonDrive

.NET Package for backing files up to ProtonDrive using the [Official CLI](https://proton.me/support/drive-cli) in .NET 8/10 Projects, aimed at ASP.NET projects.

There is a full tutorial on how to use it, including an Example Project, at [https://laim.scot/blog](https://laim.scot/blog/using-proton-drive-in-asp-core).

## Features

* Upload Files to ProtonDrive using the Official Command Line Interface
* Automatic destination directory creation, including nested directories if it doesn't already exist
* Upload Progress in 10% increments through your applications existing logging infrastructure
* Upload Verification (if enabled - it just checks if the file exists)
* CancellationToken Support

### Exclusions 
`Laim.Backup.ProtonDrive` does not create backups, compress files, schedule backups, backup retention policies or automatic backup deletion [may come soon], downloading or restoring backups, automatic retrying of failed uploads [may come soon].

For scheduling I recommend using [Hangfire](https://hangfire.io), and if you're using LiteDB or SQLite you can use [Laim.Hangfire.LiteDB](https://github.com/laim/laim.hangfire.litedb).

## Requirements

`Laim.Backup.ProtonDrive` is built against .NET 8 and requires .NET 8 or a compatiable newer version (.NET 10 confirmed working).  It also requires the ASP.NET Core shared framework. 

It currently supports Linux for uploads and is designed for use with Linux-based containers.  If an upload reaches the CLI upload stage on another platform, `PlatformNotSupportedException` will be thrown.

# Project Configuration

Add the package to your project with `dotnet add package Laim.Backup.ProtonDrive`

## Docker / Dockerfile
### Installing the Proton Drive CLI

You will need to add the following to your Dockerfile near the top for Debian-based images.  I put it under my base image (included here just for example purposes)

```docker
# ============================
# Base (runtime)
# ============================
# You do not need this line if you already have a base image.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base

# Installing the CLI and its dependencies requires root.
USER 0

# Proton Drive CLI. This is the official Proton binary.
ARG TARGETARCH=amd64
ARG PROTON_DRIVE_CLI_VERSION=0.8.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl gnupg pass pinentry-curses util-linux \
    && case "$TARGETARCH" in \
        amd64) PROTON_ARCH="linux-x64"; PROTON_SHA512="cf61c2688c45e1055d8add6221d9471a5a5b64bf3bcdb86460f5cb18414596cc4df3cdb6627c9097c94bec32a3c9915ada3211ef2ae5be33c46ebbc996ccaa28" ;; \
        arm64) PROTON_ARCH="linux-arm64"; PROTON_SHA512="27a1aec1d2095fd4a1a81e1d47cd1f9fd4901bd579ffe50342d15e2e52078d6e8b2dddcf58a4a386438dc7562017778be26c1ba62399f901ae82c7430e2140a3" ;; \
        *) echo "Unsupported Docker architecture: $TARGETARCH" && exit 1 ;; \
    esac \
    && curl -fsSL "https://proton.me/download/drive/cli/${PROTON_DRIVE_CLI_VERSION}/${PROTON_ARCH}/proton-drive" -o /usr/local/bin/proton-drive \
    && echo "${PROTON_SHA512}  /usr/local/bin/proton-drive" | sha512sum -c - \
    && chmod +x /usr/local/bin/proton-drive \
    && proton-drive version \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
```

This supports AMD64(x64) and ARM64.  If you change `PROTON_DRIVE_CLI_VERSION`, you must also change the SHA-512 checksums for both architectures, 0.8.0 is confirmed working, however 0.9.0 is the latest [untested yet].

The `util-linux` package provides the `script` command, which is required to capture live upload progress from the ProtonDrive CLI.

### Docker Entrypoint

To ensure you can register Proton, you need to modify the Dockerfile in your project to use an entrypoint script that will run some code for key generation.  Copy `docker-entrypoint.example` into your main project and rename it to `docker-entrypoint.sh`.  If you have your own entrypoint script, I'm going to make the assumption you know what you're doing and what you need to copy from the example script.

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

Replace `OUS.Web` with the name of your own project and it's published DLL as appropriate.  The final runtime stage must inherit from the base image containing the ProtonDrive CLI and it's dependencies.

The entrypoint can run as a non-root user, provided that the user has access to the persistent directories.  If you change the runtime user after initial setup, make sure the ownership and permissions of the existing GPG keys, password store and cache are updated accordingly. 

## Your Actual Project
### Service Registration

Add the following to `Program.cs` or your ServiceCollection, if you have one. 

```csharp
using Laim.Backup.ProtonDrive

builder.Services.AddProtonDriveBackup(builder.Configuration);
```

#### Application Configuration

Update your `appsettings.json` to include this:

```json
{
    "ProtonDriveBackup": {
        "Enabled": true,
        "ExecutablePath": "/usr/local/bin/proton-drive",
        "RemoteRoot": "/my-files",
        "RemoteFolder": "AppName Database",
        "FileConflictStrategy": "replace",
        "VerifyUpload": true,
        "CacheDirectory": "/data/proton-drive/cache",
        "CredentialsStore": "pass"
    }
}
```

`RemoteRoot` must already exist in ProtonDrive.  `RemoteFolder` will be automatically created if it doesn't exist, and can contain nested directories, for example `/my-files/Application Backups/AppName Database` - `my-files` needs to exist already, `Application Backups/AppName Database` will be created.

### Uploading a Backup
In your backup service, add a reference to `IProtonDriveBackupService` through dependency injection and upload the file with the following

```csharp
if (_protonDriveBackupService.Enabled)
{
    BackupUploadResult uploadResult = await _protonDriveBackupService.UploadAsync(zipPath, cancellationToken);
    string driveLocation = _protonDriveBackupService.FormatProtonDriveLocation(uploadResult.RemoteFilePath);
}
```

If successful, the expected location will be under `uploadResult.RemoteFilePath`, FormatProtonDriveLocation converts this into a more readable location for use in emails, notifications, logs, etc.

Check `Enabled` before calling `UploadAsync` if your application allows ProtonDrive backups to be disabled to prevent exceptions being thrown.  Calling `UploadAsync` while backups are disabled will throw an `InvalidOperationException`.

## Docker Compose / Environment Variables
### Persistent Storage

`/data` must be persistent. The following is stored in`/data`:

- `/data/proton-drive/cache` - Proton Drive CLI Cache and State
- `/data/proton-drive/home/.gnupg` - GPG Keys
- `/data/proton-drive/home/.password-store` - Encrypted credential storage

The runtime user must have read/write access to these directories as well.

The GPG key generated by the entrypoint has no passphrase to allow unattended backups. Ensure access to these directories is restricted, as the volume contains both the encrypted credential store and the key used to decrypt it.

### Docker Compose
Add the following to Docker Compose file.  These environmental variables configure both the .NET Package and the ProtonDrive CLI.

Note that I'm using /data as that's what I use, but you can use whatever you want.

```yaml
volumes:
  - ./data:/data

environment:
  # Proton Drive Backup Support
  ProtonDriveBackup__Enabled: "true"  # Enables Proton Drive Uploads
  ProtonDriveBackup__ExecutablePath: "/usr/local/bin/proton-drive" # Path to the official CLI executable
  ProtonDriveBackup__RemoteRoot: "/my-files" # Existing remote root directory
  ProtonDriveBackup__RemoteFolder: "AppName Database" # Destination folder underneath the remote root (auto created)
  ProtonDriveBackup__FileConflictStrategy: "replace" # Behaviour when an existing file has the same name (replace, keep-both, skip, merge)
  ProtonDriveBackup__VerifyUpload: "true" # Checks the remote directory after uploading to confirm file exists and checks the original file size if available
  ProtonDriveBackup__CacheDirectory: "/data/proton-drive/cache" # Optional CLI Cache Directory
  ProtonDriveBackup__CredentialsStore: "pass" # Optional CLI credential storage provider

  # The same values in the names the actual Proton CLI uses. These are needed for the one-off
  # `proton-drive auth login` command as well as the app itself.
  PROTON_DRIVE_CACHE_DIR: "/data/proton-drive/cache"
  PROTON_DRIVE_CREDENTIALS_STORE: "pass"

  # pass/GPG state. These all live under the existing persistent /data mount as well.
  GNUPGHOME: "/data/proton-drive/home/.gnupg"
  PASSWORD_STORE_DIR: "/data/proton-drive/home/.password-store"
```

If you already have a persistent volume mounted to `/data`, you do not need to add another one. The example above uses `./data` on the Docker host.

Keep the CLI environment variables consistent with your application configuration so that both the manual login and the application use the same credentials and cache.

## First Use Setup

Once you have built and started your Docker container with the configuration above, run `proton-drive auth login` in your Docker container, you can also run 
`docker compose exec app proton-drive auth login`, but replace `app` with your actual container name.

Log in to your Proton account using the instructions provided by the CLI, it will provide a URL that can be opened in your browser on your main device. You can then test it by running `docker compose exec app proton-drive filesystem list /my-files`

Make sure you authenticate using the same runtime user and CLI environment variables as your application.  You should not need to log in again when creating the container, provided the persisent data is retained and the saved session remainds valid (i.e you don't kill the session in the Proton Web UI).

## Upload Verification

If `VerifyUpload` is enabled, a check is done for the expected filename in the remote directory and checks the original file size if it is available from the ProtonDrive CLI.

There is no integrity check.  Always ensure you test your backups, don't trust *any* software to do it for you.

It is recommended to use `replace` as the `FileConflictStrategy` for backups.  When using `keep-both` or `skip`, the returned `RemoteFilePath` may not refer to the newly uploaded file, and verification may find the pre-existing file instead and flag as a false positive.

In the current implementation, `BackupUploadResult.Verified` is `true` when `VerifyUpload` is disabled.  This does not mean the remote verification has been performed.

## Troubleshooting

I made this, so, these are just the things I came across while configuring it across my apps.  This is obviously not a full list of potential issues, open an issue if you find something that isn't here/the steps don't work.

| Issue | Cause / Resolution |
| --- | --- |
| Unable to start `proton-drive` | Ensure the official Proton Drive CLI is installed in the final runtime image and `ExecutablePath` points to the correct executable. |
| Unable to start `script` | Ensure `util-linux` is installed in the final runtime image. |
| SHA-512 checksum verification fails | Ensure the checksums match the configured Proton Drive CLI version and architecture. Do not bypass the checksum verification. |
| Entrypoint fails with an interpreter or permission error | Ensure the script has Linux (LF) line endings and is executable. |
| GPG or password store initialisation fails | Ensure `gnupg` and `pass` are installed, `PROTON_DRIVE_CREDENTIALS_STORE` is set to `pass`, and the runtime user has access to the persistent directories. |
| The Proton Drive CLI is not authenticated | Run `proton-drive auth login` inside the container using the same runtime user and CLI environment variables as the application. |
| Authentication is lost after recreating the container | Ensure `/data` is mounted to persistent storage, the GPG keys and password store are retained, and the CLI is configured to use them. If the session has expired, authenticate again. |
| Proton Drive backups are disabled | Set `ProtonDriveBackup__Enabled` to `true` or update `appsettings.json`. Check `Enabled` before attempting an upload. |
| The backup file does not exist | Ensure the supplied file path points to an existing file that the application can access from inside the container. |
| Remote directory cannot be listed | Ensure `RemoteRoot` already exists, is accessible to the authenticated account, and the CLI session is valid. |
| Upload could not be verified | Check the remote directory for the expected filename, the original file size (if available), and any filename conflicts. Check the application logs for CLI or JSON parsing errors. |
| `PlatformNotSupportedException` | Uploads require Linux and the `util-linux` version of `script`. Use a supported Linux runtime. |

You can check that the Proton Drive CLI is installed and that you can access your files by running:

```bash
docker compose exec app proton-drive version
docker compose exec app proton-drive filesystem list /my-files
```

Replace `app` with your Docker Compose service name.
