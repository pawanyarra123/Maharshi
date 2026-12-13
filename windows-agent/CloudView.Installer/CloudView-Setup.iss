; Inno Setup script for CloudView-Setup.exe
[Setup]
AppName=CloudView Host
AppVersion=0.1.0
DefaultDirName={autopf}\CloudView
DefaultGroupName=CloudView
OutputBaseFilename=CloudView-Setup
Compression=lzma
SolidCompression=yes
PrivilegesRequired=admin

[Files]
Source: "..\CloudView.Service\bin\Release\net8.0-windows\win-x64\publish\*"; DestDir: "{app}\service"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\CloudView.TrayApp\bin\Release\net8.0-windows\win-x64\publish\*"; DestDir: "{app}\tray"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "install-service.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\CloudView Setup & Status"; Filename: "{app}\tray\CloudView.TrayApp.exe"
Name: "{commonstartup}\CloudView Tray"; Filename: "{app}\tray\CloudView.TrayApp.exe"; Parameters: "--tray"

[Run]
Filename: "powershell.exe"; Parameters: "-ExecutionPolicy Bypass -File ""{app}\install-service.ps1"" -InstallDir ""{app}\service"""; Flags: runhidden waituntilterminated
Filename: "{app}\tray\CloudView.TrayApp.exe"; Description: "Launch CloudView Host Setup"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "sc.exe"; Parameters: "stop CloudViewService"; RunOnceId: "StopCloudViewService"; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "delete CloudViewService"; RunOnceId: "DeleteCloudViewService"; Flags: runhidden waituntilterminated
