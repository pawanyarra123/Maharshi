param(
    [Parameter(Mandatory = $true)]
    [string]$InstallDir
)

$serviceName = "CloudViewService"
$exePath = Join-Path $InstallDir "CloudView.Service.exe"

if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
}

New-Service -Name $serviceName `
    -BinaryPathName "`"$exePath`"" `
    -DisplayName "CloudView Remote Host Service" `
    -StartupType Automatic `
    -Description "Maintains authenticated CloudView host connectivity and remote desktop streaming."

Start-Service -Name $serviceName

# Register elevated interactive-session logon task for CloudView.TrayApp so it can
# capture and move the cursor over both standard and Administrator-elevated windows.
$appRoot = Split-Path -Parent $InstallDir
$trayExe = Join-Path $appRoot "tray\CloudView.TrayApp.exe"
$taskName = "CloudViewTray"
if (Test-Path $trayExe) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    $action = New-ScheduledTaskAction -Execute $trayExe -Argument "--tray"
    $trigger = New-ScheduledTaskTrigger -AtLogOn
    $principal = New-ScheduledTaskPrincipal -GroupId "BUILTIN\Administrators" -RunLevel Highest
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Force | Out-Null
}
