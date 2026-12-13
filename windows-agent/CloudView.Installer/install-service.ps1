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
