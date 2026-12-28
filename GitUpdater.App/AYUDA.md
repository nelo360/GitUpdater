# Ayuda de GitUpdater

GitUpdater actualiza todos tus repositorios a la vez y te avisa de los que necesitan atención.

## Para empezar

1. En **Herramientas > Ajustes** elige las carpetas donde están tus repositorios.
2. Pulsa **Comprobar** para ver cómo están, sin cambiar nada, o **Actualizar ahora** para bajar los cambios.
3. Al cerrar la ventana, la aplicación sigue en la bandeja. Se cierra con **Salir** en el menú de su icono.

## Estados

- **Actualizado / Al día:** se han bajado commits nuevos, o no había nada nuevo. Solo habla del servidor: si hay archivos modificados sin commit se indica al lado («Al día · 6 sin guardar») y en el panel de abajo puedes pulsar **Ver los cambios sin guardar**.
- **Por bajar:** el servidor tiene commits que aún no tienes.
- **Divergente:** hay commits en tu equipo y en el servidor.
- **Conflicto:** al fusionar chocarían algunos archivos.
- **Error:** fallo de red, de credenciales o cambios sin guardar que se perderían.
- **Omitido:** sin remoto, sin rama remota o sin commits.

Las filas se colorean según el estado. Los colores se cambian o se quitan en **Herramientas > Ajustes > Colores**.

Allí se elige también el **tema**: Claro, Oscuro, Consola, Nord, Solarized claro, Medianoche o Automático (según Windows). Cada tema guarda sus propios colores de fila. Al cambiarlo, la aplicación se reinicia.

Al pulsar **Actualizar ahora**, si quedan commits sin subir se enseña la lista para subirlos; puedes cancelar.

## La lista

La columna **Repositorio** enseña el nombre de la carpeta; si dos se llaman igual, se añade la carpeta que los contiene. La ruta completa se quita o se pone en **Ver > Mostrar ruta**, y siempre está en el panel de abajo.

**Progreso de cada repositorio.** Mientras se trabaja con uno, su celda **Estado** hace de barra: dice qué está haciendo y, al bajar o subir, por qué porcentaje va (cuando no se sabe, la barra se mueve). En una ejecución, los que aún no han empezado salen **En espera**. La barra de arriba sigue siendo el total.

**Qué columnas se ven.** Con el botón derecho sobre la cabecera (o en **Ver > Columnas**) eliges cuáles salen, y se recuerdan. Además de las de siempre hay seis opcionales: **Servidor** (GitHub, GitLab…), **Sin guardar** (archivos con cambios sin commit), **Otras ramas** (commits por subir en ramas que no son la actual), **Carpeta** (la que contiene el repositorio), **Último commit** (fecha y asunto) y **Último tag**. «Restablecer las columnas visibles» vuelve a las de serie. Se pueden ordenar pulsando la cabecera y arrastrar para cambiarlas de sitio. Las nuevas se rellenan en la siguiente comprobación.

Al **dejar el ratón** sobre el nombre, la ruta o la rama sale el servidor, el proyecto, si es público o privado y si conecta por HTTPS o SSH, sin tener que seleccionar nada. El panel de abajo enseña lo mismo del repositorio seleccionado.

## Acciones sobre un repositorio

**Ayuda > Buscar actualizaciones de git y .NET** enseña las versiones instaladas y las últimas, y ofrece instalarlas. Además se mira una vez al día y avisa (se desactiva en **Ajustes > Cuándo ejecutar**).

**Ver > Registros** enseña lo que ha hecho GitUpdater, con filtro por tipo y búsqueda, y permite copiarlo, exportarlo a .zip o borrarlo. Cuántos días se guardan y cuánto ocupan se elige en **Ajustes > Avanzado**.

Al terminar una tarea avisa con una **notificación de Windows** o una **mini barra** junto al reloj, con botones para ver los detalles, subir lo pendiente, reintentar o posponer. Se configura en **Ajustes > Notificaciones**. La versión **Light** solo muestra el aviso sencillo de la bandeja.

En **Ajustes > Cuenta de git > Claves SSH** hay un asistente (versión completa) para crear una clave, copiar la pública, pegarla en GitHub, GitLab o Bitbucket y probar el acceso. No sobrescribe claves ni cambia archivos sin preguntar. Con frase de paso hace falta el agente SSH de Windows, que el mismo asistente activa.

La versión completa puede **actualizarse sola**: avisa cuando hay una versión nueva (o mírala en **Ayuda > Buscar actualizaciones de GitUpdater**), enseña las novedades y solo instala si pulsas **Actualizar ahora**.

El **doble clic** sobre una fila abre su carpeta; en **Herramientas > Ajustes > Avanzado** puedes elegir otra acción.

Haz clic con el **botón derecho** sobre la fila. La acción del doble clic sale en negrita.

- **Comprobar** y **Actualizar (pull):** sirven también para varias filas seleccionadas.
- **Subir (push)** y **Resolver:** solo aparecen cuando hay algo pendiente o bloqueado.
- **Hacer commit:** eligiendo archivos; también permite ver y descartar cambios.
- **Historial y README**, **Ramas y tags** (crear, clonar, borrar, fusionar, comparar y limpiar) y **Stash** (guardar cambios a medias y recuperarlos).
- **Abrir** y **Copiar:** carpeta, terminal, VS Code, web, ruta y comando sugerido.
- **Más:** deshacer el último commit (solo si aún no lo has subido), cambiar el remoto, iniciar sesión y excluir.

## Varios remotos

Un repositorio puede tener más de un remoto (por ejemplo, GitLab y GitHub). La lista lo indica junto a la rama y el panel de abajo enseña cómo está cada uno.

- **Bajar** se baja solo del remoto que sigue la rama.
- **Subir pendientes** muestra una casilla por remoto y recuerda lo que marques. Un remoto que aún no tiene la rama sale sin marcar.
- Si solo le falta a un remoto secundario, el estado dice «Por subir a github».
- **Más > Asignar / cambiar repositorio remoto** permite elegir cuál editar, añadir otro escribiendo un nombre nuevo, o quitarlo (no borra nada en el servidor).

## Comparar archivos y carpetas

Solo en la versión completa. **Herramientas > Comparar archivos o carpetas…** pone dos archivos lado a lado, o enseña en árbol qué cambia entre dos carpetas (doble clic en un archivo para compararlo). **F8** salta a la diferencia siguiente y **Mayús+F8** a la anterior; con clic (y Mayús+clic) se eligen líneas y **Ctrl+C** las copia.

**Pasar cambios de un lado a otro:** en la franja central, **▶** lleva el bloque de la izquierda a la derecha y **◀** al revés (también con los botones **Pasar**, el botón derecho o **Alt+→** y **Alt+←**). Nada se escribe en disco hasta **Guardar** (**Ctrl+S**), que respeta la codificación y los finales de línea; **Ctrl+Z** deshace. Los archivos binarios o muy grandes, y los que solo están en un lado, no se pueden modificar.

En las ventanas de commit, cambios sin guardar y stash, la casilla **Lado a lado** muestra el mismo diff en dos columnas.

## Explorador

Solo en la versión completa. Botón derecho sobre un repositorio > **Abrir en el explorador (editar y commit)**, o **Herramientas > Explorador de archivos…** (abre el seleccionado en la lista o, si no hay, pide la carpeta). Tiene el árbol de archivos a la izquierda (con **N** nuevo, **M** modificado, **D** borrado, **!** conflicto) y el editor a la derecha.

- **Ver:** un clic en un archivo (o en un cambio o un resultado de búsqueda) lo enseña a la derecha, en una pestaña que se reutiliza. Con **doble clic**, o al escribir en él, la pestaña se queda.
- **Editar:** **Ctrl+S** guarda respetando la codificación y los finales de línea del archivo. **Ctrl+F** busca y reemplaza, **Ctrl+W** cierra el archivo. Los binarios y los archivos de más de 10 MB no se pueden editar. Si otro programa cambia un archivo abierto, se recarga (preguntando si tenías cambios).
- **Comparar:** **Ctrl+D** pone el archivo junto a como estaba en el último commit (antes lo guarda); la flecha **▶** recupera un bloque del commit en tu archivo, que queda pendiente de guardar. **Comparar otros…** compara dos archivos o carpetas cualesquiera.
- **Archivos:** con el botón derecho en el árbol se crean, renombran o mueven a la papelera.
- **Cambios:** marca lo que entra, escribe el mensaje y pulsa **Commit** o **Commit y subir**. Doble clic en un cambio lo compara. **Bloques…** permite incluir solo una parte de un archivo. **Descartar…** quita los cambios y los deja guardados en el stash.
- **Buscar** (**Ctrl+Mayús+F**): busca un texto en todos los archivos del repositorio; doble clic abre la línea.

## Ver un commit

En «Subir», en el panel de detalle, en el historial, en novedades, al comparar y en ramas y tags, **doble clic** o **Enter** abre el commit: mensaje, autor, dónde está y los cambios archivo por archivo. En esa ventana, **▲ Más nuevo** y **▼ Más antiguo** (Alt + ↑ / ↓) o el desplegable pasan a otros commits de la misma lista; si se abre desde una rama, se recorre su historial.

**Revertir.** En «Ver historial y README», selecciona uno o varios commits (Ctrl o Mayúsculas) y pulsa **Revertir…**, o usa el botón derecho. Se crean commits nuevos que anulan esos cambios, uno por cada uno o uno solo con todo; no se borra historial ni se sube nada, así que sirve también con commits ya subidos. Los commits deben estar en tu rama actual y no puede haber cambios sin commit. Si alguno choca con cambios posteriores, no se revierte ninguno. Las fusiones no se pueden revertir desde aquí.

Si **dejas el ratón encima** de la fila, se ve un resumen que desaparece al salir de ella. También sale manteniendo pulsado el botón o la **barra espaciadora**, y se cierra al soltar.

**Ramas.** En «Ramas y tags» cada rama sale una sola vez: **Dónde** dice si está en tu PC, en el servidor o en ambos, y **Estado** cuántos commits van por subir (↑) o por bajar (↓), según la última consulta al servidor. El panel de abajo enseña los dos lados y esos commits. **Cambiar a esta rama** también trae las que solo están en el servidor. **Fusionar** y **Comparar** usan la de tu PC, salvo que la del servidor vaya por delante. Al **Borrar** una rama que está en los dos sitios se elige dónde; por defecto, solo en tu PC.

**Información del repositorio.** Arriba de esa ventana se ve el servidor, el proyecto, si es público o privado y el protocolo, con botones para abrirlo en la web y copiar la dirección. La pestaña **Información** reúne los remotos, commits, autores, tamaño del historial, LFS, submódulos y con qué nombre firmas. Para saber si es público, la aplicación pregunta al servidor **sin tus credenciales** (la respuesta se guarda una semana; **Consultar el servidor** vuelve a preguntar).

**Botón derecho.** Las listas tienen un menú con lo que se puede hacer sobre lo señalado. En cualquier lista de commits: abrirlo, copiar el hash o el mensaje, verlo en la web y crear una rama o un tag desde él. En las listas de archivos: mostrarlo en la carpeta y copiar la ruta.

En **Ramas y tags**, abrir un tag enseña su mensaje, si está subido y los commits desde el tag anterior. En la ventana de un commit, los nombres de sus tags también se pueden pulsar.

## Botones y menús

- **Subir pendientes:** enseña qué se va a subir antes de hacerlo.
- **Repositorio > Nuevo:** crea o inicializa uno.
- **Repositorio > Clonar:** pega la dirección (HTTPS o SSH) y elige la carpeta.
- **Repositorio > Explorar remoto:** mira un repositorio por su dirección y clónalo si te interesa.
- **Ver > Novedades:** lo que ha llegado a todos tus repositorios.
- **Ver > Consola:** cada comando de git y su resultado.

Los bordes de la consola y del panel de detalle se arrastran para cambiar su alto.

## Cuentas, HTTPS y SSH

Cada servidor (GitHub, GitLab…) guarda sus propias credenciales, así que puedes usar cuentas distintas en cada uno. Para dos cuentas en el mismo servidor por HTTPS, pon el usuario en la dirección: `https://usuario@gitlab.com/grupo/repo.git`. Con SSH se hace con alias en el archivo `~/.ssh/config`.

En **Ajustes > Cuenta de git** puedes preferir HTTPS o SSH y cambiar los remotos. Cada dirección nueva se prueba antes; si falla, no se toca. Para SSH necesitas tu clave dada de alta en el servidor.

## Ramas nuevas

Cuando aparece una rama en el servidor, **Actualizar ahora** la crea en tu equipo sin cambiarte de rama, la avisa durante 7 días y la mantiene al día si no hay nada que mezclar. Si la borras, no vuelve a crearla. **Comprobar** solo avisa. Se desactiva en **Ajustes > Cuándo ejecutar**.

## Al apagar el PC

Si GitUpdater está en la bandeja y quedan commits sin subir, detiene el apagado y enseña cuáles. En la pantalla de Windows puedes apagar de todos modos o cancelar. No sube nada por su cuenta. Se configura en **Ajustes > Cuándo ejecutar**.

Solo revisa los repositorios de la lista, sin consultar los servidores. No actúa al suspender ni en un apagado forzado.

## Atajos

- `F1`: esta ayuda.
- `Ctrl+F`: buscar en la lista.
- `Ctrl+Ñ`: mostrar u ocultar la consola.

## Qué no hace nunca

No hace push forzado ni rebase, y en las actualizaciones automáticas solo avanza la rama si no hay nada que mezclar.
