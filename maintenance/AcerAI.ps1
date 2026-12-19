# Applies only to the two AICO components checked on this Swift SF14-51.
# No arguments = read-only. Restore returns the original Auto/Running + enabled state.
[CmdletBinding()]
param([ValidateSet('Status','Disable','Restore')][string]$Mode = 'Status')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$system = [Environment]::SystemDirectory
$pnputil = Join-Path $system 'pnputil.exe'
$targets = @(
    [pscustomobject]@{
        Name = 'AICO_svc'
        Binary = 'drivers\Acer\AICO\AICO_svc.exe'
        Driver = 'AICODriver'
        Hardware = 'SWC\VEN_1025&DEV_165F&SWComp_AcerAICODriver'
        Programs = @('drivers\Acer\AICO\Parallax\AICO Parallax Wallpaper.exe','drivers\Acer\AICO\Parallax\AICO AC2S.exe')
    }
    [pscustomobject]@{
        Name = 'AICO2_svc'
        Binary = 'drivers\Acer\AICO2\AICO2_svc.exe'
        Driver = 'AICO2Driver'
        Hardware = 'SWC\VEN_1025&DEV_165F&SWComp_AcerAICO2Driver'
        Programs = @('drivers\Acer\AICO2\Outpaint\AICO Out Painting.exe','drivers\Acer\AICO2\Outpaint\AICO 2 AC2S.exe')
    }
)

function Get-AcerFeatureState($feature) {
    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$($feature.Name)'"
    if (!$service -or $service.PathName.Trim('"') -ne (Join-Path $system $feature.Binary) -or $service.ServiceType -ne 'Own Process') {
        throw "Unexpected or missing service: $($feature.Name)"
    }
    $device = @(Get-CimInstance -ClassName Win32_PnPEntity -Filter "Service='$($feature.Driver)'" | Where-Object {
        $_.ClassGuid -eq '{5c4c3332-344d-483c-8739-259e934c9cc8}' -and
        $_.Manufacturer -eq 'Acer Incorporated' -and $_.HardwareID -contains $feature.Hardware -and
        $_.DeviceID -like 'SWD\DRIVERENUM\*' -and $_.Present
    })
    if ($device.Count -ne 1) { throw "Expected one Acer software component for $($feature.Name)." }
    [pscustomobject]@{
        Service = $feature.Name
        Startup = $service.StartMode
        State = $service.State
        Device = $device[0].Name
        DeviceCode = [int]$device[0].ConfigManagerErrorCode
        Instance = $device[0].DeviceID
    }
}

function Get-AcerFeatureProcesses($feature) {
    foreach ($relative in $feature.Programs) {
        $path = Join-Path $system $relative
        $name = [IO.Path]::GetFileNameWithoutExtension($path)
        Get-Process -Name $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path }
    }
}

function Set-AcerFeatureDevice($state, [bool]$enable) {
    $desiredCode = if ($enable) {0} else {22}
    if ($state.DeviceCode -eq $desiredCode) { return }
    if ($state.DeviceCode -notin @(0,22)) { throw "Unexpected device state: $($state.DeviceCode)" }
    $operation = if ($enable) {'/enable-device'} else {'/disable-device'}
    & $pnputil $operation $state.Instance
    if ($LASTEXITCODE -notin @(0,3010)) { throw "PnPUtil returned $LASTEXITCODE for $($state.Service)" }
}

if ($Mode -eq 'Status') {
    foreach ($target in $targets) {
        $s = Get-AcerFeatureState $target
        $s | Select-Object Service,Startup,State,Device,DeviceCode,@{Name='Helpers';Expression={@(Get-AcerFeatureProcesses $target).Count}}
    }
    exit 0
}

$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $exe = Join-Path $system 'WindowsPowerShell\v1.0\powershell.exe'
    $params = '-NoProfile -NonInteractive -File "' + $PSCommandPath + '" -Mode ' + $Mode
    $child = Start-Process -FilePath $exe -ArgumentList $params -Verb RunAs -Wait -PassThru -WindowStyle Hidden -WorkingDirectory $system
    exit $child.ExitCode
}

$failed = 0
foreach ($target in $targets) {
    try {
        $state = Get-AcerFeatureState $target
        if ($Mode -eq 'Disable') {
            $related = @((Get-Service -Name $target.Name).DependentServices | Where-Object { $_.Status -ne 'Stopped' })
            if ($related.Count -gt 0) { throw 'An active service depends on this component.' }
            if ($state.Startup -ne 'Disabled') { Set-Service -Name $target.Name -StartupType Disabled }
            if ($state.State -ne 'Stopped') { Stop-Service -Name $target.Name -ErrorAction Stop }
            (Get-Service -Name $target.Name).WaitForStatus('Stopped',[TimeSpan]::FromSeconds(15))
            Start-Sleep -Milliseconds 800
            foreach ($process in @(Get-AcerFeatureProcesses $target)) {
                if (!$process.HasExited -and $process.MainWindowHandle -eq [IntPtr]::Zero) {
                    Stop-Process -InputObject $process -Force -ErrorAction Stop
                }
            }
            Set-AcerFeatureDevice $state $false
        } else {
            Set-AcerFeatureDevice $state $true
            Set-Service -Name $target.Name -StartupType Automatic
            Start-Service -Name $target.Name
        }
        Start-Sleep -Milliseconds 750
        $now = Get-AcerFeatureState $target
        if ($Mode -eq 'Disable') {
            if ($now.State -ne 'Stopped' -or $now.Startup -ne 'Disabled' -or $now.DeviceCode -ne 22 -or @(Get-AcerFeatureProcesses $target).Count -gt 0) {
                throw 'Disable verification incomplete.'
            }
        } elseif ($now.State -ne 'Running' -or $now.Startup -ne 'Auto' -or $now.DeviceCode -ne 0) {
            throw 'Restore verification incomplete.'
        }
    } catch {
        $failed++
        Write-Warning "$($target.Name) - $($_.Exception.Message)"
    }
}
exit $failed
