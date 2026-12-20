# GitUpdater

[English](README.md) · **Español**

Aplicación de bandeja para Windows que hace `git pull` en todos tus repositorios, te dice cuáles tienen commits por
subir y te deja subirlos, con un resumen de todo lo que ha pasado.

## Qué ofrece

- **Actualizar o solo comprobar** todos los repositorios de las carpetas que elijas, a mano o programado.
- **Seguro por diseño:** solo avanza la rama (*fast-forward*). Nunca fusiona, hace rebase ni stash por su cuenta, y
  nunca fuerza un push.
- **El estado de un vistazo:** filas con color, commits por subir y por bajar, cambios sin guardar, último pull y push.
- **Git del día a día:** commit, historial, ramas y tags, stash, clonar, crear repositorios y cambiar el remoto.
- **Explorador y editor** de cada repositorio: editar archivos, revisar los cambios, hacer commit (archivos enteros o por bloques), subir y buscar, sin salir de la aplicación (versión completa).
- **Pasar cambios** de un lado a otro en la comparación y guardar el resultado.
- **Comparar** archivos y carpetas lado a lado, y ver cualquier diff en dos columnas (versión completa).
- **Sin molestar:** icono en la bandeja, inicio con Windows, notificaciones y aviso al apagar si quedan commits sin subir.
- **Temas:** claro, oscuro, consola, Nord, Solarized claro, medianoche o automático según Windows.

## Descargar e instalar

Los archivos están en [Releases](https://github.com/nelo360/GitUpdater/releases).

| Archivo | Tamaño | Cuándo usarlo |
|---|---|---|
| `GitUpdater-Setup-x.y.z.exe` | ~48 MB | Instalador. Instala para el usuario actual, sin permisos de administrador. |
| `GitUpdater.exe` | ~47 MB | Portátil. Lleva .NET dentro y funciona en Windows de 64 bits sin instalar nada. |
| `GitUpdater-Light.exe` | ~0,4 MB | Lanzador pequeño. Si falta el .NET 10 Desktop Runtime, ofrece descargarlo de Microsoft, comprueba su firma e instalarlo. |

La versión **Light** no tiene explorador ni editor, comparador, notificaciones con botones, asistente de claves SSH ni actualizador interno.

Los ejecutables no están firmados, así que SmartScreen puede avisar.

**Requisitos:** Windows 10 (1809) o posterior de 64 bits y [git](https://git-scm.com). Si no encuentra git, la
aplicación ofrece descargar Git for Windows de su página oficial de GitHub, comprobando antes el SHA-256 y la firma
digital. Siempre pregunta antes de descargar o instalar.

## Primeros pasos

1. Ejecuta la aplicación.
2. En **Herramientas > Ajustes** elige las carpetas donde están tus repositorios.
3. Pulsa **Actualizar ahora** (hace pull) o **Comprobar** (solo consulta, sin cambiar nada).

Al cerrar la ventana la aplicación sigue en la bandeja; se sale con **Salir** en el menú del icono.
`GitUpdater.exe --background` arranca directamente en la bandeja.

## Estados

| Estado | Significado |
|---|---|
| Actualizado / Al día | Se bajaron commits nuevos / no había nada nuevo |
| Por bajar | El servidor tiene commits que aún no tienes (al comprobar) |
| Por subir | Tienes commits sin subir |
| Divergente | Hay commits locales y remotos; indica si se pueden fusionar sin conflictos |
| Conflicto | Al fusionar chocarían algunos archivos, o ya había conflictos sin resolver |
| Error | Red, credenciales, cambios que se sobrescribirían, rama remota borrada… |
| Omitido | Sin remoto, sin rama remota asociada, sin commits o con HEAD suelto |

## Qué puedes hacer

- **Botón derecho sobre un repositorio:** comprobar, actualizar, subir, resolver, hacer commit, historial y README,
  ramas y tags (crear, clonar, borrar, fusionar avisando de conflictos, comparar, traer un commit y limpiar fusionadas),
  stash, abrir carpeta, terminal, VS Code o la web. El doble clic hace la acción que elijas en Ajustes.
- **Subir pendientes:** enseña los commits sin subir y sube los repositorios que marques.
- **Varios remotos** (por ejemplo GitLab y GitHub): se ve el estado de cada uno y se puede subir a todos a la vez.
  Solo se baja del remoto que sigue la rama.
- **Repositorio:** crear, clonar o explorar un remoto antes de clonarlo.
- **Ver:** novedades de todos tus repositorios, consola en vivo con cada comando de git y registros guardados.
- **Commits y tags:** doble clic para abrirlos o deja el ratón encima para previsualizarlos.
- **Herramientas > Comparar archivos o carpetas** (versión completa): archivos lado a lado y árbol de carpetas; `F8` y
  `Mayús+F8` saltan entre diferencias. Es de solo lectura.

Dentro del programa, `F1` abre la ayuda completa. Atajos: `Ctrl+F` buscar, `Ctrl+Ñ` consola.

## Credenciales y privacidad

GitUpdater **nunca guarda contraseñas ni tokens**. Las credenciales HTTPS se entregan a `git credential`, que las deja
en el Administrador de credenciales de Windows (Git Credential Manager). Con SSH se usan tus claves. En los registros
los secretos se ocultan.

Ajustes, historial y registros se guardan en `%AppData%\GitUpdater`.

Además de tus servidores git, la aplicación consulta una vez al día github.com y builds.dotnet.microsoft.com para ver
si hay versiones nuevas de git y .NET (se desactiva en Ajustes), y la versión completa mira en GitLab si hay una
versión nueva de GitUpdater.

## Compilar desde el código

Hace falta el SDK de .NET 10, e Inno Setup 6 para generar el instalador.

```powershell
dotnet run --project GitUpdater.Tests   # pruebas de extremo a extremo con repositorios git reales en una carpeta temporal
.\publicar.ps1                          # genera los dos ejecutables y el instalador en dist\
```

`publicar.ps1` pregunta la versión (Intro deja la actual). Si GitUpdater está abierto desde `dist`, ciérralo antes.

| Proyecto | Contenido |
|---|---|
| `GitUpdater.Core` | Búsqueda, actualización, push, comparación, cuentas, instaladores y ajustes (sin interfaz) |
| `GitUpdater.App` | Ventana (Windows Forms), bandeja, inicio con Windows y programación |
| `GitUpdater.Launcher` | Lanzador de la versión Light (C# 5, se compila con el `csc.exe` que trae Windows) |
| `GitUpdater.Tests` | Pruebas de extremo a extremo y capturas de las ventanas (`GitUpdater.Tests.dll ui <carpeta>`) |

Los cambios se apuntan en `CHANGELOG.md` bajo `## Sin publicar`.

### Publicar una versión (mantenimiento)

El actualizador interno lee las Releases de **GitLab**, así que ese proyecto tiene que seguir siendo público. Las de
GitHub son para descargar.

1. Haz commit de tu trabajo y ejecuta `.\publicar.ps1`.
2. `.\subir-release.ps1` hace el commit del cambio de versión, sube a los dos y publica en los dos (`-Simular` solo comprueba, `-Solo github` publica en uno). Pide un token
   de GitLab con permiso `api` y uno de GitHub con `Contents: Read and write`.

## Licencia

[MIT](LICENSE) © 2026 nelo360

El editor de la versión completa usa [Scintilla5.NET](https://github.com/desjarlais/Scintilla.NET) (MIT), con Scintilla y Lexilla de Neil Hodgson.
