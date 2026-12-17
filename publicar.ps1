# Genera un único GitUpdater.exe autocontenido (no hace falta instalar .NET en el otro equipo).
# Uso:  .\publicar.ps1            -> dist\GitUpdater.exe para Windows de 64 bits
#       .\publicar.ps1 -Runtime win-arm64
param(
    [string]$Runtime = 'win-x64',
    [string]$Salida = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet publish GitUpdater.App -c Release -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -p:DebugSymbols=false -o $Salida
if ($LASTEXITCODE -ne 0) { throw 'La publicación ha fallado.' }

$exe = Join-Path $Salida 'GitUpdater.exe'
'{0}  ({1:N1} MB)' -f $exe, ((Get-Item $exe).Length / 1MB)
