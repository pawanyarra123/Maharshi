# CloudView Installation Guide

## Host (Laptop A)
Target installer: `CloudView-Setup.exe` (built from `windows-agent/CloudView.Installer/CloudView-Setup.iss`).

### Required Runtime Dependency (`CloudView.TrayApp`)
> Do **not** remove or downgrade `Microsoft.Extensions.Logging.Abstractions` (`9.0.0`) in `windows-agent/CloudView.TrayApp/CloudView.TrayApp.csproj`.

`SIPSorceryMedia.Encoders.VpxVideoEncoder` requires `Microsoft.Extensions.Logging.Abstractions, Version=9.0.0.0` at runtime. Without it, `WebRtcManager.HandleOfferAsync` fails during encoder initialization with:

```text
System.IO.FileNotFoundException:
Could not load file or assembly 'Microsoft.Extensions.Logging.Abstractions, Version=9.0.0.0'
```

### Run Windows Agent (Development)
From `windows-agent/`:

```powershell
dotnet clean
dotnet restore
dotnet build
dotnet run --project CloudView.TrayApp
```

### Publish Windows Agent (Release)
From `windows-agent/`:

```powershell
dotnet publish CloudView.TrayApp -c Release -o .\publish\CloudView.TrayApp
```

Verify `Microsoft.Extensions.Logging.Abstractions.dll` (file version `9.0.0.x`) is present in the published output directory.

### Diagnostic Logs
Tray agent WebSocket and WebRTC logs are written to `%LOCALAPPDATA%\CloudView\tray.log`.

## Viewer (Laptop B)
No installation required. Open Google Chrome and navigate to `https://<host>/connect/<DEVICE-ID>`.
