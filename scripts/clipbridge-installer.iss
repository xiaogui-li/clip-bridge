; ClipBridge Windows 安装包脚本（Inno Setup 7）
; 版本号从已编译的 portable\clipbridge.exe 版本资源读取（源头为仓库根 VERSION 文件），不再写死。
; 架构通过 /D 传入，未传时取 x64。
; 输出：publish\installer\clipbridge-win-<架构>-<三段版本号>.exe
; @author xiaogui
; @since 2026-11-30 23:22:10

#ifndef AppVersion
  #define AppVersion GetFileProductVersionString(AddBackslash(SourcePath) + "..\publish\portable\clipbridge.exe")
#endif
#ifndef TargetArch
  #define TargetArch "x64"
#endif

#define AppName "ClipBridge"
#define AppPublisher "xiaogui"
#define AppExeName "clipbridge.exe"
#define SourceDir "..\publish\portable"
#define IconFile "..\src\ClipBridge\clipbridge.ico"
#define LicenseFile "..\LICENSE"

[Setup]
AppId={{F6263F82-D181-45B1-8710-ED71D8D124E9}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://gitee.com/li-zeye/clip-bridge
AppSupportURL=https://gitee.com/li-zeye/clip-bridge/issues
AppUpdatesURL=https://gitee.com/li-zeye/clip-bridge/releases
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
LicenseFile={#LicenseFile}
OutputDir=..\publish\installer
OutputBaseFilename=clipbridge-win-{#TargetArch}-{#AppVersion}
SetupIconFile={#IconFile}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64
UninstallDisplayName={#AppName} {#AppVersion}
UninstallDisplayIcon={app}\{#AppExeName}
PrivilegesRequired=admin
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "立即运行 {#AppName}"; Flags: nowait postinstall skipifsilent
