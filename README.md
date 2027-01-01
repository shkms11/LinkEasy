# LinkEasy

LinkEasy is a Windows desktop app for moving folders without changing their familiar paths, and for creating and managing folder and file links.

## Requirements

- Windows 10 or later
- Administrator privileges are not required for normal use. Optional symbolic links may require Developer Mode or additional permission.

## Build and run

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then run these commands from the repository root:

```powershell
dotnet restore LinkEasy.slnx
dotnet build LinkEasy.slnx
dotnet run --project LinkEasy\LinkEasy.csproj
dotnet test LinkEasy.slnx
```

## Install on Windows

Download **LinkEasy-Setup-win-x64.exe** from the [latest GitHub Release](https://github.com/shkms11/LinkEasy/releases/latest) and run it. The installer installs LinkEasy for your Windows user, adds it to the Start menu, and does not require the .NET runtime to be installed separately.

To remove LinkEasy, open **Windows Settings > Apps > Installed apps**, select **LinkEasy**, and choose **Uninstall**.

## Safety and compatibility

- Folder moves copy the folder (including Windows alternate data streams and folder access rules), compare its contents, move the original aside, verify it again, and create a local folder connection before removing the old copy.
- An incomplete move keeps the original or leaves it in a clearly reported recovery folder. A verified copy may remain at the selected destination after a failure.
- Folder moves require local drive paths. Source folders containing links or special files are rejected instead of traversed.
- Link creation never replaces an existing path. Removing a verified link removes only its link entry, not its target.
- Folder connections use Windows junctions by default. Folder and file symbolic links are optional; Windows may require Developer Mode or additional permission.
- Link management scans only the folder selected by the user and does not recurse through links.
- Recent activity is stored locally in the current user's LinkEasy application-data folder; file contents are never stored.

## Feedback

- [Report a bug or request a feature](https://github.com/shkms11/LinkEasy/issues/new)
