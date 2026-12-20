# Genera las dos versiones de GitUpdater en la carpeta dist:
#   GitUpdater.exe        autocontenido (~47 MB): lleva .NET dentro y funciona en cualquier Windows de 64 bits.
#   GitUpdater-Light.exe  ligero (~1-2 MB): si el equipo no tiene .NET 10, ofrece descargarlo e instalarlo (con firma verificada).
#   GitUpdater-Setup-x.y.z.exe  instalador (solo si está Inno Setup 6); instala la versión autocontenida.
# Uso:  .\publicar.ps1
#       .\publicar.ps1 -Salida C:\otra\carpeta
#       .\publicar.ps1 -Version 1.2.3     (sin preguntar)
# Pregunta la versión; con Intro se queda la actual. Si cambia, la anota en el proyecto y en CHANGELOG.md
# (la sección «## Sin publicar» pasa a llevar ese número). No hace commit.
# Si GitUpdater está abierto desde dist, ciérralo antes (Windows no deja sobrescribir un exe en marcha).
param(
    [string]$Salida = (Join-Path $PSScriptRoot 'dist'),
    [string]$Version
)

$ErrorActionPreference = 'Stop'
# Si se lanza con doble clic, la ventana no se cierra sin enseñar el error.
trap {
    Write-Host "`nERROR: $($_.Exception.Message)" -ForegroundColor Red
    if (-not [Console]::IsInputRedirected) { Read-Host 'Pulsa Intro para cerrar' | Out-Null }
    exit 1
}
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force $Salida | Out-Null

# Cambia un texto en un archivo UTF-8 sin tocar el resto (ni la marca inicial, si la tenía).
function Edit-Text([string]$Ruta, [string]$Patron, [string]$Nuevo) {
    $ruta = Join-Path $PSScriptRoot $Ruta
    $bytes = [IO.File]::ReadAllBytes($ruta)
    $marca = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $texto = [IO.File]::ReadAllText($ruta)
    [IO.File]::WriteAllText($ruta, [regex]::Replace($texto, $Patron, $Nuevo), (New-Object Text.UTF8Encoding $marca))
}

# 0) Versión
$proyecto = 'GitUpdater.App\GitUpdater.App.csproj'
$actual = ([regex]::Match([IO.File]::ReadAllText((Join-Path $PSScriptRoot $proyecto)), '<Version>([^<]+)</Version>')).Groups[1].Value
if (-not $Version) {
    do {
        $Version = (Read-Host "Versión a publicar (Intro = $actual)").Trim()
        if (-not $Version) { $Version = $actual }
        $valida = $Version -match '^\d+\.\d+\.\d+$'
        if (-not $valida) { Write-Warning 'Escríbela como 1.2.3'; $Version = '' }
    } until ($valida)
}
elseif ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versión no válida: $Version (escríbela como 1.2.3)" }

if ($Version -ne $actual) {
    Edit-Text $proyecto '<Version>[^<]+</Version>' "<Version>$Version</Version>"
    Edit-Text 'instalador\GitUpdater.iss' ([regex]::Escape($actual)) $Version
    Write-Host "Versión cambiada de $actual a $Version (subir-release.ps1 hará el commit)."
}
# Las notas pendientes pasan a la versión que se publica (van dentro del programa, así que antes de compilar).
Edit-Text 'CHANGELOG.md' '(?m)^## Sin publicar(?=\r?$)' "## $Version"

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('gitupdater-pub-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$completo = Join-Path $tmp 'completo'
$carga = Join-Path $tmp 'carga'
$lanz = Join-Path $tmp 'lanzador'
try {
    # 1) Versión autocontenida
    dotnet publish GitUpdater.App -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false -o $completo
    if ($LASTEXITCODE -ne 0) { throw 'La publicación autocontenida ha fallado.' }

    # 2) Versión ligera: la aplicación sin .NET, metida dentro del lanzador
    dotnet publish GitUpdater.App -c Release -r win-x64 --self-contained false `
        -p:Light=true -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $carga
    if ($LASTEXITCODE -ne 0) { throw 'La publicación de la carga ha fallado.' }

    # El lanzador se compila con el compilador de C# que trae Windows (.NET Framework 4.x): no necesita nada más instalado
    # y el resultado arranca en cualquier Windows 10/11. Por eso está escrito en C# 5.
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path $csc)) { throw "No se encuentra $csc" }
    New-Item -ItemType Directory -Force $lanz | Out-Null
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
        "/out:$lanz\GitUpdater-Light.exe" "/win32icon:$PSScriptRoot\GitUpdater.App\app.ico" "/win32manifest:$PSScriptRoot\GitUpdater.Launcher\app.manifest" `
        "/resource:$carga\GitUpdater.exe,payload.exe" /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
        "$PSScriptRoot\GitUpdater.Launcher\Program.cs"
    if ($LASTEXITCODE -ne 0) { throw 'La compilación del lanzador ha fallado.' }

    foreach ($par in @(@((Join-Path $completo 'GitUpdater.exe'), 'GitUpdater.exe'), @((Join-Path $lanz 'GitUpdater-Light.exe'), 'GitUpdater-Light.exe'))) {
        $destino = Join-Path $Salida $par[1]
        try { Copy-Item $par[0] $destino -Force }
        catch { throw "No se pudo escribir $destino. ¿Está abierto? Ciérralo (icono de la bandeja > Salir) y vuelve a ejecutar." }
        '{0}  ({1:N1} MB)' -f $destino, ((Get-Item $destino).Length / 1MB)
    }

    # 3) Instalador, si Inno Setup está en el equipo
    $iscc = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) {
        Write-Warning 'No se ha generado el instalador: falta Inno Setup 6 (https://jrsoftware.org/isdl.php).'
    }
    else {
        $destino = (Resolve-Path $Salida).Path
        & $iscc /Qp "/DVersion=$Version" "/DDist=$destino" 'instalador\GitUpdater.iss'
        if ($LASTEXITCODE -ne 0) { throw 'La creación del instalador ha fallado.' }
        $setup = Join-Path $destino "GitUpdater-Setup-$Version.exe"
        '{0}  ({1:N1} MB)' -f $setup, ((Get-Item $setup).Length / 1MB)
    }
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
