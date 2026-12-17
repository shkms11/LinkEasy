#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

#ifndef SourceDir
  #error "Pass /DSourceDir=<publish directory> to ISCC."
#endif

#ifndef OutputDir
  #error "Pass /DOutputDir=<installer output directory> to ISCC."
#endif

[Setup]
AppId={{36C99F5A-DBD2-4F39-9C3F-5AFDD8417D3E}
AppName=LinkEasy
AppVersion={#AppVersion}
AppPublisher=shkms11
DefaultDirName={localappdata}\Programs\LinkEasy
DefaultGroupName=LinkEasy
UninstallDisplayIcon={app}\LinkEasy.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=LinkEasy-Setup-win-x64
Compression=lzma
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=LinkEasy

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\LinkEasy"; Filename: "{app}\LinkEasy.exe"
Name: "{autodesktop}\LinkEasy"; Filename: "{app}\LinkEasy.exe"; Tasks: desktopicon
