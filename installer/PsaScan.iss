; Inno Setup script for the PSA Scan Windows installer.
; Built by CI: iscc /DAppVersion=<version> /DOutputBaseName=<file name without .exe> /DSourceDir=<publish folder> /DOutputDir=<folder> installer\PsaScan.iss

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#ifndef OutputBaseName
  #define OutputBaseName "PsaScan-" + AppVersion + "-setup"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{6F1B7C2E-3A54-4D8E-9C1F-5B2A7E4D9A31}
AppName=PSA Scan
AppVersion={#AppVersion}
AppVerName=PSA Scan {#AppVersion}
AppPublisher=Alan Ward
AppPublisherURL=https://github.com/wardy-uk1/psa-scan
AppSupportURL=https://github.com/wardy-uk1/psa-scan/issues
DefaultDirName={autopf}\PSA Scan
DefaultGroupName=PSA Scan
DisableProgramGroupPage=yes
; Installs for the current user by default (no admin prompt); the user can choose all users instead.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseName}
SetupIconFile=..\src\PsaScan.App\Assets\psascan.ico
UninstallDisplayIcon={app}\PsaScan.exe
LicenseFile=..\LICENSE
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; The publish folder holds PsaScan.exe plus data\ (vehicle information) and servicebook\ (Docs screens);
; recursesubdirs above packages both.

; Remove old data and Docs files on upgrade so deleted or renamed files don't linger.
[InstallDelete]
Type: filesandordirs; Name: "{app}\data"
Type: filesandordirs; Name: "{app}\servicebook"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\PSA Scan\WebView2"

[Icons]
Name: "{group}\PSA Scan"; Filename: "{app}\PsaScan.exe"
Name: "{group}\Uninstall PSA Scan"; Filename: "{uninstallexe}"
Name: "{autodesktop}\PSA Scan"; Filename: "{app}\PsaScan.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PsaScan.exe"; Description: "{cm:LaunchProgram,PSA Scan}"; Flags: nowait postinstall skipifsilent
