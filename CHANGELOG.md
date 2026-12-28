# Cambios

## 0.2.5

- Al actualizar, las ramas nuevas del servidor se crean también en tu equipo, sin cambiar de rama, y se avisa. Se puede desactivar en Ajustes.

## 0.2.4

- Cada repositorio enseña su avance en la celda Estado (con porcentaje al bajar y subir), y la lista ya no se vacía al actualizar.
- Las columnas de la lista se pueden dejar del ancho que se quiera, también Estado, Ruta, Detalle y Avisos.

## 0.2.3

- Columnas opcionales en la lista (clic derecho en la cabecera o Ver > Columnas): servidor, archivos sin guardar, commits por subir en otras ramas, carpeta, último commit y último tag.
- La barra de progreso usa los colores del tema, y se ve bien también en los temas oscuros.
- En la lista, al dejar el ratón sobre un repositorio, y en el panel de abajo se ve el servidor, el proyecto, si es público o privado y si conecta por HTTPS o SSH.

## 0.2.2

- En la ventana de un commit se puede pasar al anterior y al siguiente (Alt + ↑ / ↓) o elegir otro en un desplegable; desde una rama, por todo su historial.
- Menú con el botón derecho en las listas de toda la aplicación: ramas, tags, commits, archivos, stash, registros, ajustes y explorador.
- «Ramas y tags» muestra el servidor, el proyecto y si es público o privado, y tiene una pestaña «Información» con los datos del repositorio.

## 0.2.1

- En «Ramas y tags», cada rama sale una sola vez, con dónde está (en tu PC, en el servidor o en ambos), cuántos commits van por subir o bajar y el detalle de los dos lados.
- Se pueden revertir uno o varios commits desde «Ver historial y README»: se anulan con commits nuevos, sin borrar historial.
- El explorador de archivos se abre también desde el menú Herramientas.
- Los remotos indican en qué servidor están (GitHub, GitLab…), en la lista, el panel de abajo, al subir y al configurarlos.

## 0.2.0

- La ventana de subir y las demás listas y títulos muestran el nombre del repositorio en lugar de la ruta.
- En la comparación se pueden pasar bloques de un lado a otro y guardar el archivo modificado; en el explorador, recuperar bloques del último commit.
- Explorador de cada repositorio, con editor propio, comparación con el último commit, cambios, commit (también por bloques), subida y búsqueda. Solo en la versión completa.
- En el explorador, un clic en el panel izquierdo enseña el archivo a la derecha.
- Columna «Repositorio» con el nombre de cada uno. La ruta se puede ocultar en Ver > Mostrar ruta.

## 0.1.15

- Repositorios con varios remotos: se ven en la lista y en el panel de abajo, se pueden añadir y quitar, y «Subir» permite subir a todos a la vez.
- Al subir o enlazar un repositorio remoto se abre el inicio de sesión si faltan las credenciales (HTTPS), y «Iniciar sesión / probar acceso» comprueba también que puedas subir.
- Comparar archivos y carpetas (Herramientas) y vista «Lado a lado» en los diffs. Solo en la versión completa.
- El estado indica los cambios sin guardar («Al día · 6 sin guardar») y el panel de abajo tiene un enlace para verlos.
- Al actualizar git se avisa si hay programas usándolo y, si el instalador falla, queda un registro con el motivo.
- Menú del botón derecho reorganizado; comprobar y actualizar sirven para varios repositorios a la vez.
- La ventana ya no da un salto al subir u otras acciones, al aparecer la barra de progreso.

## 0.1.14

- Las notificaciones de Windows ya salen (antes se quedaban en la mini barra).

## 0.1.13

- Icono nuevo: una «G» que termina en flecha.
- Los repositorios con commits sin subir aparecen como «Por subir», no como «Al día».
- Actualizador interno (versión completa): avisa de versiones nuevas y, si aceptas, las descarga de GitLab, comprueba su huella e instala.
- En la ventana del commit, el mensaje se ajusta a su largo y su altura se puede arrastrar (se recuerda).
- La consola ya no da saltos al escribir y, si subes a leer, no te arrastra al final.
- Las carpetas excluidas se gestionan en una lista con botones, en Ajustes > Dónde buscar.
- Asistente de claves SSH (Ajustes > Cuenta de git), solo en la versión completa.
- Notificaciones al terminar, de Windows o en mini barra, con botones y configurables (Ajustes > Notificaciones). La versión Light no las incluye.
- Ventana de registros (Ver > Registros): filtrar, buscar, copiar, exportar y borrar. Límite de días y de tamaño configurable.
- Avisa si hay versiones nuevas de git o .NET y ofrece instalarlas (Ayuda > Buscar actualizaciones).
- La vista previa de commits y tags sale también al dejar el ratón encima.
- Se puede elegir qué hace el doble clic sobre un repositorio, en Ajustes > Avanzado.
- Temas: Claro (el de siempre), Oscuro, Consola, Nord, Solarized claro, Medianoche y Automático según Windows, en Ajustes > Colores.
- La lista enseña cualquier cambio sin guardar, aunque sea un solo archivo, y los commits sin subir de otras ramas.
- El aviso al apagar indica la rama y los archivos; con doble clic se ve el detalle.

## 0.1.12

- Doble clic o Enter en cualquier commit abre una ventana con sus cambios archivo por archivo.
- El panel de detalle enseña los últimos commits del repositorio elegido.
- Vista previa de un commit al mantener pulsado el ratón o la barra espaciadora sobre su fila.
- Ventana de tag: mensaje, si está en el servidor y los commits desde el tag anterior.
- El script de publicación pregunta la versión.

## 0.1.11

- «Actualizar ahora» enseña al terminar lo que queda por subir, y el botón «Subir pendientes» indica cuántos hay.
- Colores por estado configurables en Ajustes > Colores.

## 0.1.10

- Clonar desde una dirección HTTPS o SSH (Repositorio > Clonar…).
- Barra de menús; quedan como botones Actualizar, Comprobar, Subir pendientes y Cancelar.
- El panel de detalle se puede redimensionar, y se recuerda su alto y el de la consola.
- El botón «Copiar» de la consola queda alineado con los demás.

## 0.1.9

- Corregido: al apagar salía un error de git.exe y no se avisaba. Ahora lo pendiente se calcula de antemano.

## 0.1.8

- Menos fallos de «faltan las credenciales»: primero se consulta un repositorio de cada servidor.
- Al iniciar sesión se vuelven a comprobar los demás que fallaban por el acceso.
- En Ajustes se puede preferir HTTPS o SSH, y cambiar los remotos existentes.

## 0.1.7

- El instalador actualiza una instalación existente sin volver a preguntar, y cierra el programa si está abierto.

## 0.1.6

- Al apagar o cerrar sesión, aviso si quedan commits sin subir (y opcionalmente cambios sin commit).

## 0.1.5

Primera versión numerada.

- Ventana de ayuda e información (`F1`).
- Historial y README de cualquier remoto, con los cambios de cada commit.
- Ramas y tags: crear, clonar, borrar, fusionar, comparar y limpiar las ya fusionadas.
- Commit eligiendo archivos, descartar cambios, stash y deshacer el último commit.
- Novedades de todos los repositorios.
- Buscador, columna «Último push», columnas reordenables y tamaño de ventana recordado.
- Más opciones en el menú del icono de la bandeja.
- Instalador para Windows.
