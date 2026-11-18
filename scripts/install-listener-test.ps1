# Run only after explicit approval to trust this local signing certificate.
# Requires administrator for LocalMachine\TrustedPeople.
$ErrorActionPreference = 'Stop'
$cer = [IO.Path]::GetFullPath("$PSScriptRoot/../.tools/signing/local.cer")
$expected = '4A76D08A04A1E866086D1C164A9711EF6EE99EAE'
$cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($cer)
if ($cert.Thumbprint -ne $expected) { throw 'Certifikatet avviker från det granskade certifikatet. Nytt godkännande krävs.' }
Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Select-Object Subject,Thumbprint
Add-AppxPackage -Path "$PSScriptRoot/../artifacts/WindowsSoundNotifier.ListenerTest.msix"
Get-AppxPackage -Name WindowsSoundNotifier.Local | Select-Object Name,PackageFullName,InstallLocation
