# Publica en GitLab (Releases) lo que generó publicar.ps1, para que la app pueda actualizarse sola.
# Orden:  .\publicar.ps1  →  commit  →  git push  →  .\subir-release.ps1
# Necesita un token de GitLab con permiso «api»: variable GITLAB_TOKEN o se pide al ejecutar (no se guarda).
#       .\subir-release.ps1 -Simular     solo comprueba y enseña lo que subiría
param(
    [string]$Carpeta = (Join-Path $PSScriptRoot 'dist'),
    [switch]$Simular
)

$ErrorActionPreference = 'Stop'
# Si se lanza con doble clic, la ventana no se cierra sin enseñar el error.
trap {
    Write-Host "`nERROR: $($_.Exception.Message)" -ForegroundColor Red
    if (-not [Console]::IsInputRedirected) { Read-Host 'Pulsa Intro para cerrar' | Out-Null }
    exit 1
}
Set-Location $PSScriptRoot
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$proyecto = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'GitUpdater.App\GitUpdater.App.csproj'))
$version = ([regex]::Match($proyecto, '<Version>([^<]+)</Version>')).Groups[1].Value
$tag = "v$version"

$nombres = 'GitUpdater.exe', 'GitUpdater-Light.exe', "GitUpdater-Setup-$version.exe"
$archivos = foreach ($n in $nombres) {
    $ruta = Join-Path $Carpeta $n
    if (-not (Test-Path $ruta)) { throw "Falta $ruta. Ejecuta antes .\publicar.ps1" }
    Get-Item $ruta
}
if (-not $archivos[0].VersionInfo.FileVersion.StartsWith($version)) {
    throw "dist\GitUpdater.exe es la versión $($archivos[0].VersionInfo.FileVersion) y el proyecto dice $version. Vuelve a ejecutar .\publicar.ps1"
}

# La versión se etiqueta sobre el commit actual: tiene que estar guardado y subido.
$commit = (git rev-parse HEAD).Trim()
$pendiente = @(git status --porcelain)
$subido = @(git branch -r --contains $commit)
$aviso = if ($pendiente.Count) { "Hay cambios sin commit (haz commit y git push):`n" + ($pendiente -join "`n") } elseif (-not $subido.Count) { 'El último commit no está subido (git push).' } else { '' }
if ($aviso) { if ($Simular) { Write-Warning $aviso } else { throw $aviso } }

$origen = (git remote get-url origin).Trim()
if ($origen -notmatch 'gitlab\.com[:/](?<p>.+?)(\.git)?/?$') { throw "El remoto origin no es de gitlab.com: $origen" }
$api = 'https://gitlab.com/api/v4/projects/' + [uri]::EscapeDataString($Matches.p)

$notas = ([regex]::Match([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'CHANGELOG.md')),
        "(?ms)^## $([regex]::Escape($version))\s*?\r?\n(.*?)(?=^## |\z)")).Groups[1].Value.Trim()

$temporal = Join-Path ([IO.Path]::GetTempPath()) ('gitupdater-rel-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $temporal | Out-Null
try {
    $sumas = Join-Path $temporal 'SHA256SUMS.txt'
    $lineas = foreach ($a in $archivos) { '{0}  {1}' -f (Get-FileHash $a.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $a.Name }
    [IO.File]::WriteAllText($sumas, (($lineas -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
    $archivos = @($archivos) + (Get-Item $sumas)

    Write-Host "Versión $tag sobre $($commit.Substring(0, 7))"
    $archivos | ForEach-Object { '  {0}  ({1:N1} MB)' -f $_.Name, ($_.Length / 1MB) }
    if ($Simular) { Write-Host 'Simulación: no se ha subido nada.'; return }
    if ((Read-Host "¿Publicar $tag en GitLab? (s/N)") -ne 's') { return }

    $token = $env:GITLAB_TOKEN
    if (-not $token) {
        $seguro = Read-Host 'Token de GitLab (permiso api)' -AsSecureString
        $token = (New-Object Net.NetworkCredential '', $seguro).Password
    }
    $cabecera = @{ 'PRIVATE-TOKEN' = $token }

    $enlaces = foreach ($a in $archivos) {
        $url = "$api/packages/generic/gitupdater/$version/$($a.Name)"
        Write-Host "Subiendo $($a.Name)..."
        Invoke-RestMethod -Method Put -Uri $url -Headers $cabecera -InFile $a.FullName -ContentType 'application/octet-stream' | Out-Null
        @{ name = $a.Name; url = $url; link_type = 'package' }
    }
    $cuerpo = @{ tag_name = $tag; ref = $commit; name = "GitUpdater $version"; description = $notas; assets = @{ links = @($enlaces) } } | ConvertTo-Json -Depth 5
    Invoke-RestMethod -Method Post -Uri "$api/releases" -Headers $cabecera -Body ([Text.Encoding]::UTF8.GetBytes($cuerpo)) -ContentType 'application/json; charset=utf-8' | Out-Null
    Write-Host "Publicada. El proyecto de GitLab (con su registro de paquetes) tiene que ser público para que la app la vea."
    if (-not [Console]::IsInputRedirected) { Read-Host 'Pulsa Intro para cerrar' | Out-Null }
}
finally {
    Remove-Item $temporal -Recurse -Force -ErrorAction SilentlyContinue
}
