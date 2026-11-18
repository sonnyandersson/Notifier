param([string]$Dotnet = "$PSScriptRoot/../.tools/dotnet/dotnet.exe")
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_HOME = "$PSScriptRoot/../.tools/cli-home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$signing = [IO.Path]::GetFullPath("$PSScriptRoot/../.tools/signing")
New-Item -ItemType Directory -Force $signing | Out-Null
$pfx = Join-Path $signing 'local.pfx'
$cer = Join-Path $signing 'local.cer'
if (!(Test-Path $pfx)) {
    $rsa = [Security.Cryptography.RSA]::Create(3072)
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=WindowsSoundNotifier.Local', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false,$false,0,$true))
    $oids = [Security.Cryptography.OidCollection]::new()
    [void]$oids.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($oids,$true))
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new([Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature,$true))
    $cert = $request.CreateSelfSigned([DateTimeOffset]::Now.AddMinutes(-5),[DateTimeOffset]::Now.AddMonths(6))
    [IO.File]::WriteAllBytes($pfx,$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx,''))
    [IO.File]::WriteAllBytes($cer,$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
    $cert.Dispose(); $rsa.Dispose()
}
$cache = & $Dotnet nuget locals global-packages --list
$packageRoot = ($cache -replace '^global-packages:\s*','').Trim()
$signtool = (Get-ChildItem (Join-Path $packageRoot 'microsoft.windows.sdk.buildtools/10.0.28000.2957') -Recurse -Filter signtool.exe | Where-Object FullName -Match '\\x64\\' | Select-Object -First 1).FullName
if (!$signtool) { throw 'SignTool hittades inte.' }
& $signtool sign /fd SHA256 /f $pfx "$PSScriptRoot/../artifacts/WindowsSoundNotifier.ListenerTest.msix"
if ($LASTEXITCODE -ne 0) { throw 'Signering misslyckades.' }
$public = [Security.Cryptography.X509Certificates.X509Certificate2]::new($cer)
Write-Host "Signerat lokalt. Certifikat: $cer"
Write-Host "Tumavtryck: $($public.Thumbprint)"
Write-Host 'Inget certifikat har lagts i Windows certifikatlager. Privat nyckel i .tools/signing/local.pfx ska inte delas.'
$public.Dispose()
