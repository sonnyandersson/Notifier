# Installerar Windows Sound Notifier för den inloggade användaren. Startas av Installera.cmd.
# Steg 1 (bara första gången per dator, kräver administratör): Windows får lita på utvecklarens certifikat.
# Steg 2 (som vanlig användare): appen installeras eller uppdateras och startas.
param([switch]$NoPause)
$ErrorActionPreference = 'Stop'
$thumbprint = '__THUMBPRINT__'
$cer = Join-Path $PSScriptRoot 'Notifier-certifikat.cer'
$trusted = "Cert:\LocalMachine\TrustedPeople\$thumbprint"
try {
    $msix = Get-ChildItem $PSScriptRoot -Filter *.msix | Select-Object -First 1
    if (-not $msix) { throw 'Installationsfilen (.msix) saknas i mappen. Packa upp hela zip-filen först.' }
    $cert = New-Object Security.Cryptography.X509Certificates.X509Certificate2 $cer
    if ($cert.Thumbprint -ne $thumbprint) { throw 'Certifikatet i mappen är inte det som följde med appen. Installationen avbryts.' }

    if (Test-Path $trusted) {
        Write-Host 'Steg 1 av 2: Windows litar redan på appens certifikat.'
    } else {
        Write-Host 'Steg 1 av 2: Windows behöver lita på appens certifikat.'
        Write-Host '            Svara Ja när Windows frågar om administratörsbehörighet.'
        $command = "Import-Certificate -FilePath '$($cer.Replace("'", "''"))' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null"
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
        try { Start-Process powershell.exe -Verb RunAs -Wait -WindowStyle Hidden -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded }
        catch { throw 'Administratörsbehörighet nekades. Be någon med administratörskonto köra Installera.cmd en gång på den här datorn.' }
        if (-not (Test-Path $trusted)) { throw 'Certifikatet kunde inte installeras.' }
    }

    Write-Host 'Steg 2 av 2: installerar appen...'
    Add-AppxPackage -Path $msix.FullName -ForceApplicationShutdown
    $package = Get-AppxPackage -Name WindowsSoundNotifier.Local
    Write-Host ''
    Write-Host "Klart: Windows Sound Notifier $($package.Version) är installerad." -ForegroundColor Green
    Write-Host 'Se LÄS MIG.txt för de första inställningarna.'
    # An update closes the running app first; a repeated install of the same version leaves it running.
    if (-not (Get-Process WindowsSoundNotifier.ListenerTest -ErrorAction SilentlyContinue)) { Start-Process "shell:AppsFolder\$($package.PackageFamilyName)!App" }
} catch {
    Write-Host ''
    Write-Host "Installationen misslyckades: $($_.Exception.Message)" -ForegroundColor Red
}
if (-not $NoPause) { Write-Host ''; Read-Host 'Tryck Enter för att stänga' | Out-Null }
