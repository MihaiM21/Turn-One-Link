# Publishing a version

1. Set `<Version>` in `Turn One Link.csproj` and write the section in `CHANGELOG.md`.
2. Merge to `master` and wait for CI.
3. Tag that commit `v1.3.0`, or `v1.3.0-beta` for the beta channel, and push the tag. CI tests it again, builds the
   installer and the update packages, and publishes the GitHub release. Installed copies pick it up within six hours
   and install it when they are closed.
4. The first time, and whenever the site should show the new number: on the Hub set `TurnOneLink__DownloadUrl`,
   `TurnOneLink__Version`, `TurnOneLink__ReleasedAt`, `TurnOneLink__Sha256` and `TurnOneLink__SizeBytes`. The address
   `https://github.com/MihaiM21/Turn-One-Link/releases/latest/download/TurnOneLinkApp-stable-Setup.exe` always leads
   to the newest stable installer.

## Before the tag

- [ ] The Hub the release talks to (`Services/Hub.cs`) runs a version that knows device sign-in and lap uploads.
- [ ] One session each in ACC, F1 25 and iRacing: every lap arrives once, with the right time and sectors.
- [ ] Install over the version before: the sign-in and unsent laps are still there.

## Signing

Without a certificate Windows shows "Windows protected your PC" when the installer starts, and people have to choose
"More info", then "Run anyway". CI signs by itself once the repository has these secrets, for Azure Trusted Signing:
`AZURE_SIGNING_ENDPOINT`, `AZURE_SIGNING_ACCOUNT`, `AZURE_SIGNING_PROFILE`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET`,
`AZURE_TENANT_ID`. Crash reports need `SENTRY_DSN`.

## Folders on the PC

The app is in `%LOCALAPPDATA%\TurnOneLinkApp`, the data in `%LOCALAPPDATA%\TurnOneLinkData`. The installer empties the
first one when it runs again, and so does uninstalling, so the two must stay apart. A test checks it.
