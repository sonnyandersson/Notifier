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
# Same speaker icon as the tray icon (src/WindowsSoundNotifier.ListenerTest/AppIcon.cs), drawn on a 64-unit grid and scaled.
# Transparent background so the taskbar, Start menu and tray show the same icon.
foreach ($item in @(@('StoreLogo',200),@('Logo150',600),@('Logo44',176))) {
    $size = [int]$item[1]; $k = $size / 64.0
    $bitmap = [Drawing.Bitmap]::new($size, $size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.Clear([Drawing.Color]::Transparent)
    $blue = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(37,99,235))
    $graphics.FillEllipse($blue, 2*$k, 2*$k, 60*$k, 60*$k)
    $points = @(@(14,25),@(23,25),@(33,16),@(33,48),@(23,39),@(14,39)) | ForEach-Object { [Drawing.PointF]::new($_[0]*$k, $_[1]*$k) }
    $graphics.FillPolygon([Drawing.Brushes]::White, [Drawing.PointF[]]$points)
    $pen = [Drawing.Pen]::new([Drawing.Color]::White, 4*$k); $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $graphics.DrawArc($pen, 29*$k, 20*$k, 17*$k, 24*$k, -60, 120); $graphics.DrawArc($pen, 29*$k, 13*$k, 27*$k, 38*$k, -60, 120)
    $bitmap.Save("$layout/Assets/$($item[0]).png", [Drawing.Imaging.ImageFormat]::Png)
    $pen.Dispose(); $blue.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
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
