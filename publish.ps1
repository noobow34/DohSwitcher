# 配布用の単一exeを publish フォルダーに作成する (.NETのインストール不要で動く)
$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot 'publish'
dotnet publish (Join-Path $PSScriptRoot 'DohSwitcher/DohSwitcher.csproj') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $output --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Get-Item (Join-Path $output 'DohSwitcher.exe') | Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
