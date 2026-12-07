# Removes IslandX for the current Windows user. Run Uninstall.cmd.
$ErrorActionPreference = 'Stop'
try {
    $pkg = Get-AppxPackage -Name IslandX
    if ($pkg) {
        Remove-AppxPackage -Package $pkg.PackageFullName # Windows closes IslandX first.
        Write-Host 'IslandX is uninstalled.'
    } else {
        Write-Host 'IslandX is not installed.'
    }

    $data = Join-Path $env:LOCALAPPDATA 'IslandX'
    if ((Test-Path $data) -and (Read-Host "Also delete your IslandX settings, themes, notes and screen time ($data)? [y/N]") -eq 'y') {
        Remove-Item $data -Recurse -Force
        Write-Host 'Deleted.'
    }

    $cer = Join-Path $PSScriptRoot 'IslandX.cer'
    if (Test-Path $cer) {
        $thumb = (New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cer).Thumbprint
        if ((Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $thumb) -and
            (Read-Host 'Also stop trusting the IslandX certificate? (asks for administrator permission) [y/N]') -eq 'y') {
            Start-Process powershell -Verb RunAs -Wait -ArgumentList '-NoProfile', '-Command', "Remove-Item Cert:\LocalMachine\TrustedPeople\$thumb"
        }
    }
}
catch {
    Write-Host "Uninstall failed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
