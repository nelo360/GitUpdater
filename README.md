# GitUpdater

Aplicación de bandeja para Windows que hace `git pull` en todos tus repositorios y te resume lo que ha pasado.

## Uso

1. Ejecuta `GitUpdater.exe` (no necesita instalar .NET; sí necesita [git](https://git-scm.com) instalado).
2. En **Ajustes** elige las carpetas donde buscar, cuándo ejecutar y si quieres que arranque con Windows.
3. Pulsa **Actualizar ahora**. Al cerrar la ventana la aplicación sigue en la bandeja; se sale con *Salir* en el menú del icono.

`GitUpdater.exe --background` arranca directamente en la bandeja (es lo que usa el inicio con Windows).

## Qué hace con cada repositorio

Solo avanza la rama cuando es un *fast-forward*. Nunca hace commits de fusión, rebase ni stash por su cuenta,
y no deja ningún repositorio a medias.

| Estado | Significado |
|---|---|
| Actualizado / Al día | Se bajaron commits nuevos / no había nada nuevo |
| Divergente | Hay commits locales y remotos; indica si se pueden fusionar sin conflictos |
| Conflicto | Al fusionar chocarían ciertos archivos, o ya había conflictos sin resolver |
| Error | Red, credenciales, cambios sin guardar que se sobrescribirían, rama remota borrada… |
| Omitido | Sin remoto, sin rama remota asociada, sin commits o con HEAD suelto |

La columna **Último pull** muestra cuándo se bajaron cambios por última vez en cada repositorio; la fecha se
conserva aunque las siguientes ejecuciones los encuentren al día (se guarda en `pull-dates.json`).

Avisos (no impiden el pull): commits sin subir y muchos archivos con cambios sin guardar.
Los archivos que git marca como modificados sin que su contenido haya cambiado (finales de línea con
`core.autocrlf`) se refrescan solos antes del pull.

Con el botón derecho sobre un repositorio: abrir carpeta, terminal o VS Code, copiar el comando sugerido y
**Resolver** (guardar cambios con stash + pull, o fusionar), siempre pidiendo confirmación.

## Datos

`%AppData%\GitUpdater`: `settings.json`, `history.json` (últimas 50 ejecuciones), `last-run.json` y `pull-dates.json`.

## Compilar

```powershell
.\publicar.ps1                      # dist\GitUpdater.exe (win-x64, un solo archivo)
dotnet run --project GitUpdater.Tests   # pruebas con repositorios git reales en una carpeta temporal
```

- `GitUpdater.Core`: búsqueda, actualización de repositorios, ajustes e historial (sin interfaz).
- `GitUpdater.App`: ventana, bandeja, inicio con Windows y programación.
- `GitUpdater.Tests`: pruebas de extremo a extremo y capturas de las ventanas (`... GitUpdater.Tests.dll ui <carpeta>`).
