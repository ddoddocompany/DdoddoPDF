; 또또PDF리더 설치 파일 (Inno Setup 6)
; build.ps1 -Package 가 /DAppVersion, /DFileVersion, /DSourceDir, /DOutputDir 를 넘겨서 만든다.
;
; - 사용자별 설치(%LOCALAPPDATA%\Programs\DdoddoPDF): 관리자 권한 창 없이 설치·업데이트된다.
; - .NET 런타임 포함(self-contained).
; - .pdf 파일 연결과 .md/.markdown 파일 연결은 각각 선택 작업이다(HKCU\Software\Classes).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef FileVersion
  #define FileVersion "0.0.0"
#endif
#ifndef SourceDir
  #error SourceDir is required
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

#define AppName "또또PDF리더"
#define AppExe "DdoddoPDF.exe"
#define ProgId "DdoddoPDF.Document"
#define MdProgId "DdoddoPDF.Markdown"

[Setup]
; AppId must never change: it ties upgrades and uninstall to the same install.
AppId={{6D2F8B14-7A3E-4C59-B1D0-3E9A5C7F1A11}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=DdoddoCompany
AppCopyright=Copyright (C) 2026 DdoddoCompany
VersionInfoVersion={#FileVersion}
VersionInfoProductName=DdoddoPDF
DefaultDirName={autopf}\DdoddoPDF
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=DdoddoPDF-{#AppVersion}-setup
SetupIconFile=..\src\DdoddoPDF.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName} (DdoddoPDF)
LicenseFile=..\LICENSE.txt
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no
ChangesAssociations=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕 화면에 바로 가기 만들기"; GroupDescription: "추가 작업:"; Flags: unchecked
Name: "associate"; Description: ".pdf 파일을 또또PDF리더로 열기 (기본 앱 선택은 윈도우 설정에서 확정)"; GroupDescription: "파일 연결:"; Flags: unchecked
Name: "associatemd"; Description: ".md, .markdown 파일을 또또PDF리더로 열기 (기본 앱 선택은 윈도우 설정에서 확정)"; GroupDescription: "파일 연결:"; Flags: unchecked

[Files]
; Must include pdfium.dll, THIRD-PARTY-NOTICES.txt and LICENSE.txt (build.ps1 checks this).
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: filesandordirs; Name: "{app}\*.dll"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; ProgID is registered always (harmless; lets "Open with" list the program); the .pdf link only when the task is chosen.
Root: HKCU; Subkey: "Software\Classes\{#ProgId}"; ValueType: string; ValueName: ""; ValueData: "PDF 문서"; Flags: uninsdeletekey; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\{#ProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\{#ProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: string; ValueName: "{#ProgId}"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\{#MdProgId}"; ValueType: string; ValueName: ""; ValueData: "마크다운 문서"; Flags: uninsdeletekey; Tasks: associatemd
Root: HKCU; Subkey: "Software\Classes\{#MdProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Tasks: associatemd
Root: HKCU; Subkey: "Software\Classes\{#MdProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: associatemd
Root: HKCU; Subkey: "Software\Classes\.md\OpenWithProgids"; ValueType: string; ValueName: "{#MdProgId}"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associatemd
Root: HKCU; Subkey: "Software\Classes\.markdown\OpenWithProgids"; ValueType: string; ValueName: "{#MdProgId}"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associatemd

[Run]
Filename: "{app}\{#AppExe}"; Description: "또또PDF리더 실행"; Flags: nowait postinstall skipifsilent
