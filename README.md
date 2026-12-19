# GitUpdater

Aplicación de bandeja para Windows que hace `git pull` en todos tus repositorios, te dice cuáles tienen commits
por subir y te deja subirlos, todo con un resumen de lo que ha pasado.

## Versión y ayuda

La versión actual es la que figura en [CHANGELOG.md](CHANGELOG.md). Dentro del programa, el menú **Ayuda** (`F1`) tiene la
ayuda, los cambios de cada versión y la información del equipo.

## Instalar

`GitUpdater-Setup-x.y.z.exe` instala para el usuario actual en `%LocalAppData%\Programs\GitUpdater` (sin permisos de
administrador), con acceso en el menú Inicio. Se desinstala desde Windows, que quita también el arranque automático y
conserva los ajustes. Para actualizar, ejecuta el instalador nuevo. Como no está firmado, SmartScreen puede avisar.

## Qué versión usar

| Archivo | Tamaño | Cuándo |
|---|---|---|
| `GitUpdater.exe` | ~47 MB | Lleva .NET dentro. Funciona en cualquier Windows de 64 bits sin instalar nada. |
| `GitUpdater-Light.exe` | ~0,4 MB | Si el equipo no tiene .NET 10 (Desktop Runtime), te lo ofrece: lo descarga del enlace oficial de Microsoft, comprueba su firma digital y lo instala (Windows pide permiso de administrador). Después arranca la aplicación, que deja en `%LocalAppData%\GitUpdater\app`. |

Hacen lo mismo salvo las notificaciones con botones, el asistente de claves SSH y el actualizador interno, que solo están en `GitUpdater.exe` (y el instalador): la Light se queda
en lo básico para seguir pesando poco. Ambas necesitan [git](https://git-scm.com); si no lo encuentran, **Ajustes > Avanzado**
(o el aviso al pulsar *Actualizar*) ofrece descargar e instalar Git for Windows desde su página oficial de GitHub,
verificando el SHA-256 publicado y la firma digital antes de ejecutarlo. Siempre se pregunta antes de descargar o instalar.

Una vez al día se consulta (en github.com y builds.dotnet.microsoft.com) si hay versiones nuevas de git o del
.NET 10 Desktop Runtime instalado; si las hay, avisa. También desde **Ayuda > Buscar actualizaciones**.

## Uso

1. Ejecuta la aplicación.
2. En **Ajustes** elige las carpetas donde buscar, cuándo ejecutar y si quieres que arranque con Windows.
3. Pulsa **Actualizar ahora** (hace pull) o **Comprobar** (solo consulta el servidor y cuenta, sin cambiar nada).
   Al cerrar la ventana la aplicación sigue en la bandeja; se sale con *Salir* en el menú del icono.

`GitUpdater.exe --background` arranca directamente en la bandeja (es lo que usa el inicio con Windows).

## Qué hace con cada repositorio

Solo avanza la rama cuando es un *fast-forward*. Nunca hace commits de fusión, rebase ni stash por su cuenta,
y no deja ningún repositorio a medias. El push es siempre manual y nunca forzado.

| Estado | Significado |
|---|---|
| Actualizado / Al día | Se bajaron commits nuevos / no había nada nuevo |
| Por bajar | Solo en *Comprobar*: el servidor tiene commits que aún no tienes |
| Divergente | Hay commits locales y remotos; indica si se pueden fusionar sin conflictos |
| Conflicto | Al fusionar chocarían ciertos archivos, o ya había conflictos sin resolver |
| Error | Red, credenciales, cambios sin guardar que se sobrescribirían, rama remota borrada… |
| Omitido | Sin remoto, sin rama remota asociada, sin commits o con HEAD suelto |

Columnas: **Por subir** y **Por bajar** (commits de diferencia con el servidor) y **Último pull** (cuándo se bajaron
cambios por última vez; se conserva aunque las siguientes ejecuciones los encuentren al día) y **Último push** (el último hecho
desde este equipo, con GitUpdater o con otro programa). Las columnas se reordenan arrastrando su cabecera y el orden se recuerda. Al seleccionar un
repositorio, el panel de abajo enseña **qué commits trajo ese pull**.

Avisos (no impiden el pull): commits sin subir y muchos archivos con cambios sin guardar. La lista enseña además, sin
contarlo como aviso, cualquier cambio sin commit y los commits sin subir de otras ramas.
Los archivos que git marca como modificados sin que su contenido haya cambiado (finales de línea con
`core.autocrlf`) se refrescan solos antes del pull.

Se recuerdan el tamaño de la ventana y el orden y ancho de las columnas.

El cuadro **Buscar** (`Ctrl+F`, `Esc` lo vacía) filtra la lista por nombre, carpeta o rama.

### Cuentas, HTTPS y SSH

Las credenciales son independientes por servidor. En **Ajustes > Cuenta de git** se elige el protocolo preferido (para
clonar) y se pueden cambiar los remotos existentes, probando antes cada dirección nueva.

### Al apagar

Con la aplicación en la bandeja, si quedan commits sin subir en los repositorios de la lista, detiene el apagado o el
cierre de sesión y los enseña (opcionalmente, también los cambios sin commit). No sube nada.

### Subir (push)

**Subir pendientes…** lista los repositorios con commits sin subir y qué commits son; marcas uno o varios y los sube.

### Menú del icono de la bandeja

Actualizar, comprobar y **Subir todo lo pendiente…** (comprueba antes los servidores y abre esa misma lista);
**Cancelar** mientras hay algo en marcha; **Con problemas (n)** para abrir la carpeta o un terminal de los
repositorios que fallan; **Explorar remoto…**, **Ajustes…** y **Pausar las actualizaciones automáticas** (hasta que
lo desmarques o reinicies la aplicación).
Si el servidor rechaza el push porque tiene cosas que tú no tienes, no se pierde nada: te lo explica.

### Crear repositorios, commits y remoto

- **Repositorio > Nuevo…**: elige una carpeta (nueva o con archivos), la rama inicial, si crear un `README.md` y si hacer
  un primer commit con lo que haya. Opcionalmente asigna ya el remoto `origin` y sube la rama.
- **Hacer commit…** (botón derecho): marca los archivos que entran (todos por defecto) y escribe el mensaje.
  **Descartar…** quita los cambios de un archivo; lo quitado queda en el stash, así que se puede recuperar.
  Necesita tu nombre y correo en **Ajustes > Cuenta de git**.
- **Asignar / cambiar repositorio remoto…**: pega la dirección de GitHub/GitLab; puede consultar el servidor y enlazar la
  rama si ya existe allí, o subirla y enlazarla (`push -u`, nunca forzado). Si el servidor no responde, el remoto queda asignado y te avisa.

### Novedades

**Ver > Novedades…** junta en una lista los commits que han llegado a tus repositorios hoy, en los últimos 7 días o en
los últimos 30. Usa lo ya descargado (pulsa antes *Comprobar* o *Actualizar ahora*); doble clic enseña los cambios.

### Leer el historial y el README

Botón derecho → **Ver historial y README…** abre una ventana con el README de la rama remota y todos sus commits
(con buscador por mensaje, autor o hash, y el mensaje completo y los archivos cambiados de cada uno). Primero hace
`fetch`, así que se ve también lo que aún no has bajado; no toca tus ramas ni tus archivos.

En esa ventana, **Clonar a mi equipo…** clona el repositorio en la carpeta que elijas y lo añade a la lista.

**Repositorio > Explorar remoto…** hace lo mismo con cualquier dirección, sin clonarla en tus carpetas: se descarga solo el historial
(y el README) a `%AppData%\GitUpdater\explorar`, donde se borra a los 14 días sin usarse.

### Ver los cambios

En **Hacer commit…**, el botón *Ver cambios…* enseña línea a línea lo que vas a guardar. En el historial, doble clic
en un commit (o *Ver cambios del commit*) enseña lo que cambió.

**Deshacer el último commit…** quita el commit pero conserva sus cambios. Solo si aún no se ha subido.

### Stash

Botón derecho → **Stash…**: guarda los cambios a medias (también los archivos nuevos), mira qué contiene cada guardado,
recupéralo (dejándolo o quitándolo) o bórralo.

### Ramas y tags

Botón derecho → **Ramas y tags…**: crear, **clonar** (una rama o un tag nuevo a partir de otro, o traer a local una rama
del servidor, que queda enlazada), borrar, subir y cambiar de rama. Borrar pide confirmación; una rama con commits sin
fusionar pide una segunda, y borrar del servidor se avisa aparte. La rama actual no se puede borrar.

**Limpiar fusionadas…** lista las ramas locales que ya están enteras en la actual (nunca `main`, `master` ni `develop`) y
borra las que marques.

**Fusionar en la actual…** simula antes la fusión: si habría conflictos, dice en qué archivos y no toca nada.
**Comparar…** enseña qué commits tiene cada rama y no la otra, con sus cambios, y permite **traer un commit suelto**
(cherry-pick) a la rama actual.

### Menú del botón derecho (acepta varias filas para subir)

Abrir carpeta, terminal, VS Code o **la web** (GitHub, GitLab…); copiar ruta o comando sugerido; **Subir**;
**Resolver** (stash + pull, fusionar, **elegir otra rama remota** si la anterior se borró —también poda las ramas
remotas que ya no existen—, o **iniciar sesión / probar acceso**); actualizar o comprobar solo ese repositorio. Siempre pide confirmación.

## Consola de actividad

**Ver > Consola** (o `Ctrl+Ñ`) despliega abajo un registro en vivo de todo lo que hace la aplicación: cada comando de git
con su salida y su resultado (`✓ listo (1,2 s)` / `✗ código 1`), las descargas con su avance y verificación, y el resultado de
cada repositorio. Las consultas internas (rev-parse, status…) se ocultan salvo que marques **Detalle**. Se puede filtrar a
avisos y errores, copiar, limpiar y abrir los registros.

**Ver > Registros** enseña lo guardado, con filtro por tipo y búsqueda, y permite copiarlo, exportarlo a .zip o borrarlo. Hay un
archivo por día, que se divide al llegar a 5 MB; se borran los de más de 14 días y los más antiguos si pasan de 50 MB en total
(los dos límites se cambian en **Ajustes > Avanzado**).

Mientras una acción trabaja se ve una barra de progreso con el paso actual y el botón **Cancelar** la detiene. El éxito queda
en la línea de estado y en la consola; un fallo abre un cuadro.

Lo mismo se guarda en `%AppData%\GitUpdater\logs` (un `.log` por día, se borran a los 14 días), también cuando la aplicación
trabaja en la bandeja. Contraseñas, tokens y credenciales de las direcciones se ocultan siempre, y la salida de `git credential` no se registra.

## Cuenta de git y credenciales

En **Ajustes > Cuenta de git**: nombre y correo de los commits, estado del gestor de credenciales (con botón para
activar Git Credential Manager) y **Añadir credenciales (HTTPS)** para GitHub/GitLab (usa un token personal).

GitUpdater **nunca guarda contraseñas ni tokens**: se los entrega a `git credential approve`, que los deja en el
Administrador de credenciales de Windows. Con SSH no hace falta nada: se usan tus claves.

## Datos

`%AppData%\GitUpdater`: `settings.json`, `history.json` (últimas 50 ejecuciones), `last-run.json` y `pull-dates.json`.

## Compilar

Al publicar, el script pregunta la versión (Intro deja la actual). Los cambios se apuntan en `CHANGELOG.md` bajo
`## Sin publicar` hasta entonces.

```powershell
.\publicar.ps1                          # dist\GitUpdater.exe, GitUpdater-Light.exe y el instalador (con Inno Setup 6)
dotnet run --project GitUpdater.Tests   # pruebas con repositorios git reales en una carpeta temporal
```

Si `GitUpdater` está abierto desde `dist`, ciérralo antes de publicar (Windows no deja sobrescribir un exe en marcha).

- `GitUpdater.Core`: búsqueda, actualización, comprobación y push de repositorios, cuenta de git, instaladores, ajustes e historial (sin interfaz).
- `GitUpdater.App`: ventana, bandeja, inicio con Windows y programación.
- `GitUpdater.Launcher`: lanzador de la versión ligera (C# 5, se compila con el `csc.exe` que trae Windows, desde `publicar.ps1`).
  Pruebas sin descargar nada: `GitUpdater-Light.exe --status` y `GitUpdater-Light.exe --verify <archivo>`.
- `GitUpdater.Tests`: pruebas de extremo a extremo y capturas de las ventanas (`... GitUpdater.Tests.dll ui <carpeta>`).

## Publicar una versión

El actualizador interno mira las Releases de GitLab, así que el proyecto (con su registro de paquetes) tiene que ser público.

1. `.\publicar.ps1` y commit de la versión.
2. `git push`.
3. `.\subir-release.ps1` (pide un token de GitLab con permiso `api`; `-Simular` solo comprueba).
