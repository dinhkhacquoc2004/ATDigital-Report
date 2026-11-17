#ifndef PublishDir
  #define PublishDir GetEnv("LOCALAPPDATA") + "\ATDigital Report\publish"
#endif
#ifndef OutputDir
  #define OutputDir GetEnv("LOCALAPPDATA") + "\ATDigital Report\installer"
#endif

[Setup]
AppId={{E470E1A4-E920-42AA-AE95-B13104310620}
AppName=ATDigital Report
AppVersion=1.1.0
AppPublisher=ATDigital
DefaultDirName={autopf}\ATDigital Report
DefaultGroupName=ATDigital Report
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile=..\LICENSE
SetupIconFile=..\Projects\ATDigital.Report.Desktop\Assets\ATDigital.ico
UninstallDisplayIcon={app}\ATDigital Report.exe
OutputDir={#OutputDir}
OutputBaseFilename=ATDigital-Report-Setup
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "atdigital-report.json,Prerequisites\*,*.secret,*pgpass*"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\atdigital-report.json"; DestDir: "{app}"; Flags: onlyifdoesntexist
Source: "{#PublishDir}\Prerequisites\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\ATDigital Report"; Filename: "{app}\ATDigital Report.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\ATDigital Report"; Filename: "{app}\ATDigital Report.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\ATDigital Report.exe"; Description: "Mở ATDigital Report"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
function HasWebView2: Boolean;
var Version: String;
begin
  Result := (RegQueryStringValue(HKLM32, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
  if not Result then
    Result := (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  Result := '';
  if not HasWebView2 then begin
    ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
    if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, Code) then
      Result := 'Không khởi chạy được bộ cài WebView2 Runtime. Hãy cài WebView2 Evergreen từ Microsoft rồi chạy lại.'
    else if (Code <> 0) and (Code <> 3010) then
      Result := 'Không cài được WebView2 Runtime (mã ' + IntToStr(Code) + '). Kiểm tra Internet hoặc cài WebView2 Evergreen trước.'
    else begin
      NeedsRestart := Code = 3010;
      if not HasWebView2 then Result := 'WebView2 Runtime chưa sẵn sàng. Khởi động lại Windows rồi chạy lại bộ cài.';
    end;
  end;
end;

// User configuration, DPAPI secret, logs and exports under LocalAppData are
// deliberately outside the uninstaller's file list and are retained on upgrade/removal.
