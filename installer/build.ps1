# Builds installer\out\Afterglow-Setup-<version>.exe, which downloads the AI model if it is ticked.
# -WithAi puts the model inside instead (3 GB, works with no internet). -Test makes a separate "Afterglow test" copy instead.
param([switch]$Test, [switch]$WithAi, [switch]$SkipPublish)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = "$PSScriptRoot\app"
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
if (-not $SkipPublish) {
    if (Test-Path $app) { Remove-Item $app -Recurse -Force }
    # .NET goes in with it, so nothing else has to be installed.
    dotnet publish "$root\src\App" -c Release -r win-x64 --self-contained -o $app -v q -nologo
    if ($LASTEXITCODE) { throw 'The app did not build.' }
}
$version = (Get-Item "$app\Afterglow.exe").VersionInfo.FileVersion -replace '\.0$', ''
$with = @("/DAppVersion=$version", '/Q'); if ($Test) { $with += '/DTest' }; if (-not $WithAi) { $with += '/DOnline' }
& $iscc @with "$PSScriptRoot\Afterglow.iss"
if ($LASTEXITCODE) { throw 'The installer did not build.' }
Get-ChildItem "$PSScriptRoot\out\*.exe" | ForEach-Object { '{0}  {1:N0} MB' -f $_.FullName, ($_.Length / 1MB) }
