param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$project = Join-Path $PSScriptRoot '../src/WindowsSoundNotifier.AudioTest/WindowsSoundNotifier.AudioTest.csproj'
$output = Join-Path $PSScriptRoot '../artifacts/audio-test-win-x64'
& $Dotnet publish $project -c Release -r win-x64 --self-contained true -o $output
if ($LASTEXITCODE -ne 0) { throw 'Bygget misslyckades.' }
Write-Host "Ljudtest byggt: $output"
