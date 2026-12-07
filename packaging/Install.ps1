# Installs IslandX for the current Windows user. Run Install.cmd.
$ErrorActionPreference = 'Stop'
try {
    $msix = Get-ChildItem $PSScriptRoot -Filter 'IslandX-*.msix' | Select-Object -First 1
    $cer = Join-Path $PSScriptRoot 'IslandX.cer'
    if (-not $msix -or -not (Test-Path $cer)) { throw 'Keep Install.cmd next to the .msix and IslandX.cer files.' }

    # Windows installs only packages signed by a certificate it trusts. IslandX signs
    # its own (no paid certificate), so trusting it needs administrator permission once.
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cer
    if (-not (Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $cert.Thumbprint)) {
        Write-Host 'Windows will ask for administrator permission to trust the IslandX certificate (IslandX.cer)...'
        $command = "Import-Certificate -FilePath '$($cer.Replace("'", "''"))' -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
        $p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-Command', $command
        if ($p.ExitCode -ne 0) { throw 'The certificate was not trusted, so Windows will not install IslandX.' }
    }

    # A copy started from a folder (not installed) would compete with the installed one.
    foreach ($proc in Get-Process IslandX -ErrorAction SilentlyContinue) {
        if ($proc.Path -and $proc.Path -notlike '*\WindowsApps\*') {
            Start-Process $proc.Path -ArgumentList '--exit' -Wait
        }
    }
    $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $old = (Get-ItemProperty $run -ErrorAction SilentlyContinue).IslandX
    if ($old -and $old -notlike '*\WindowsApps\*') {
        Remove-ItemProperty $run -Name IslandX
        # The installed IslandX turns its own startup task on at first launch when it finds this file.
        $folder = Join-Path $env:LOCALAPPDATA 'IslandX'
        New-Item -ItemType Directory -Force $folder | Out-Null
        Set-Content -Path (Join-Path $folder 'enable-startup') -Value ''
        Write-Host 'Start with Windows moves from the folder copy to the installed IslandX.'
    }

    Write-Host "Installing $($msix.Name)..."
    Add-AppxPackage -Path $msix.FullName -ForceApplicationShutdown -ForceUpdateFromAnyVersion
    $pkg = Get-AppxPackage -Name IslandX
    Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!IslandX"
    Write-Host "IslandX $($pkg.Version) is installed and running. It is in the Start menu; uninstall it from Settings > Apps or with Uninstall.cmd."
}
catch {
    Write-Host "Install failed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
