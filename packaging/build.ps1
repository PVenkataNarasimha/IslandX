# Builds the IslandX installer and update package: artifacts\IslandX-<version>\ (and a .zip of it) with
#   IslandX-<version>.msix          self-contained app, signed (also the update package)
#   IslandX-<version>.msix.sha256   its checksum; the in-app updater refuses a package without one
#   IslandX.cer                     the public certificate it is signed with
#   Install.cmd / Uninstall.cmd (+ .ps1)
# Needs the .NET 10 SDK and the Windows 10/11 SDK (makeappx, signtool).
#
# Signing: the certificate is self-signed, subject "CN=IslandX" (the package publisher; it must
# never change, or installed copies can't update). Two ways to give it:
#   -CertificatePath x.pfx (+ password in the SIGNING_CERT_PASSWORD environment variable): CI.
#   nothing: the "IslandX release signing" certificate in the current user's store (created once,
#            exportable so it can be stored as a GitHub Actions secret; see RELEASING.md).
# A PC must trust IslandX.cer once before it installs the package (Install.cmd does that).
param(
    [string]$Publisher = 'CN=IslandX',
    [string]$CertificatePath = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = [string]$props.Project.PropertyGroup.Version
$name = "IslandX-$version"
$out = Join-Path $root "artifacts\$name"
$layout = Join-Path $root 'artifacts\layout'
Remove-Item $layout, $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null

Write-Host "Publishing $version..."
& $dotnet publish (Join-Path $root 'IslandX.App') -c Release -r win-x64 --self-contained -o $layout `
    -p:DebugType=none -p:SatelliteResourceLanguages=en | Out-Host
if ($LASTEXITCODE) { throw 'dotnet publish failed.' }

$manifest = (Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw).Replace('$version$', "$version.0").Replace('$publisher$', $Publisher)
[IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest)

# Tile and Start menu images, drawn from the 256 px image of the app icon.
Add-Type -AssemblyName System.Drawing
$assets = New-Item -ItemType Directory -Force (Join-Path $layout 'Assets')
$icon = New-Object System.Drawing.Icon((Join-Path $root 'res\islandx.ico'), 256, 256)
$source = $icon.ToBitmap()
foreach ($a in @(@('StoreLogo', 50, 0), @('Square44x44Logo', 44, 0), @('Square150x150Logo', 150, 30))) {
    $size = $a[1]; $pad = $a[2]
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'HighQuality'; $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($source, $pad, $pad, $size - 2 * $pad, $size - 2 * $pad)
    $g.Dispose()
    $bmp.Save((Join-Path $assets "$($a[0]).png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
$source.Dispose(); $icon.Dispose()

$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (-not $kit) { throw 'makeappx.exe not found: install the Windows 10/11 SDK.' }
$makeappx = $kit.FullName
$signtool = Join-Path $kit.DirectoryName 'signtool.exe'

$msix = Join-Path $out "$name.msix"
& $makeappx pack /d $layout /p $msix /o /h SHA256 | Out-Host
if ($LASTEXITCODE) { throw 'makeappx failed.' }

$friendly = 'IslandX release signing'
if ($CertificatePath) {
    $password = $env:SIGNING_CERT_PASSWORD
    if (-not $password) { throw 'Set SIGNING_CERT_PASSWORD for the certificate file.' }
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertificatePath, $password)
    if ($cert.Subject -ne $Publisher) { throw "The certificate's subject is $($cert.Subject), not $Publisher." }
    & $signtool sign /fd SHA256 /f $CertificatePath /p $password $msix | Out-Host
}
else {
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object {
            $_.Subject -eq $Publisher -and $_.FriendlyName -eq $friendly -and $_.NotAfter -gt (Get-Date).AddDays(30) -and $_.HasPrivateKey } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) {
        Write-Host "Creating the signing certificate $Publisher ($friendly)..."
        $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $Publisher -FriendlyName $friendly `
            -CertStoreLocation Cert:\CurrentUser\My -KeyUsage DigitalSignature -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(10) `
            -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    }
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint /s My $msix | Out-Host
}
if ($LASTEXITCODE) { throw 'signtool failed.' }
$hash = (Get-FileHash $msix -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$msix.sha256", "$hash  $name.msix`n")
[IO.File]::WriteAllBytes((Join-Path $out 'IslandX.cer'), $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))

foreach ($f in 'Install.ps1', 'Install.cmd', 'Uninstall.ps1', 'Uninstall.cmd', 'README.txt') {
    Copy-Item (Join-Path $PSScriptRoot $f) $out
}
$zip = "$out.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path "$out\*" -DestinationPath $zip
Remove-Item $layout -Recurse -Force
Write-Host ("Done: {0} ({1:N0} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))
