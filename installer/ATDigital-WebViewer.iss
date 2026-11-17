#ifndef PublishDir
  #define PublishDir GetEnv("LOCALAPPDATA") + "\ATDigital\publish\desktop"
#endif
#ifndef OutputDir
  #define OutputDir GetEnv("LOCALAPPDATA") + "\ATDigital\publish\installer"
#endif

[Setup]
AppId={{0F0C7491-6F70-442D-910D-37F57FB6176C}
AppName=ATDigital Report WebViewer
AppVersion=1.0.0
AppPublisher=ATDigital
DefaultDirName={localappdata}\Programs\ATDigital
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
LicenseFile=..\LICENSE
SetupIconFile=..\Projects\ATDigital.Report.WebViewer\Assets\ATDigital.ico
UninstallDisplayIcon={app}\ATDigital.Report.WebViewer.exe
OutputDir={#OutputDir}
OutputBaseFilename=ATDigital-WebViewer-Setup
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "atdigital.json"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\atdigital.json"; DestDir: "{app}"; Flags: onlyifdoesntexist

[Icons]
Name: "{autoprograms}\ATDigital Report WebViewer"; Filename: "{app}\ATDigital.Report.WebViewer.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\ATDigital Report WebViewer"; Filename: "{app}\ATDigital.Report.WebViewer.exe"; WorkingDir: "{app}"
