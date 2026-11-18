param([string]$Dotnet = "$PSScriptRoot/../.tools/dotnet/dotnet.exe")
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_HOME = "$PSScriptRoot/../.tools/cli-home"
$layout = [IO.Path]::GetFullPath("$PSScriptRoot/../artifacts/listener-layout")
& $Dotnet publish "$PSScriptRoot/../src/WindowsSoundNotifier.ListenerTest/WindowsSoundNotifier.ListenerTest.csproj" -c Release -r win-x64 --self-contained true -o $layout
if ($LASTEXITCODE -ne 0) { throw 'Bygget misslyckades.' }
Copy-Item "$PSScriptRoot/../packaging/AppxManifest.xml" "$layout/AppxManifest.xml"
New-Item -ItemType Directory -Force "$layout/Assets" | Out-Null
Add-Type -AssemblyName System.Drawing
foreach ($item in @(@('StoreLogo',50),@('Logo150',150),@('Logo44',44))) {
    $bitmap = [Drawing.Bitmap]::new([int]$item[1], [int]$item[1])
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([Drawing.Color]::FromArgb(30,80,130))
    $graphics.FillEllipse([Drawing.Brushes]::White, [int]($item[1]*0.25),[int]($item[1]*0.25),[int]($item[1]*0.5),[int]($item[1]*0.5))
    $bitmap.Save("$layout/Assets/$($item[0]).png", [Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
}
$cache = & $Dotnet nuget locals global-packages --list
$packageRoot = ($cache -replace '^global-packages:\s*','').Trim()
$makeappx = Join-Path $packageRoot 'microsoft.windows.sdk.buildtools/10.0.28000.2957/bin/10.0.28000.0/x64/makeappx.exe'
if (!(Test-Path $makeappx)) {
    $makeappx = (Get-ChildItem (Join-Path $packageRoot 'microsoft.windows.sdk.buildtools/10.0.28000.2957') -Recurse -Filter makeappx.exe | Where-Object FullName -Match '\\x64\\' | Select-Object -First 1).FullName
}
if (!$makeappx) { throw 'MakeAppx hittades inte.' }
& $makeappx pack /d $layout /p "$PSScriptRoot/../artifacts/WindowsSoundNotifier.ListenerTest.msix" /o
if ($LASTEXITCODE -ne 0) { throw 'Paketering misslyckades.' }
Write-Host 'MSIX byggd, ännu osignerad. Ingen installation eller certifikatändring har gjorts.'
