# Publica en GitLab y en GitHub (Releases) lo que generó publicar.ps1. La app se actualiza sola desde GitLab;
# GitHub es el escaparate para descargar.
# Orden:  .\publicar.ps1  →  .\subir-release.ps1
# Hace él el commit del cambio de versión y el push a los dos. Lo demás tiene que estar ya en un commit.
# Los servidores se toman de los remotos de git que apunten a gitlab.com y a github.com.
# Tokens: variables GITLAB_TOKEN y GITHUB_TOKEN, o se piden al ejecutar y, si quieres, se guardan cifrados para tu
# usuario de Windows en %APPDATA%\GitUpdater-publicar (fuera del proyecto). Uno rechazado se borra solo.
#       .\subir-release.ps1 -Olvidar        borra los tokens guardados
#   GitLab: permiso «api».  GitHub: token «fine-grained» con «Contents: Read and write» sobre el repositorio.
# Si la versión ya está publicada en uno de los dos, se salta ese.
#       .\subir-release.ps1 -Simular        solo comprueba y enseña lo que subiría
#       .\subir-release.ps1 -Solo github    publica en uno solo
param(
    [string]$Carpeta = (Join-Path $PSScriptRoot 'dist'),
    [switch]$Simular,
    [switch]$Olvidar,
    [ValidateSet('gitlab', 'github')][string]$Solo
)

$ErrorActionPreference = 'Stop'
# Si se lanza con doble clic, la ventana no se cierra sin enseñar el error.
trap {
    Write-Host "`nERROR: $($_.Exception.Message)" -ForegroundColor Red
    if (-not [Console]::IsInputRedirected) { Read-Host 'Pulsa Intro para cerrar' | Out-Null }
    exit 1
}
Set-Location $PSScriptRoot
$guardados = Join-Path $env:APPDATA 'GitUpdater-publicar'
if ($Olvidar) {
    Remove-Item (Join-Path $guardados '*.token') -ErrorAction SilentlyContinue
    Write-Host 'Tokens guardados borrados. Siguen siendo válidos hasta que los revoques en GitLab o GitHub.'
    return
}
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

$destinos = [ordered]@{}
$remotos = @{}
foreach ($remoto in @(git remote)) {
    $url = (git remote get-url $remoto).Trim()
    if ($url -match '(?<servidor>gitlab|github)\.com[:/](?<p>.+?)(\.git)?/?$') {
        if (-not $destinos.Contains($Matches.servidor)) { $destinos[$Matches.servidor] = $Matches.p; $remotos[$Matches.servidor] = $remoto }
    }
}
if ($Solo) {
    if (-not $destinos.Contains($Solo)) { throw "Ningún remoto de git apunta a $Solo.com" }
    $destinos = @{ $Solo = $destinos[$Solo] }
}
if (-not $destinos.Count) { throw 'Ningún remoto de git apunta a gitlab.com ni a github.com.' }

# La versión se etiqueta sobre el commit actual, que tiene que estar en el servidor. publicar.ps1 deja sin guardar
# solo el cambio de versión; cualquier otra cosa pendiente puede no estar en los ejecutables, así que se para.
$deVersion = 'CHANGELOG.md', 'GitUpdater.App/GitUpdater.App.csproj', 'instalador/GitUpdater.iss'
$pendiente = @(git status --porcelain | ForEach-Object { $_.Substring(3) })
$otros = @($pendiente | Where-Object { $deVersion -notcontains $_ })
if ($otros.Count) {
    $aviso = "Hay cambios sin commit que no son de la versión. Guárdalos o quítalos y vuelve a ejecutar .\publicar.ps1:`n" + ($otros -join "`n")
    if ($Simular) { Write-Warning $aviso } else { throw $aviso }
}
$rama = git symbolic-ref --short -q HEAD
if (-not $rama) { throw 'No estás en ninguna rama: cambia a la que quieras publicar.' }
if ($Simular) {
    if ($pendiente.Count) { Write-Host "Se haría el commit «Versión $version» con: $($pendiente -join ', ')" }
    foreach ($servidor in $destinos.Keys) { Write-Host "Se haría: git push $($remotos[$servidor]) $rama" }
}
else {
    if ($pendiente.Count) {
        git commit -q -m "Versión $version" -- $pendiente
        if ($LASTEXITCODE -ne 0) { throw 'No se pudo hacer el commit de la versión.' }
        Write-Host "Commit «Versión $version» hecho."
    }
    foreach ($servidor in $destinos.Keys) {
        Write-Host "Subiendo $rama a $($remotos[$servidor])…"
        git push $remotos[$servidor] $rama
        if ($LASTEXITCODE -ne 0) { throw "No se pudo subir a $($remotos[$servidor]). Arréglalo y vuelve a ejecutar .\subir-release.ps1" }
    }
}
$commit = (git rev-parse HEAD).Trim()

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
    $destinos.Keys | ForEach-Object { "  → $_.com/$($destinos[$_])" }
    if ($Simular) { Write-Host 'Simulación: no se ha subido nada.'; return }
    if ((Read-Host "¿Publicar $tag? (s/N)") -ne 's') { return }

    # La variable de entorno manda; si no, el guardado (cifrado con DPAPI: solo lo abre tu usuario en este equipo).
    function Get-Token([string]$Variable, [string]$Pregunta) {
        $valor = [Environment]::GetEnvironmentVariable($Variable)
        if ($valor) { return $valor }
        $archivo = Join-Path $guardados "$Variable.token"
        $seguro = $null
        if (Test-Path $archivo) {
            try { $seguro = ConvertTo-SecureString ([IO.File]::ReadAllText($archivo).Trim()) }
            catch { Write-Warning "No se puede leer el token guardado en $archivo; escríbelo de nuevo." }
        }
        $nuevo = -not $seguro
        if ($nuevo) { $seguro = Read-Host $Pregunta -AsSecureString }
        if ($nuevo -and $seguro.Length -and (Read-Host '¿Guardarlo cifrado para la próxima vez? (s/N)') -eq 's') {
            New-Item -ItemType Directory -Force $guardados | Out-Null
            [IO.File]::WriteAllText($archivo, (ConvertFrom-SecureString $seguro))
        }
        (New-Object Net.NetworkCredential '', $seguro).Password
    }

    # Un token caducado o revocado no debe quedarse guardado fallando cada vez.
    function Remove-RejectedToken([string]$Variable, $Fallo) {
        if ($Fallo.Exception.Response -and [int]$Fallo.Exception.Response.StatusCode -eq 401) {
            Remove-Item (Join-Path $guardados "$Variable.token") -ErrorAction SilentlyContinue
            throw "El token de $Variable no vale (401). Si estaba guardado, se ha borrado: vuelve a ejecutar y pega uno nuevo."
        }
    }

    # ¿Existe ya? Un 404 es que no; cualquier otro fallo (token, red) detiene la publicación.
    function Test-Release([string]$Url, $Cabecera) {
        try { Invoke-RestMethod -Uri $Url -Headers $Cabecera | Out-Null; $true }
        catch { if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) { $false } else { throw } }
    }

    function Publish-GitLab([string]$Proyecto) {
        $api = 'https://gitlab.com/api/v4/projects/' + [uri]::EscapeDataString($Proyecto)
        $cabecera = @{ 'PRIVATE-TOKEN' = (Get-Token 'GITLAB_TOKEN' 'Token de GitLab (permiso api)') }
        if (Test-Release "$api/releases/$tag" $cabecera) { Write-Warning "GitLab ya tiene $tag; no se toca."; return }
        $enlaces = foreach ($a in $archivos) {
            $url = "$api/packages/generic/gitupdater/$version/$($a.Name)"
            Write-Host "GitLab: subiendo $($a.Name)..."
            Invoke-RestMethod -Method Put -Uri $url -Headers $cabecera -InFile $a.FullName -ContentType 'application/octet-stream' | Out-Null
            @{ name = $a.Name; url = $url; link_type = 'package' }
        }
        $cuerpo = @{ tag_name = $tag; ref = $commit; name = "GitUpdater $version"; description = $notas; assets = @{ links = @($enlaces) } } | ConvertTo-Json -Depth 5
        Invoke-RestMethod -Method Post -Uri "$api/releases" -Headers $cabecera -Body ([Text.Encoding]::UTF8.GetBytes($cuerpo)) -ContentType 'application/json; charset=utf-8' | Out-Null
        Write-Host 'Publicada en GitLab. El proyecto (con su registro de paquetes) tiene que ser público para que la app la vea.'
    }

    function Publish-GitHub([string]$Proyecto) {
        $api = "https://api.github.com/repos/$Proyecto"
        $cabecera = @{ Authorization = "Bearer $(Get-Token 'GITHUB_TOKEN' 'Token de GitHub (Contents: Read and write)')"; Accept = 'application/vnd.github+json' }
        if (Test-Release "$api/releases/tags/$tag" $cabecera) { Write-Warning "GitHub ya tiene $tag; no se toca."; return }
        try { Invoke-RestMethod -Uri "$api/commits/$commit" -Headers $cabecera | Out-Null }
        catch { throw "GitHub no tiene el commit $($commit.Substring(0, 7)) o el token no da acceso. Súbelo antes (git push github main)." }
        # Se crea como borrador y se publica al final: si falla una subida no queda una versión a medias a la vista.
        $cuerpo = @{ tag_name = $tag; target_commitish = $commit; name = "GitUpdater $version"; body = $notas; draft = $true } | ConvertTo-Json
        $release = Invoke-RestMethod -Method Post -Uri "$api/releases" -Headers $cabecera -Body ([Text.Encoding]::UTF8.GetBytes($cuerpo)) -ContentType 'application/json; charset=utf-8'
        $subida = $release.upload_url -replace '\{.*$', ''
        foreach ($a in $archivos) {
            Write-Host "GitHub: subiendo $($a.Name)..."
            Invoke-RestMethod -Method Post -Uri "$($subida)?name=$($a.Name)" -Headers $cabecera -InFile $a.FullName -ContentType 'application/octet-stream' | Out-Null
        }
        Invoke-RestMethod -Method Patch -Uri "$api/releases/$($release.id)" -Headers $cabecera -Body '{"draft":false}' -ContentType 'application/json' | Out-Null
        Write-Host "Publicada en GitHub: https://github.com/$Proyecto/releases/tag/$tag"
    }

    if ($destinos.Contains('gitlab')) {
        try { Publish-GitLab $destinos['gitlab'] } catch { Remove-RejectedToken 'GITLAB_TOKEN' $_; throw }
    }
    if ($destinos.Contains('github')) {
        try { Publish-GitHub $destinos['github'] } catch { Remove-RejectedToken 'GITHUB_TOKEN' $_; throw }
    }
    if (-not [Console]::IsInputRedirected) { Read-Host 'Pulsa Intro para cerrar' | Out-Null }
}
finally {
    Remove-Item $temporal -Recurse -Force -ErrorAction SilentlyContinue
}
