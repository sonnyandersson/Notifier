# Bygger en zip som en kollega installerar med ett dubbelklick på Installera.cmd.
# Innehåll: signerad MSIX, det publika certifikatet (aldrig .pfx), installationsskript och LÄS MIG.txt.
# -SkipBuild använder befintlig signerad MSIX i artifacts/.
param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath("$PSScriptRoot/..")
if (-not $SkipBuild) {
    & "$PSScriptRoot/build-listener-test.ps1"
    & "$PSScriptRoot/sign-listener-test.ps1"
}
$msix = "$root/artifacts/WindowsSoundNotifier.ListenerTest.msix"
$cer = "$root/.tools/signing/local.cer"
$template = "$root/packaging/kollega"
$certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new($cer)
$signer = (Get-AuthenticodeSignature $msix).SignerCertificate
if (-not $signer -or $signer.Thumbprint -ne $certificate.Thumbprint) { throw 'MSIX-filen är inte signerad med projektets certifikat. Kör utan -SkipBuild.' }
$version = ([xml](Get-Content "$root/packaging/AppxManifest.xml" -Raw)).Package.Identity.Version
$name = "WindowsSoundNotifier-$version"
$kit = "$root/artifacts/kollega"
$folder = "$kit/$name"
if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
New-Item -ItemType Directory -Force $folder | Out-Null

Copy-Item $msix "$folder/$name.msix"
Copy-Item $cer "$folder/Notifier-certifikat.cer"
$bom = [Text.UTF8Encoding]::new($true)
# Windows PowerShell 5.1 needs a BOM to read Swedish characters; Installera.cmd and LÄS MIG.txt get Windows line endings.
$script = (Get-Content "$template/installera.ps1" -Raw).Replace('__THUMBPRINT__', $certificate.Thumbprint) -replace "`r?`n", "`r`n"
[IO.File]::WriteAllText("$folder/installera.ps1", $script, $bom)
[IO.File]::WriteAllText("$folder/Installera.cmd", ((Get-Content "$template/Installera.cmd" -Raw) -replace "`r?`n", "`r`n"), [Text.Encoding]::ASCII)
[IO.File]::WriteAllText("$folder/LÄS MIG.txt", ((Get-Content "$template/LÄS MIG.txt" -Raw).Replace('__VERSION__', $version) -replace "`r?`n", "`r`n"), $bom)

$zip = "$kit/$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$folder/*" -DestinationPath $zip
$certificate.Dispose()
Write-Host "Kollegapaket: $zip ($([math]::Round((Get-Item $zip).Length / 1MB)) MB)"
Write-Host "Certifikatet gäller till $($signer.NotAfter.ToString('yyyy-MM-dd')). Ingen privat nyckel ingår."
