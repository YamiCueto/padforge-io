param(
    [int]$DelaySeconds = 3
)

$ErrorActionPreference = "Stop"

function Get-DeviceSnapshot {
    @(Get-PnpDevice -PresentOnly |
        Select-Object Status, Class, FriendlyName, InstanceId)
}

function Show-RemovedDevices {
    param($Before, $After)

    $removed = @($Before | Where-Object {
        $_.InstanceId -notin $After.InstanceId
    })

    if ($removed.Count -eq 0) {
        Write-Host "No se detectaron cambios." -ForegroundColor Yellow
        return
    }

    $removed |
        Select-Object Status, Class, FriendlyName, InstanceId,
            @{Name="VID";Expression={
                if ($_.InstanceId -match "VID_([0-9A-F]{4})") {
                    $Matches[1]
                }
            }},
            @{Name="PID";Expression={
                if ($_.InstanceId -match "PID_([0-9A-F]{4})") {
                    $Matches[1]
                }
            }} |
        Format-List
}

Write-Host "`nPADFORGE - DEVICE DISCOVERY" -ForegroundColor Cyan

Read-Host "Confirma que ambos mandos estan conectados y pulsa Enter"
$baseline = Get-DeviceSnapshot

Read-Host "Desconecta solamente el MANDO 1 y pulsa Enter"
Start-Sleep -Seconds $DelaySeconds
$withoutFirst = Get-DeviceSnapshot

Write-Host "`nRESULTADOS MANDO 1" -ForegroundColor Green
Show-RemovedDevices $baseline $withoutFirst

Read-Host "Reconecta el MANDO 1 y pulsa Enter"
Start-Sleep -Seconds $DelaySeconds
$baseline = Get-DeviceSnapshot

Read-Host "Desconecta solamente el MANDO 2 y pulsa Enter"
Start-Sleep -Seconds $DelaySeconds
$withoutSecond = Get-DeviceSnapshot

Write-Host "`nRESULTADOS MANDO 2" -ForegroundColor Green
Show-RemovedDevices $baseline $withoutSecond

Read-Host "Reconecta el MANDO 2 y pulsa Enter"

Write-Host "`nDiagnostico finalizado" -ForegroundColor Cyan