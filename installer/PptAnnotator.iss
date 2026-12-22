; Inno Setup Script for PPT 簡報畫筆工具列 (PptAnnotator)
#define MyAppName "PPT 簡報畫筆工具列"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "PptAnnotator"
#define MyAppExeName "PptAnnotator.exe"

[Setup]
AppId={{8F9D4A21-6C7E-4B15-9D38-21A4F8B0C5E1}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\PptAnnotator
DefaultGroupName={#MyAppName}
OutputDir=..\dist
OutputBaseFilename=PptAnnotator-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "chinesetraditional"; MessagesFile: "compiler:Languages\ChineseTraditional.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "開機自動啟動並常駐於系統匣（工作列右下角箭頭區）"; Flags: checkedonce
Name: "desktopicon"; Description: "建立桌面捷徑"; Flags: unchecked

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\解除安裝 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Auto-start on Windows login (HKCU Run)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "PptAnnotator"; ValueData: """{app}\{#MyAppExeName}"" --background"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--background"; Description: "安裝完成後立即啟動 {#MyAppName}"; Flags: nowait postinstall skipifsilent
