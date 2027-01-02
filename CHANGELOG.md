# Historial de versiones de XoPy

Las novedades de cada versión, trasladadas desde el README.

## Novedades de la versión 3.2.5

Correcciones sobre 3.2.4, a partir de la prueba en Windows. Lo que no se puede ejecutar en CI sigue como prueba manual en Windows.

**Errores corregidos en esta versión**

- **Instalador con el botón «Configurar (elegir carpeta)» (`installer/XoPy.iss`):** sobraba. Ahora la carpeta se elige solo con los tres puntos «…» junto a la ruta.
- **Cuadro de otro color alrededor del logo (`herramientas/generar-imagenes-instalador.py`, `installer/logo-instalador.bmp`):** el logo se pintaba sobre #262626 y el formulario es #1E1E1E. Ahora el fondo es el mismo (#1E1E1E) y el control de imagen también lo usa.
- **Instalación anterior no reconocida (`installer/XoPy.iss`):** el instalador no tenía `AppId`, así que no detectaba versiones anteriores. Ahora tiene un identificador fijo, instala sobre la carpeta, el grupo y las tareas de la versión instalada, y la pantalla dice «Actualiza la versión X instalada». Las versiones anteriores a 3.2.5 (sin `AppId`) se reconocen por la carpeta por defecto.
- **La ventana grande parpadeaba al copiar o mover (`MainForm.Queue.cs`):** la reducción a tamaño compacto se hacía después de arrancar el motor y de refrescar la interfaz, con la ventana todavía maximizada. Ahora se hace antes de tocar la interfaz.
- **Cola cargada sin «Reanudar» (`MainForm.Queue.cs`, `ParadaDeCola.cs`):** al cargar una lista con archivos ya copiados y otros pendientes, no quedaba parada. Ahora queda parada y muestra «Reanudar». Si no había lista activa, al cargar se crea una.
- **Lista que no arrancaba sin aviso (`MainForm.Queue.cs`):** en el arranque automático de una lista en espera, si se cancelaba la confirmación de carpeta protegida o fallaba el arranque, la lista quedaba fuera de la cola y sin «Reanudar», y solo se escribía en el registro. Ahora queda parada, reanudable, y la barra de estado dice por qué.
- **Hueco en la lista al fijar el nombre y todas las demás columnas (`ReparteColumnas.cs`):** si todas las columnas de la derecha estaban fijadas, el sobrante no lo absorbía nadie. Ahora lo absorbe siempre la columna de nombre, así que cada cambio de tamaño reajusta la lista.
- **Cierre de motores huérfanos (`MainForm.Queue.cs`):** un motor que terminaba sin lista asociada contaba elementos de la lista activa. Ahora se omite ese recuento y se arranca la siguiente lista en espera.
- **Máximo de copias activas no se aplicaba (`MainForm.Queue.cs`, `LimiteDeCopias.cs`):** solo lo miraba el arranque automático de la cola. «Copiar», «Copiar a la vez» y «Reanudar» arrancaban todas las listas que quisieras. Ahora todas pasan por la misma puerta: si ya copian el máximo de Preferencias, la lista espera turno y arranca sola al terminar una.
- **Una lista en pausa ocupaba plaza (`CopiasQueOcupanPlaza`):** las pausadas no cuentan para el máximo, así una pausa olvidada no bloquea las que esperan.
- **Enlaces de descarga fijados a la versión:** el README apunta a `v3.2.5` (antes a `latest`).

**Revisión de Antigravity (3.2.5, reemplazada en la misma versión)**

- **Copia nativa más rápida (`CopyEngine.cs`):** COPY_FILE_NO_BUFFERING en todas las copias nativas; si el sistema lo rechaza (ERROR_INVALID_PARAMETER), se reintenta sin el flag. La lectura de la ruta administrada ya no guarda un búfer propio de 4–8 MB por archivo. **Sin medir en Windows todavía.**
- **Saltar archivo sin carrera (`CopyEngine.SkipCurrent`):** la lista activa se lee bajo el mismo bloqueo que la modifica.
- **Comparación de contenido sin reservas nuevas (`CopyEngine.SameContent`):** búferes del pool.
- **Rutas «Z:archivo» (`RutasDeRed.ParaElevado`):** ya no se convierten en `\\servidor\recursoarchivo`.
- **Icono de la barra de tareas (`Taskbar.cs`):** el icono se libera con Dispose (antes doble destrucción) y no se recrea si no cambia.
- **Proceso de bloqueo (`LockFinder.cs`) e icono temporal (`Theme.cs`):** se liberan.
- **Una sola ToolTip (`Ui.SharedTips`):** antes una por botón.
- **Gancho de Ctrl+V (`ShellPasteHook.cs`):** con AltGr (Ctrl+Alt) no se intercepta.
- **Carpeta del Explorador (`ShellPasteHook.ExplorerDestinationCore`):** se liberan todos los objetos COM del recorrido, no solo el shell.
- **Extensión del Explorador (`ShellExtension/XoPyShell.cpp`):** búfer del tamaño exacto de cada ruta (antes 64 KB por archivo); bitmap del menú inicializado una vez y liberado al descargar; la lista temporal se borra si XoPy no arranca.
- **Instalador:** movimientos de `unins000.exe` y de la DLL con MOVEFILE_COPY_ALLOWED (funcionan entre discos); máscaras de ACL con GENERIC_WRITE; la comprobación de la carpeta no entra en uniones ni enlaces.
- **Ventana:** pegar desde el Explorador reduce antes de cualquier aviso; una copia que llega con la ventana oculta se reduce aunque el modo sea vista completa; con una copia en marcha la ventana no se maximiza; el repintado de la vista compacta se hace al final.

**Revisión de Antigravity: pendiente (no hecho en esta versión)**

- **Ventana oculta en la bandeja (`VentanaNativa.PasarANormalEn`):** no se ha cambiado. Las dos opciones propuestas no sirven a la vez (ver decisión pendiente); la comprobación de ventana visible se mantiene.
- **Claves de integración en HKLM:** pendiente de decisión. La propia aplicación (`ShellIntegration.cs`) escribe esas claves sin privilegios: pasarlas a HKLM obliga a elevar o a quitar el interruptor de la aplicación.
- **Contabilidad de bytes con varios destinos (`CopyEngine.DiscardRemaining`):** el cálculo puede descontar de más cuando un destino falla tras completar otro. Requiere un cambio de contabilidad y prueba propia; no se ha tocado.
- **Fuentes de la interfaz:** las que se crean por control no se liberan al cerrar (la mayoría se crean una vez al arrancar). Pendiente.
- **Antigravity, falsos positivos revisados:** los glifos del rayo ya se guardan en caché (`Icons.Glyph`), no crean un bitmap cada 300 ms; `Ipc` ya drena la tubería de forma asíncrona con tiempo límite; `SinParpadeo` ya no toca la opacidad ni repinta con la ventana oculta; `ParkWindowAfterCopy` lo llama `OnEngineFinished`, no `ArchiveFinishedList`.
- **`SetLength` previo en el destino:** no se aplica (decisión tomada: la reanudación exacta depende del tamaño del trozo parcial).
- **Versión:** 3.2.5 en csproj, AssemblyVersion, FileVersion, instalador, README y SECURITY.

**Bug «tras detener tres listas»: causa raíz NO confirmada**

- Se revisó el flujo de arranque y parada (`StartNextQueuedList`, `StartTransferAsync`, `StopTransfer`, `ArchiveFinishedList`, `OnEngineFinished`). Se corrigieron las salidas silenciosas que dejaban una lista sin copiar y sin «Reanudar». No se ha reproducido el fallo en Windows, así que no se puede afirmar que sea la causa.
- Un motor en pausa cuenta como «en marcha» para `MaxActiveJobs`, así que una lista pausada ocupa plaza. Es el siguiente punto a comprobar si el fallo vuelve a aparecer.

**Limitaciones y pendiente**

- Ningún cambio de esta versión se ha compilado ni ejecutado en Windows. La compilación y las pruebas automatizadas se comprueban en CI.
- La prueba automatizada de la cola cargada (`RondaRevision325Fallos.cs`) cubre la decisión, no el flujo completo de la interfaz.
- La ventana: si el inicio de la copia no tiene nada que copiar, la ventana se reduce igualmente.
- **Ventana grande → pequeña al enviar una copia tras detener otra: NO verificado.** Se revisó el código (detener no reduce la ventana; el envío reduce antes de mostrarla), pero el salto visible solo se puede comprobar en Windows. Queda abierto.
- **Reanudar en listas guardadas con el formato antiguo (sin estado por elemento):** no se sabe qué estaba copiado; se cargan como pendientes.
- Velocidad frente a SuperCopier: no hay medición nueva en esta versión.
- La barra de progreso de la pantalla «Instalando» sigue siendo la de Windows (no es la del tema oscuro).

## Novedades de la versión 3.2.4

Revisión sobre 3.2.3, a partir de la prueba en Windows. Lo que no se puede ejecutar en CI sigue como prueba manual en Windows.

**Errores corregidos en esta versión**

- **Instalador con varias pantallas y textos ilegibles (`installer/XoPy.iss`):** salía el selector de idioma (había dos idiomas), la bienvenida de Inno, la página de tareas de Inno con etiquetas grises sobre fondo oscuro, y la casilla «Iniciar XoPy al terminar» tapada. Ahora hay una sola pantalla propia: sin selector de idioma (solo español), sin bienvenida ni páginas de carpeta o tareas de Inno. Carpeta, tareas, «Iniciar XoPy al terminar» y el botón «Instalar ▾» (Instalar / Configurar carpeta) están en esa pantalla. Las casillas y botones los dibuja el instalador, porque las casillas nativas de Windows ignoran el color de la fuente. Barra de título oscura (atributo DWM, Windows 10 1809 o superior). Las comprobaciones de seguridad de la carpeta siguen igual y ahora se ejecutan al pulsar «Instalar» en esa pantalla.
- **Copia desde la vista maximizada salía maximizada y se quedaba así (`MainForm.Queue.cs`, `VentanaNativa.cs`):** en 3.2.3 la ventana se ocultaba mientras cambiaba a la banda. Al mostrarla de nuevo, Windows conservaba el estado maximizado. Ahora no se oculta: el cambio se hace con la ventana visible y sin pintar (`SinParpadeo`), en una sola llamada nativa. `PasarANormalEn` ya no exige que la ventana esté visible.
- **Hueco en blanco al maximizar tras fijar una columna (`MainForm.Panels.cs`, `ReparteColumnas.cs`):** al arrastrar el borde de una columna (captura 172, «Archivo y ruta») se dejaba de repartir el sobrante de toda la lista, y al maximizar quedaba un hueco a la derecha. Ahora la última columna que no has fijado absorbe el sobrante en cada cambio de tamaño. Las columnas fijadas se respetan. Pruebas: `RondaRevision324Columnas`.
- **Versión:** 3.2.4 en csproj, AssemblyVersion, FileVersion, instalador, README y SECURITY.

**Limitaciones y pendiente**

- La maquetación del instalador, la ventana al copiar y el reparto de columnas al maximizar no se han visto en Windows. Las comprobaciones de CI validan el instalador y las pruebas unitarias, no los píxeles.
- Velocidad frente a SuperCopier: no hay medición nueva en esta versión.
- La barra de progreso de la pantalla «Instalando» sigue siendo la de Windows (no es la del tema oscuro).

## Novedades de la versión 3.2.3

Correcciones sobre 3.2.2, a partir de la prueba en Windows. Lo que no se puede ejecutar en CI sigue como prueba manual en Windows.

**Errores corregidos en esta versión**

- **Instalador distinto de la referencia (`installer/XoPy.iss`):** el asistente tenía dos pasos y mostraba primero la ventana grande. Ahora es una sola ventana compacta (tamaño fijo desde el primer fotograma, unos 812×486 px de área de cliente): pantalla «¿Instalar XoPy?» con editor y versión, logo arriba a la derecha (`logo-instalador.bmp`), casilla «Iniciar XoPy al terminar» abajo a la izquierda y botón «Instalar ▾». «Instalar» salta carpeta y tareas y usa las mismas opciones por defecto; «Configurar» muestra la carpeta y las tareas adicionales con Atrás, Instalar y Cancelar. Las comprobaciones de carpeta (`DirEsSegura`, `CarpetaSegura`, `PrepareToInstall`) no cambian. El arranque al terminar lo decide la casilla (`CurStepChanged`, `ssDone`).
- **Copia con la ventana grande abierta (`MainForm.Queue.cs`, `ShrinkToCopyMinimum`):** el cambio a la banda se hacía con la ventana visible y el paso intermedio se podía ver. Ahora, si la ventana se ve, se oculta mientras cambia de tamaño y se muestra ya en la banda.
- **Volver a la vista completa sin ajustar (captura 167, `MainForm.cs`):** al volver desde la banda sin pulsar «Mostrar lista» (copias y bandeja) la ventana conservaba el tamaño de la banda con la lista ya desplegada. Además, el tamaño de la vista completa solo se guardaba si estaba vacío, así que podía volver uno antiguo. Ahora se guarda al salir de la vista completa y se restaura al volver; después se reparten las franjas y las columnas. La decisión de tamaño está en `GeometriaVentana.VistaCompletaAlVolver` y tiene pruebas (`RondaRevision323Ventana`).
- **«Enviar a» (`ShellIntegration.cs`, `MainForm.Queue.cs`):** el aviso de Preferencias decía que XoPy ya no añadía «Enviar a», pero el código sí lo crea. Se eligió mantener «Enviar a → XoPy» y el aviso ahora lo dice. El acceso se quita solo al desactivar la integración o al desinstalar.
- **Versión:** 3.2.3 en csproj, AssemblyVersion, FileVersion, instalador, README y SECURITY.

**Revisión de velocidad (sin cambios de velocidad: no se encontró limitador activo)**

- El freno de velocidad (`SpeedLimitBytesPerSecond`) se fuerza a 0 fuera de las autopruebas (`MainForm.Queue.cs`, `SettingsStore.cs`). No hay límite en el uso normal.
- El motor por defecto es el nativo (`CopyFileExW`), con búfer de 4 MiB, sin calcular hash ni verificar salvo que se pida. Lo que se ejecuta por archivo es abrir, copiar, renombrar y escribir el registro.
- El modo automático de hilos reduce a uno o dos archivos con discos mecánicos o USB. Es la decisión aprobada (multihilo automático) y evita el salto de cabezal; no se ha cambiado.
- Medidas del registro del usuario (`transfer.log`, 22 de noviembre): 416 archivos por minuto al empezar y 234 en el minuto siguiente; un archivo de 1,47 GB en 33,6 s (≈44 MB/s); indicador «Máx. 110,4 MB/s» durante una copia de 5,8 GB pausada al 5,7 % (captura 169).
- La velocidad de 1,1 MB/s de la captura 156 no aparece en el registro del usuario ni se reproduce con la configuración de producción. Queda pendiente medirla con `herramientas/benchmark-copia.ps1` frente a SuperCopier en Windows. No declarar «pulida al máximo» hasta tener esa medida.

**Revisión de errores del código**

- Comprobaciones estáticas: `herramientas/check-cs.py`, `check-ambitos.py` y `comprobar-instalador.py` sin errores.
- Sin bloques `catch` vacíos; ninguna espera bloqueante en rutas de producción (las esperas de `MainForm.Ajustes.cs` son de la captura de pantallas del bot).
- Movimientos entre discos en el registro del usuario (14:02–14:03): «Terapia» de D: a C: y de C: a D:, con XoPy; el registro no tiene ningún movimiento dentro del mismo volumen.

**Pendiente (no completado en 3.2.3)**

- **Instalador:** la maquetación exacta (márgenes, tamaño de los botones, logo) está basada en la referencia, pero no se ha visto en Windows.
- **Ventana:** los cambios de copia y de reajuste no se han visto en Windows. Hay pruebas de la decisión de tamaño, no de los fotogramas.
- **Mover entre discos:** el diálogo «Otro programa pide MOVER…» se mantiene para movimientos entre volúmenes; en el mismo volumen lo hace Windows desde 3.2.2.
- **Velocidad frente a SuperCopier:** pendiente de medir en Windows (ver arriba).
- **Preferencias:** el recorte de «Mostrar la ruta completa…» sigue pendiente de medir.

## Novedades de la versión 3.2.2

Correcciones sobre 3.2.1, a partir de la prueba en Windows.

**Errores corregidos en esta versión**

- **Cortar y pegar dentro del mismo volumen usaba XoPy (`ShellPasteHook.cs`):** Ctrl+X y Ctrl+V entre carpetas del mismo disco salían con el aviso «Otro programa pide MOVER…» y XoPy movía. Ahora Windows hace ese movimiento (la tecla vuelve al Explorador). Copiar y cortar entre discos siguen por XoPy.
- **Arrastrar dentro del mismo volumen usaba XoPy (`XoPyShell.cpp`):** «Mover aquí con XoPy» quedaba como opción predeterminada al soltar en el mismo disco. Ahora, si origen y destino están en el mismo volumen, no se ofrecen opciones de XoPy y lo hace Windows.
- **«Opciones avanzadas» sin forma de volver (`Dialogs.cs`):** el botón «← Volver» vivía dentro de la pantalla principal y se ocultaba con ella. Ahora va en la fila de Guardar/Cancelar y se crea una sola vez. Los cambios de pantalla se hacen con el diseño suspendido para evitar parpadeos.
- **Instalador, cuadro blanco junto al icono (`generar-imagenes-instalador.py`):** la imagen pequeña del asistente tenía fondo blanco. Ahora usa el fondo oscuro de la cabecera.
- **Versión:** 3.2.2 en csproj, instalador, README y SECURITY.

**Pendiente (no completado en 3.2.2)**

- **Copiar y pegar entre discos sin XoPy (reportado, no reproducido en CI):** el gancho de Ctrl+V solo actúa si Windows lo tiene activo. El interruptor de seguridad (`gancho.marca`) lo desactiva si el arranque anterior no terminó bien. Hace falta el registro `transfer.log` (en `%LOCALAPPDATA%\XoPy`) de la prueba para confirmar la causa.
- **«Enviar a» hacia XoPy:** hay un acceso «Enviar a → XoPy» que se crea al arrancar, pero el aviso de Preferencias dice que XoPy ya no añade accesos «Enviar a». Hace falta decidir cuál es el comportamiento deseado antes de tocarlo.
- **Instalador con estilo TeraCopy (una sola pantalla oscura):** pendiente de rediseño; hoy sigue siendo de dos pasos.
- **Preferencias, texto recortado en la columna derecha:** pendiente de medir en Windows.
- **Velocidad de copia (XoPy ~1,1 MB/s frente a SuperCopier ~23 MB/s, captura 156):** no reproducida en CI (78–112 MB/s en el runner).
- **Bandeja, rayo, historial, contadores, saltar:** no re-auditados en esta versión.

## Novedades de la versión 3.2.1

Correcciones sobre 3.2.0. Lo que no se puede ejecutar en CI sigue como prueba manual en Windows.

**Errores corregidos en esta versión**

- **Saltar en pausa, carrera (`CopyEngine.cs`, `MainForm.Autopruebas.cs`):** el freno de velocidad se aplicaba DESPUÉS de escribir cada trozo. Un archivo que estaba en el freno ya estaba escrito y acababa copiado aunque se hubiera pedido saltarlo, y la prueba de salto en pausa fallaba a veces («el archivo no se saltó al reanudar»). Ahora el freno va antes de escribir y se vuelve a mirar la pausa y la marca de salto justo antes de escribir. La prueba sigue siendo intermitente en teoría: un archivo que ya ha empezado a escribir no se puede saltar; queda como limitación.
- **Preferencias, pestañas:** más bajas (24 px) y con menos margen. La ventana no cambia de tamaño.
- **Mover en el mismo volumen (`MoverConWindows.cs`, `MainForm.Queue.cs`):** lo que Windows no movió ya no sale de la lista: vuelve como pendiente («en espera») con su motivo, y la barra indica cuántos quedan en espera. Antes pasaba a «Sin copiar» en rojo.
- **Ventana al reducir a la vista de copia (`MainForm.cs`, `MainForm.Queue.cs`):** el cambio de tamaño se hace con la ventana transparente y se restaura después, para que no se vea el tamaño anterior.
- **Instalador (`installer/XoPy.iss`):** el fondo oscuro se aplica también a las páginas del asistente. No verificado visualmente.
- **Versión:** 3.2.1 en csproj (`Version`, `AssemblyVersion`, `FileVersion`), instalador (`AppVersion`, `AppVerName`, `UninstallDisplayName`, `VersionInfo*`), README y SECURITY.

**Pendiente (no completado en 3.2.1)**

- **Instalador con estilo TeraCopy:** referencia oscura, compacta y de una sola pantalla. El asistente actual sigue siendo de dos pasos; no se ha visto renderizado en Windows.
- **Preferencias, texto recortado:** la columna derecha puede seguir con barra de desplazamiento; falta medir la altura real en Windows.
- **Velocidad de copia (XoPy ~1,1 MB/s frente a SuperCopier ~23 MB/s, captura 156):** no reproducida. El CI mide 78–112 MB/s con el motor en el runner de GitHub. Para diagnosticarla hace falta `herramientas/benchmark-copia.ps1` en el equipo del usuario.
- **Bandeja, rayo, historial, contadores, saltar:** no se han vuelto a auditar en esta versión.
- **Prueba intermitente:** «Arreglos 2.6.7 / el archivo no se saltó al reanudar» falló una vez en el CI y pasó al reejecutarlo.

## Novedades de la versión 3.2.0

Correcciones sobre 3.1.9. Lo que no se puede ejecutar en CI (ventana al arrancar, instalador en máquina limpia, movimiento nativo de carpetas, bandeja y rayo con el ratón) queda como prueba manual en Windows.

**Errores corregidos en esta versión**

- **Saltar y cabecera no coincidían (`MainForm.Queue.cs`, `MainForm.Panels.cs`, `CopyEngine.cs`):** la cabecera leía la lista en orden original y «Saltar» usaba la cola reordenada. Ahora ambas salen de `ViewEngine.NextPending()` (orden del motor). `ItemInProgress()` ignora un archivo marcado para saltar, así que la cabecera pasa al siguiente sin esperar al refresco.
- **Contadores tras saltar (`MainForm.Queue.cs`):** «En cola» y «Sin copiar» se recalculan al saltar y en cada cambio de estado (`UpdateFooter` llama a `UpdateQueueViewButtons`).
- **Rayo: modo manual marcado como automático (`CopyEngine.cs`):** `AutoOn` se fijaba a `true` también en manual. Ahora solo es `true` en automático. Prueba en `RondaRevision320Rayo.cs`.
- **Mover carpeta en el mismo volumen (`MoverConWindows.cs`, `MainForm.Queue.cs`):** la carpeta raíz de la selección (`ItemKind.Folder`) nunca llegaba al movimiento nativo: la selección la sustituía por sus hijos y quedaba en el motor de XoPy. Ahora la raíz es candidata, el volumen se mide en el ancestro que ya existe (el destino puede ser una ruta nueva) y las listas mixtas (copiar y mover a la vez) también usan el movimiento nativo. Pruebas en `RondaRevision320Mover.cs` (contenido y hash).
- **Orden de la cola (`OrdenCola.cs`, `MainForm.Queue.cs`):** el orden lo calcula una sola clase que usa también la interfaz. Antes el comparador vivía dentro de la ventana y no se podía probar. Pruebas por cada criterio en `RondaRevision320Orden.cs` (original, inverso, nombre, tamaño, fecha, tipo, origen, destino, estado, tamaño total, carpetas con sus hijos).
- **Rayo del multihilo (`MainForm.Queue.cs`):** el tooltip dice «N trabajadores como máximo · M activos» con el número exacto y «Automático · M activos» sin máximo.
- **Instalador (`installer/XoPy.iss`):** tema oscuro del asistente; botón «Instalar» con una flecha ▾ que abre «Instalar» o «Configurar ruta de instalación» (vuelve a la carpeta). Las comprobaciones de carpeta y de permisos no cambian. Sin verificar visualmente en Windows.
- **Medición de la copia nativa (`CopyEngine.cs`):** el log muestra en una línea el tiempo de copia (y MiB/s), de verificación y de mover, por archivo. Sirve para decidir la causa de la diferencia de velocidad con SuperCopier.
- **Versión:** 3.2.0 en csproj (`Version`, `AssemblyVersion`, `FileVersion`), instalador (`AppVersion`, `AppVerName`, `UninstallDisplayName`, `VersionInfo*`), README y SECURITY.

**Pendiente (no completado en 3.2.0; la versión no se publica hasta cerrarlo)**

- **Velocidad de copia (XoPy ~1,1 MB/s frente a SuperCopier ~23 MB/s en el mismo archivo de 4 GB, captura 156):** no hay causa confirmada en el código. Lo revisado: el callback de `CopyFileExW` (barato, sin límite por defecto), el búfer, la verificación (que va después de copiar, sin contar en el progreso) y el movimiento final. Origen y destino de la captura están en el mismo USB. Falta la línea «Medición nativa» del log en Windows para decidir.
- **Bandeja, detener → historial → «Tal como quedó» → reanudar, guardar/cargar listas completas, instalador estilo compacto con desplegable Instalar/Configurar, ventana compacta desde el primer frame en Windows:** revisados en versiones anteriores; no se han vuelto a auditar en esta versión.
- **Límite de velocidad de las autopruebas (Parada en UI preview):** sin resultado verificado en CI desde `4e9c204`.
- **Conservar `.xopy-new` al detener (decisión: no se hace):** el copiador nativo no garantiza que el parcial sea un prefijo del origen, así que no se puede reanudar con seguridad. Al detener se borra.
- **Contador de bytes al reanudar un archivo a medias:** el contador baja a cero un instante y vuelve a su valor real al seguir. El total final es correcto; el paso intermedio es visible.
- **Histéresis del multihilo automático:** no aplica. El automático decide una vez al empezar la copia y no se reajusta durante ella.

## Novedades de la versión 3.1.9

Correcciones sobre 3.1.8. Lo que no se puede comprobar en CI (ventana al arrancar, instalador en máquina limpia, movimiento nativo de carpetas en el mismo disco) queda como prueba manual en Windows.

- **Saltar (`CopyEngine.cs`, `MainForm.Queue.cs`):** `SkipCurrent` marca un único archivo, el que muestra la cabecera (`ArchivoEnCurso`), por su identificador. Antes marcaba todos los que estaban abiertos. La marca se consume al empezar el archivo y se limpia al terminar; no quedan marcas huérfanas. La cabecera se actualiza al momento.
- **Rayo del multihilo (`MainForm.Queue.cs`, `MainForm.Seguridad.cs`, `CopyEngine.cs`):** clic izquierdo: encendido o automático → apagado; apagado → encendido con el número exacto de Preferencias. Clic derecho: automático (por defecto al empezar). El automático muestra «A» en azul y, en superíndice, los archivos que se copian a la vez en ese momento. El automático lo decide el copiador según discos, tamaños y tipos de archivo, sin el tope de Preferencias; solo lo limita un límite de seguridad de 8 para el hardware. Antes el clic derecho abría un menú y el automático nunca pasaba del máximo. Pruebas en `RondaRevision319Rayo.cs`.
- **Ajustes (`Models.cs`, `SettingsStore.cs`, `Dialogs.cs`):** nuevo campo `MaxActiveJobs` («Trabajos activos como máximo»: listas que pueden correr a la vez). Antes compartía campo con «Archivos a la vez» (`Parallelism`), que siguen separados. Migración a la versión 13: `MaxActiveJobs` = 2; `Parallelism` no cambia.
- **Límite de velocidad (`CopyEngine.cs`):** el límite solo se usa en las autopruebas. Antes cada espera se recortaba a 200 ms, y con varios archivos a la vez el límite no frenaba nada. Ahora un bloque grande paga su tiempo entero y la espera se atiende en tramos de 100 ms (pausa y salto responden al momento). Tras una pausa no se cobra la espera pendiente. Pruebas en `RondaRevision319Limite.cs`.
- **Cola de listas (`MainForm.Queue.cs`):** una lista en espera solo arranca si hay menos copias en marcha que `MaxActiveJobs`.
- **Versión:** 3.1.9 en csproj, `AssemblyVersion`/`FileVersion`, manifiesto, instalador (`AppVersion`, `AppVerName`, `UninstallDisplayName`, `VersionInfo*`), README y SECURITY.

- **Historial «Tal como quedó» (`MainForm.Queue.cs`, `HistoryRestore.cs`):** si faltan todos los orígenes pero la entrada tiene su lista de elementos, la lista se restaura igual (lo ya copiado conserva su estado y sus bytes). Antes se bloqueaba con «nada que restaurar». Cada elemento se valida por sí mismo. Pruebas en `RondaRevision319Historial.cs`.
- **Reordenar en pausa (`CopyEngine.cs`):** los archivos que un hilo ya cogió y esperan a la pausa vuelven a la cola y se recolocan con el resto. Antes quedaban delante y la lista mostraba un orden que el motor no seguía. Su hilo los suelta sin abrirlos. Prueba de comportamiento en `RondaRevision319Reordenar.cs`.
- **Mover carpeta completa en el mismo volumen (`MoverConWindows.cs`):** una carpeta con contenido se mueve entera con el movimiento nativo de Windows (`SHFileOperationW`) cuando es seguro. No se mueve una carpeta dentro de sí misma, no se siguen enlaces y los hijos de una carpeta ya movida no se procesan dos veces. Si no es posible, pasa al flujo de XoPy. Pruebas en `RondaRevision319Mover.cs`.
- **Listas guardadas (`Models.cs`, `MainForm.Queue.cs`):** esquema versionado (`Esquema = 2`) con destinos, orden, progreso, estados, errores, verificación, política de conflictos y reanudación; escritura atómica. Las listas antiguas se leen con valores por defecto y las de un esquema posterior se rechazan. Pruebas en `RondaRevision319Listas.cs`.
- **Procesos (`ProcesoSeguro.cs`):** los procesos lanzados se cierran sin dejar el handle abierto.
- **Instalador (`installer/XoPy.iss`):** pasos compactos en español, sin página de bienvenida ni de final, con «Instalar» en el paso de tareas. Se conservan las comprobaciones de carpeta y de permisos.
- **Contadores (`ContadoresDeCola.cs`):** En cola, Sin copiar, Finalizados, En curso y En pausa se calculan con una sola función en cada cambio. Pruebas en `RondaRevision319Contadores.cs`.

**Ventana al arrancar (`MainForm.cs`, `MainForm.Arranque.cs`):** la ventana se crea invisible y se revela cuando la vista compacta o completa y su tamaño ya están aplicados. El primer fotograma ya es el definitivo. Falta comprobarlo en Windows.
**Bandeja:** cada copia activa tiene su propio indicador; la pausada se ve como tal; el indicador desaparece al terminar o al detenerla. Revisado en el código; falta comprobarlo en Windows.

**Pendiente (no completado en esta versión):**
- **Conservar `.xopy-new` al detener (decisión: no se hace):** el copiador nativo no garantiza que el parcial sea un prefijo del origen, así que no se puede reanudar con seguridad. Al detener se borra.
- **Contador de bytes al reanudar un archivo a medias:** el contador baja a cero un instante y vuelve a su valor real al seguir. El total final es correcto; el paso intermedio es visible.

- **Histéresis del multihilo automático:** no aplica por ahora. El automático decide una vez al empezar la copia y no se reajusta durante ella.
- **Pruebas de integración de la carga de listas con la interfaz:** solo se prueban el modelo y la escritura atómica.
- **Pruebas manuales en Windows:** instalador en máquina limpia, movimiento nativo de carpetas en el mismo disco, ventana al arrancar, bandeja y rayo con clic izquierdo y derecho.

**Decisión tomada (multihilo):** el automático no se limita al máximo de Preferencias, según indicó el usuario. Esto cambia lo acordado en 3.1.2; las pruebas antiguas se han actualizado. El límite de seguridad de 8 hilos lo fija XoPy, no el usuario; si se quiere otro, se cambia en `LimiteSeguroAutomatico`.

## Novedades de la versión 3.1.8

Correcciones sobre 3.1.7. Lo que CI no puede comprobar (ventana, saltar en pausa, desplegar en vista ordenada por tamaño) queda como prueba manual.

- **Listas duplicadas al devolver una lista del historial (`MainForm.Queue.cs`):** tras restaurar se retira la lista de relleno vacía, y el desplegable de listas oculta las de relleno vacías igual que el panel Trabajos.
- **Tubería (`Ipc.cs`):** las respuestas «otra copia» y «rechazo» ya no bloquean un hilo esperando al cliente (usan `DrenarAsync`, acotado a 5 s).
- **Registro de arranque (`Program.cs`):** escritura y rotación con cerrojo.
- **Reinicio del Explorador (`MainForm.Queue.cs`):** espera a que el proceso termine (antes, 900 ms fijos).
- **Solución (`XoPy.sln`):** incluye `XoPy.Tests`.
- **Símbolos:** el ejecutable se compila con símbolos `portable`. Los `.pdb` se apartan de la publicación y se suben como artefacto `XoPy-Simbolos-win-x64`. No van en el instalador ni en el portable.

- **Autopruebas fuera del ejecutable (`XoPy.csproj`, `build-windows-x64.yml`, `ui-preview.yml`):** las pruebas `--self-test-*` solo se compilan con `-p:XopyAutopruebas=true`. El portable y el instalador no las llevan; CI comprueba que el ejecutable entregable no contiene sus marcas.
- **Mover o copiar en la misma lista (`MainForm.Queue.cs`, `MainForm.cs`, `CopyEngine.cs`):** un elemento sin destino elegido que ya estaba en la lista queda **en espera** cuando la lista recibe destino con otra acción. No hereda ni la carpeta ni la acción de lo añadido después, y no se copia hasta que se le elija carpeta (Enviar a → Elegir destino).
- **Saltar en pausa (`CopyEngine.cs`):** con la copia en pausa, «Saltar» marca el archivo que se copiaría a continuación, incluido el que ya está cogido por un hilo y aún no se ha abierto.
- **Primera aparición (`MainForm.cs`):** la ventana no se muestra maximizada aunque el proceso lo traiga; la vista compacta se aplica con la ventana oculta.
- **Pegado con Ctrl+V (`ShellPasteHook.cs`):** la ventana del Explorador se guarda por pulsación. Antes, una segunda pulsación rápida podía cambiar la ventana de la primera antes de que el hilo STA la usara.
- **Hash CRC-32 (`Hashing.cs`):** cálculo «slicing-by-8» (8 bytes por paso), con prueba que lo compara con la versión byte a byte (`Crc32Rapido.cs`).
- **Producción sin ganchos de prueba (`MainForm.cs`, `MainForm.Queue.cs`):** los campos `*ForTest` (diálogos simulados) quedan dentro de `#if XOPY_AUTOPRUEBAS`.
- **Integración (CI):** la versión del `csproj` se lee aunque haya varios `PropertyGroup`; los `dotnet publish` limpian antes de compilar (sin `--no-incremental`, que no admiten `dotnet publish` ni `dotnet test`).

- **Errores ignorados (`Ignorados.cs`, todo `XoPy/*.cs`):** los `catch` que daban el fallo por bueno ya no se tragan en silencio. La primera vez que falla cada sitio se anota en el registro con archivo y línea; las siguientes solo se descartan. Quedan sin escritura en disco solo en el gancho de teclado.
- **Historial dañado (`SettingsStore.cs`):** si `history.json` no se puede leer, se conserva una copia (`history.json.roto-…`) antes de cualquier guardado, que antes lo sobrescribía, y la barra de estado lo avisa.
- **Verificación con hash (`Hashing.cs`, C-12):** si el archivo cambia mientras se calcula su resumen, la verificación falla. Un movimiento no borra el origen en ese caso.
- **Multihilo automático (`CopyEngine.cs`):** si la recomendación no se puede calcular, se respeta lo pedido en Preferencias (antes salía 2 sin mirarlo).
- **Ctrl+V (`ShellPasteHook.cs`, C-10):** con el foco en un sitio que no se puede identificar, el pegado nativo no se intercepta.
- **Primera aparición (`MainForm.cs`, `MainForm.Arranque.cs`):** la segunda pasada de la ventana (arrastre, columnas, pintado oscuro) se hace al final de `OnShown`. Antes dependía del evento `Shown`, que no se disparaba en la primera aparición.
- **Extensión de Explorador (`XoPyShell.cpp`):** la ruta de XoPy se lee con un búfer propio por consulta; una ruta larga ya no falla en silencio.
- **Código muerto:** se quita el último resultado de decisión externa, que ya no se reutilizaba, y un manejador de `Shown` que nunca se ejecutaba.
- **Ctrl+V que se perdía (`ShellPasteHook.cs`, C-10):** si el portapapeles no tiene archivos cuando XoPy toma el pegado, la tecla original se reenvía al Explorador (las pulsaciones reenviadas se marcan para que el propio gancho no las vuelva a interceptar). Antes la pulsación se cancelaba sin hacer nada.
- **Sondeo del portapapeles sin OLE (`ShellPasteHook.cs`):** el hilo del gancho consulta el formato de archivos con user32 (`IsClipboardFormatAvailable`) en vez de `Clipboard.ContainsFileDropList()`, que abría el portapapeles cada 200 ms y podía competir con el Explorador al copiar.
- **Fuga de imágenes (`Theme.cs`):** los iconos de los botones (parar, pausar, compacto, bordes de la lista) se guardan en caché. Antes se creaba un bitmap nuevo en cada actualización de la barra y el anterior nunca se liberaba.
- **Historial y preferencias con cerrojo (`SettingsStore.cs`):** dos listas que terminan a la vez ya no pueden perder una entrada del historial al escribirlo a la vez.
- **Orden por tamaño al desplegar (`MainForm.Queue.cs`, `MainForm.cs`):** si la lista está escondida (vista reducida) al restaurar la posición, la fila se guarda y se aplica al volver a mostrar la lista. Antes el desplazamiento se perdía y la vista volvía al inicio.

Revisado y ya corregido antes (verificado en el código): borrado seguro que falla cerrado (C-02); movimiento rápido que restaura atributos (C-11); volumen por GUID (C-14); CRC y pipe con respuesta honesta (C-08); escritura del registro COM con comprobación (C-09); ventana en el monitor guardado (C-16); permisos `InheritOnly` en `comprobar-carpeta.ps1` (C-17); columnas con el hueco de la ventana (C-05, decisión del usuario).

Pendiente, sin corregir en esta versión:
- **Copia por lotes con robocopy (C-13):** requiere medir en hardware real antes de cambiarla.
- **Historial anterior a la instantánea (C-06):** las entradas antiguas sin lista de elementos siguen reescaneando las carpetas.
- **Fuentes de los cuadros de diálogo (GDI+):** cada cuadro crea sus fuentes sin liberarlas al cerrarse; es poca memoria y queda pendiente.
- **Pruebas manuales:** ventana compacta desde el inicio, «Saltar» en pausa y desplegar una carpeta con orden por tamaño, en el equipo del usuario.

## Novedades de la versión 3.1.7

Correcciones de la ronda 3.1.7 sobre 3.1.6. Lo que CI no puede comprobar queda marcado como prueba manual pendiente.

- **Textos de la bandeja (`TextosBandeja.cs`, `MainForm.Queue.cs`):** tres generadores con formatos distintos pasan a una sola función. Formato: «XoPy — copia N: P %» y «XoPy — copia N: P % · en pausa». Pruebas: `RondaRevision317.cs`.
- **Ventana al pasar de maximizada a reducida (`VentanaNativa.cs`, `MainForm.cs`, `ApplyCompactView`):** el cambio de estado y de tamaño se hace con una sola llamada a `SetWindowPlacement`. Antes, `WindowState = Normal` mostraba el tamaño grande un instante y luego Bounds lo encogía.
- **Iniciar copia (`MainForm.Queue.cs`, `ShrinkToCopyMinimum`):** con la ventana maximizada, la banda final (ancho mínimo, centrada) se calcula antes y se coloca de una vez. Antes salía con el ancho de la pantalla y se estrechaba después. Prueba real de ventana: `VentanaMaximizadaPasaAEstadoNormalConLaBanda_Real`.
- **Detener (`ArchiveFinishedList`):** la ventana va a la bandeja junto al reloj, sin reducir antes su tamaño. Esto sustituye a la decisión de 3.1.6.
- **Detener vuelve a iniciar la copia (`MainForm.Queue.cs`, fin de copia):** el seguimiento («lo añadido durante la copia») solo se miraba si no había fallos ni cancelados. Una parada que no dejó ningún archivo cancelado arrancaba otra tanda sola. Ahora una parada del usuario nunca relanza la lista; lo pendiente se copia con «Reanudar».
- **Lista de copia (`MainForm.Queue.cs`):** desplegar o plegar (flecha, tecla, selección, «Expandir todo» y «Contraer todo») reconstruye la lista anclada a la fila visible. Antes, la reconstrucción completa usaba el número de fila y la vista podía saltar.

- **Mover o copiar con elementos sin carpeta (`MainForm.Queue.cs`, `MainForm.cs`, `FijarDestinoTrasAnadir`):** lo que ya estaba en la lista sin carpeta propia no hereda ni la carpeta ni la acción (cortar o copiar) de un elemento añadido después. Si la lista no tenía destino, lo nuevo lleva su carpeta y lo anterior la pedirá al copiar. La tanda arranca con la operación de la lista, no con la del último cortado. «Esta lista, otro destino» ya no cambia la carpeta de lo que ya estaba. Pruebas: `RondaRevision317Destino.cs`.

## Novedades de la versión 3.1.6

Correcciones de la ronda 3.1.6 sobre 3.1.5. Lo que CI no puede comprobar queda marcado como prueba manual pendiente.

- **Portable (`build-windows-x64.yml`):** la release publica solo `XoPy.exe` (archivo único, como antes). El zip en carpeta sale de la release y de `SHA256.txt`; queda como artefacto de CI.
- **Detener (`MainForm.Queue.cs`, `StopTransfer`, `ArchiveFinishedList`):** ya no se llama a `ShrinkToCopyMinimum`, y la parada del usuario no aparca la ventana en la bandeja (`ParkWindowAfterCopy` solo tras una copia que termina sola). Antes la ventana se encogía al detener. Prueba: manual pendiente (requiere ver la ventana).
- **Mover en el mismo disco (`MoverConWindows.cs`):**
  - Los nombres que ya existen en el destino también los decide Windows (cuadro de reemplazo; sin confirmación no se sobrescribe). Antes se quedaban en XoPy.
  - Las carpetas vacías las mueve Windows (`DirectoryEntry`). Antes pasaban al motor.
  - Se quedan en XoPy: otro volumen, destino que es una carpeta existente (fusión), enlaces o uniones, rutas de más de 240 caracteres, y los movimientos con destinos adicionales (varias copias).
  - Pruebas: `RondaRevision315Mover.cs`. Las pruebas con conflicto solo clasifican (no llaman al shell, para que CI no espere un cuadro).

## Novedades de la versión 3.1.5

Correcciones de la ronda 3.1.5 sobre 3.1.4. Lo que CI no puede comprobar queda marcado como prueba manual pendiente.

- **Arrastre desde el Explorador (`ArrastreClasico.cs`, `MainForm.cs`, `MainForm.Queue.cs`, `Program.cs`):** canal clásico WM_DROPFILES. `ChangeWindowMessageFilter` para WM_DROPFILES, WM_COPYDATA y WM_COPYGLOBALDATA al arrancar, con el resultado de cada uno en el registro. `DragAcceptFiles` en la ventana y en todos sus controles, al crear cada handle. Lectura de rutas con búfer de 32768 y `DragFinish` siempre. Ningún control tiene `AllowDrop`; la lista lo activa solo durante su arrastre interno. Pruebas: `RondaRevision315Arrastre.cs` (ventanas reales, hilo STA). Prueba manual pendiente: 1 archivo, 1 carpeta con subcarpetas y selección mixta, sobre la cabecera, la lista y la vista compacta.
- **Mover dentro del mismo disco (`MoverConWindows.cs`):** los archivos del mismo volumen se entregan a `SHFileOperationW` con `FO_MOVE`. XoPy no los mueve ni los cuenta en la cola. Los nombres ya ocupados se quedan en el flujo de XoPy, que aplica su política de conflictos. Pruebas funcionales: `RondaRevision315Mover.cs`.
- **Reanudar desde el historial (`CopyEngine.cs`, `HistoryRestore.cs`, `Models.cs`):** el progreso inicial (`CalcularProgresoInicial`) cuenta toda la lista, también lo ya copiado en Finalizados (`EngineOptions.ContextoDelProgreso`). `HistoryItem.TransferredBytes` guarda los bytes de un archivo a medias. Pruebas: `RondaRevision315Progreso.cs`.
- **Orden:** la cabecera pasa a tres estados (ascendente, descendente, orden inicial por `Llegada`). Desempate final por `Id`. El menú dice «Orden inicial».
- **Cerrar con Mayús / Supr:** botón, tecla y menú usan `CloseMarkedJobLists`; con varias listas marcadas, cierran todas.
- **Lista en pausa:** el archivo que se salta se muestra con «Saltando…» (`TransferItem.SaltoPedido`, no se guarda). Pruebas: `RondaRevision315.cs`.

## Novedades de la versión 3.1.4

Correcciones de la ronda 3.1.4 sobre 3.1.3. Lo que CI no puede comprobar queda marcado como prueba manual pendiente.

- **Lista en pausa:** al saltar un elemento, el archivo en curso sigue visible (`MainForm.Queue.cs`, `PrimeraFilaAVer`). Pruebas: `RondaRevision314Lista.cs`.
- **Orden inicial:** volver al orden original tras ordenar por destino u origen (`SortQueue`, desempate por `Llegada`). Las listas guardadas y el historial conservan ese orden (`HistoryItem.Llegada`, `HistoryRestore`). Pruebas: `RondaRevision314Lista.cs`.
- **Ventana:** `RestoreWindow` ya no vuelve a la vista completa salvo desde la bandeja («Abrir XoPy», icono de un trabajo). Antes, `StartTransfer` reducía la ventana y luego se expandía. Pruebas: `RondaRevision314Ventana.cs`. Prueba manual: abrir y copiar con la ventana en tamaño pequeño.
- **Arrastre desde el Explorador hacia XoPy elevado:** los filtros UIPI se aplican en `OnHandleCreated` (antes en `HandleCreated` dentro de `BuildUi`, que no llegaba a dispararse para el formulario). Diagnóstico con volcado inmediato (`FileLog.Ahora`). Pruebas: `RondaRevision314Uipi.cs`. **Prueba manual obligatoria en Windows:** no está demostrado que este sea el único bloqueo.
- **Tubería:** el mutex de instancia única se suelta antes de esperar a la instancia elevada (`Program.cs`), y el servidor registra por qué no atiende (`Ipc.cs`). Pruebas: `RondaRevision314Tuberia.cs`.
- **Tubería, permisos del cliente (3.1.3 P1):** una petición no se ejecuta si el cliente no puede leer el origen o escribir un destino no protegido (o la carpeta del origen al mover). Comprobación real con `RunAsClient`; ante fallo, se deniega. Las rutas protegidas siguen con su confirmación. Pruebas: `RondaRevision314Permisos.cs`. **Prueba manual pendiente:** con un segundo usuario de Windows sin permiso sobre la carpeta de destino.
- **3.1.3 4a y 4b:** pruebas que fijan el aviso de respaldo de `AvisoSeguro` y la espera de la lectura en vuelo al cancelar con límite de velocidad activo. Pruebas: `RondaRevision314Fallos.cs`.

Pendiente, sin cambios en esta versión: columnas a 860 px (3.1.3, punto 5; requiere captura), revisión de los `catch` vacíos y de `DoEvents` (3.1.3, punto 17), flags de `SHFileOperation` (sin verificar en Windows). El benchmark de 3.1.3 (punto 3) se ejecutó sobre `main`, sin resultados descargables desde el entorno de desarrollo.

## Novedades de la versión 3.1.3

Auditoría externa de 19 puntos sobre 3.1.2. Cada punto tiene su prueba (ver `XoPy.Tests/RondaRevision313*.cs` y `ShellExtension/tests/`). Lo que no se puede probar en CI queda marcado como prueba manual pendiente.

- P0-1 (`CopyEngine.cs`, `DeleteAsync`, `EnumerateFiles`, `EnumerateDirectories`): raíz junction o symlink no recorre su destino. Pruebas: `RondaRevision313Borrado.cs`, `Endurecimiento.cs`.
- P1-2 (`installer/comprobar-carpeta.ps1`, `installer/reglas-acl.ps1`): `InheritOnly` (2) en lugar de 0x8. Pruebas: `RondaRevision313Acl.cs`.
- P1-3 (`MainForm.cs`, `AskDropDestinationAndOperation`): decisión transaccional; «Otro destino» no modifica la lista hasta confirmar. Pruebas: `RondaRevision313Destino.cs`. Cancelar: prueba manual.
- P1-4 (`Ipc.cs`): primera instancia de la tubería, comprobación del proceso servidor desde el cliente, ACL para instancia normal y elevada. Un rechazo no reintenta. Pruebas: `RondaRevision313Ipc.cs` (procesos falsos). No demostrado en Windows como vector de escalada.
- P1-5 (`ShellExtension/XoPyShell.cpp`, `WriteListFile`): BOM, conversión, escritura byte a byte y cierre comprobados; ante fallo no se devuelve el temporal. Pruebas: `ShellExtension/tests/ListaArchivosPruebas.cpp`.
- P1-6 (`ShellExtension/XoPyShell.cpp`, registro): HRESULT propagado (incluido `Approved`); desregistro con subclaves antes que el padre. Pruebas: `ShellExtension/tests/RegistroComPruebas.cpp`.
- P1-7 (`CopyEngine.cs`, `TryFastMove`): atributos de origen y destino previo conservados y restaurados; «movido, pero no restaurado». Pruebas: `RondaRevision312.cs`, `RondaRevision313Mover.cs`.
- P2-8 (`MainForm.Queue.cs`, `UncopiedWithDescendants`): descendientes cancelados, saltados o fallidos; sin completados ni duplicados. Pruebas: `RondaRevision313Cola.cs`.
- P2-9 (`HistoryRestore.cs`): validación por elemento; origen no disponible con su motivo; carpetas homónimas no se funden. Pruebas: `RondaRevision313Historial.cs`.
- P2-10 (`ExternalGestures.cs`, `MainForm.cs`, `ShellPasteHook.cs`): anti-eco por clave de gesto en lugar de firma de tres segundos. Pruebas: `RondaRevision313Gestos.cs`.
- P2-11 (`MainForm.Arranque.cs`): `FinalizarArranque` como único punto que activa `_uiReady`; fallo esencial sin activar. Pruebas: `RondaRevision313Arranque.cs`. Arrastre real, barra y pestañas: prueba manual.
- P2-12 (`GeometriaVentana.cs`, `MainForm.Ajustes.cs`): posición validada contra su monitor, monitor desconectado al principal, tamaño recortado, una sola llamada de posición y tamaño. Pruebas: `RondaRevision313Geometria.cs`. Sin salto visual: prueba manual.
- P2-13 (`EscalaDialogos.cs`, `Dialogs.cs`): pestañas y mínimos escalados por DPI. Pruebas: `RondaRevision313Dialogos.cs`. 100/125/150/200 %: prueba manual.
- P2-14 (`CopyEngine.cs`, `ShellFile.Recycle`): ruta completa y fallos registrados; flags sin cambios. Pruebas: `RondaRevision313Papelera.cs` (archivo, carpeta, bloqueado, acceso denegado, ruta relativa, borrado permanente de respaldo). Sin Papelera y operación abortada: prueba manual.
- P2-15 (`CopyEngine.cs`): indicador de multihilo por hilos efectivos; automático sobre todos los volúmenes; identidad de volumen real. Pruebas: `RondaRevision313Multihilo.cs`. Benchmarks de Native, Managed y Robocopy (1, 2, 4 y máximo hilos): pendientes, requieren discos reales.
- P2-16 (`CopyEngine.cs`, `WriteFileAsync`): búferes liberados si falla la segunda reserva. Pruebas: `RondaRevision313Buffers.cs`.
- P3-17 (primera tanda): fallos de borrado, atributos y limpieza registrados; espera del limitador cancelable. Pruebas: `RondaRevision313Silencios.cs`. El resto de `catch` vacíos, `Application.DoEvents` y `Thread.Sleep` se revisa por módulos en rondas siguientes.
- P3-18 (CI): `contents: write` solo en el job de publicación; capturas como artefactos; Authenticode documentado sin prometer SmartScreen. Pruebas: `RondaRevision313Ci.cs`.


## Novedades de la versión 3.1.1

- **Multihilo aplica el número de Preferencias.** Con el multihilo encendido se usa siempre el número de «Archivos a la vez con multihilo», sin que el motor elija otro. El modo automático solo decide si se enciende, según lo que recomienda el disco. Se quitó la opción «Automático: XoPy decide cuántos».
- **«Tal como quedó» devuelve la lista exacta.** La lista del historial guarda cada elemento (origen, destino, operación y estado). Al devolverla aparecen los mismos archivos, sin fundir carpetas con el mismo nombre en destinos distintos y con el mismo archivo copiado a varios destinos.
- **La barra de avance muestra el destino real.** La ruta del archivo que se escribe es la misma que la de la lista.

## Novedades de la versión 3.1.0

- **«Sin copiar» vuelve a la cola.** En el menú de la lista, «Volver a la cola los sin copiar seleccionados» devuelve a «En cola» los archivos cancelados, saltados o con error.
- **Parar no convierte lo pendiente en «Sin copiar».** Al detener, lo que no había empezado sigue «En cola»; «Tal como quedó» en el historial lo respeta.
- **Mover dentro del mismo disco no pide espacio.** Es un renombrado de Windows (instantáneo): no se comprueba el espacio libre ni se copia nada.
- **Panel TRABAJOS.** El nombre de la lista se ve completo cuando cabe, la velocidad y el tiempo ya no se cortan y la lista se repinta solo donde cambia.

## Novedades de la versión 3.0.9

- **Cambiar el destino de una lista no mueve lo que ya estaba en ella.** Lo añadido antes conserva su carpeta; solo lo nuevo va a la carpeta elegida.
- **Multihilo automático.** Por defecto XoPy recomienda según los discos y lo aplica. El botón del rayo cambia entre Automático, Sí y No. «Sí» usa el número de Preferencias también hacia una memoria USB.
- **Ventana sin salto.** XoPy aparece ya con su tamaño compacto, sin el primer fotograma a tamaño completo.
- **Borrado seguro de carpetas fail-closed.** Si una subcarpeta no se puede leer, se conserva en el origen y se indica; no se borra con el resto.
- **Desinstalar deja el equipo limpio.** La copia portable ya no vuelve a crear «Enviar a → XoPy» ni la integración con el Explorador: eso lo hace solo la copia instalada.
- **Arrastrar sobre una carpeta mueve.** Al soltar archivos o carpetas sobre otra carpeta del Explorador, el menú ofrece «Copiar aquí» y «Mover aquí» con XoPy (sin «Crear accesos directos»), y por defecto mueve.
- **Preferencias más claras.** La ventana es más ancha y las frases largas ya no se cortan. «Opciones avanzadas» pasa de ocho pestañas casi vacías a tres: Carpetas, Copia y Sistema.
- **Columnas al reducir la ventana.** Cada columna se ajusta a su espacio; lo que no cabe se corta con «…».

## Novedades de la versión 3.0.8

- **Mover nunca borra un original sin copia confirmada.** Si el vaciado a disco de la copia falla, o si el original
  cambia mientras se copia, el original se conserva y se indica en la lista.
- **Borrado seguro sin atajos.** Si la sobrescritura de un archivo falla, XoPy no hace un borrado normal de ese archivo:
  queda en su sitio y se avisa. Con borrado seguro activado, la Papelera de reciclaje no se usa.
- **Reemplazo sin espacio: permiso antes de borrar.** Si no caben los dos archivos, XoPy pide permiso antes de quitar
  el antiguo, también cuando eliges «Reemplazar» en el cuadro de conflicto. Sin permiso, o si el antiguo no se puede
  quitar, no se borra nada y el antiguo queda intacto.
- **Comprobación de Tareas programadas.** Si `schtasks` no responde a tiempo, la acción se da por fallida (y el proceso
  se cierra) en vez de tomar un resultado incierto.
- **Arranque con Windows respetado en el instalador.** Si desmarcas «Iniciar con Windows», la instalación ya no lo
  activa a escondidas. El instalador tampoco deja instalar XoPy en carpetas que cualquier usuario puede modificar.
- **Peticiones de la tubería acotadas.** Una petición demasiado larga o incompleta se descarta, y un cliente que no
  envía nada no bloquea el servidor.
- **Copias con atributos fieles.** Una copia conserva el atributo «solo lectura» del original. Las rutas largas
  llegan normalizadas a las API nativas de copia y de renombrado.
- **Historial con un único límite de 300 entradas**, escritura con vaciado a disco y registro de arranque con fecha
  y rotación (`startup.old.log`).
- **Extensión del Explorador y rescate.** La desinstalación borra primero las subclaves del registro. `RESCATAR-XoPy.bat`
  elimina la tarea `XoPyInicio` y distingue «XoPy no estaba abierto» de un fallo real al cerrarlo.

## Novedades de la versión 3.0.7

- **Las subcarpetas del destino se comprueban al escribir.** Una subcarpeta que sea una unión (`mklink /J`) o un enlace
  a otra carpeta (por ejemplo a `Archivos de programa`) ya no permite escribir fuera del destino elegido: XoPy no copia
  nada si lo detecta antes de empezar, y vuelve a comprobarlo en cada archivo por si algo cambia después de confirmar.
- **Los orígenes protegidos también se confirman al copiar**, no solo al mover. Copiar desde `C:\Users\OtroUsuario`
  o desde una carpeta del sistema pide confirmación.
- **«Saltar permisos» (antes «Copiar archivos bloqueados»)** va desactivado por defecto. Con la opción activa, XoPy
  lee con privilegios de copia de seguridad y salta los permisos NTFS. Al actualizar, se desactiva una vez.
- **Reemplazo sin espacio para los dos: se pregunta antes** y, si aceptas, se comprueba que el original se puede leer
  antes de tocar el antiguo.
- **El espacio libre se mira en la carpeta**, no en la raíz de la unidad: un volumen montado en una carpeta da su propio
  espacio.
- **El desinstalador y el instalador** no prometen reanudar copias que no siempre se reanudan.

## Novedades de la versión 3.0.6

- **El rayo solo se enciende cuando hay varios archivos a la vez.** Si la copia va de uno en uno (disco extraíble o
  mecánico, o un solo archivo en marcha), el botón queda apagado y sin número. Con varios copiándose, el número es el
  de archivos que se están copiando ahora. Un «1» junto al rayo ya no aparece.
- **Instalador más claro.** Asistente con el panel oscuro y el icono de XoPy, y las opciones agrupadas: escritorio,
  Ctrl+V del Explorador e inicio con Windows. Las unidades de red con permisos de administrador quedan en «Avanzado».

## Novedades de la versión 3.0.5

- **Icono de cada copia en la bandeja.** El icono principal dice solo lo de la copia 1 (o la que quede primero);
  cada icono adicional dice lo suyo. Antes el principal resumía todas las copias.
- **Devolver desde el Historial, «tal como quedó».** La lista vuelve parada, como si le hubieran dado a Detener:
  el botón dice «Reanudar» y reanudar sigue donde se quedó. Lo ya copiado no se vuelve a copiar ni sale de
  Finalizados (antes, al pulsar Copiar, se recopiaba y desaparecía de Finalizados).
- **Aviso «No cabe en el destino» con opciones.** Ofrece lo mismo que al empezar la copia: continuar de todos
  modos, copiar solo lo que quepa, o decidir al empezar (cerrar la ventana no cambia nada).
- **Barra de desplazamiento oscura** también cuando aparece la vertical (antes podía salir blanca).
- **Anchos de columna automáticos.** Una sola vez al actualizar se devuelven las columnas al reparto automático,
  para que se vea el contenido; lo que arrastres a partir de ahora se guarda.

## Novedades de la versión 3.0.4

- **Sin referencias a otros copiadores.** La documentación, la ventana «Acerca de» y los comentarios del código ya
  no nombran otros programas de copia.
- **Arranque de la copia portable, desactivado de fábrica.** Antes la portable se apuntaba sola al inicio de
  Windows (la configuración se comparte con la copia instalada). Ahora tiene su propia casilla, «Iniciar XoPy al
  encender el equipo», apagada. Al desactivarla se quitan la entrada Run, su aprobación de «Inicio» y las
  entradas obsoletas; una entrada de otro XoPy que sí existe se respeta.
- **Dos XoPy en «Inicio»**: si hay una copia instalada en el equipo, la portable no añade su entrada. La
  instalada, al desinstalarse, también borra su aprobación de «Inicio».
- **Pruebas de CI agrupadas.** Las comprobaciones de cada versión (cola, repetición, arreglos 2.6.7, motor,
  carpeta grande, cancelación, arranque) se ejecutan en un solo paso. Ejecutan todas aunque una falle y el
  resumen completo queda en la página del paso.

## Novedades de la versión 3.0.3

- **Carpeta protegida con la ruta real.** Las uniones, enlaces, `subst`, nombres cortos y prefijos `\\\\?\\`
  ya no esquivan la confirmación. Se revisan también los destinos adicionales (`--to2`) y los orígenes
  que se borran al mover.
- **Copias reanudadas siempre comprobadas.** Un trozo reanudado se compara por hash completo aunque la
  verificación esté apagada; si el original cambió por dentro, se descarta y se copia entero.
- **Documentación corregida.** El README dice ahora qué pasa al pausar y al cancelar según el motor, y
  ya no dice que el archivo se copia «directamente» cuando el temporal falla.
- **Unidades asignadas con el proceso elevado.** Arrastrar o pegar desde Z:, Y:… funciona también sin
  cerrar sesión, leyendo la asignación del usuario si Windows no resuelve la ruta.

## Novedades de la versión 3.0.2

- Versión **3.0.2** en el ejecutable, el instalador y los metadatos (`3.0.2.0`).
- **Arranque más rápido, sobre todo la primera vez.** El ejecutable se publica precompilado (ReadyToRun).
  Registro del Explorador, acceso «Enviar a» y Ctrl+V se preparan después de mostrar la ventana, y solo
  cuando cambia algo (versión, ruta o fecha del ejecutable, o la opción).
- **Iniciar con Windows.** «Iniciar XoPy al encender el equipo» crea la tarea (copia instalada) o la entrada
  de inicio del usuario (copia portable, sin elevación) si no existe, y avisa en la barra de estado si Windows
  no la deja crear. Windows solo arranca aplicaciones de usuario al iniciar sesión.
- **Reemplazar sin espacio para los dos.** Si el archivo nuevo va a sustituir a uno del destino y no caben los
  dos a la vez, XoPy quita primero el antiguo y después copia el nuevo. **Antes pregunta** (una vez por lista) y,
  si aceptas, comprueba antes que el original se puede leer: si no se puede, el antiguo no se toca. Aun así, si
  cancelas o la copia falla a mitad, ese antiguo se pierde (el nuevo no llega a estar completo). Si tampoco
  así cabe, lo dice sin tocar el archivo antiguo.
- Al comprobar el espacio de una copia que sustituye archivos (opción «Sobrescribir»), cuentan los archivos
  que se van a reemplazar.

## Novedades de la versión 3.0.1

- Versión **3.0.1** en el ejecutable, el instalador y los metadatos (`3.0.1.0`).
- **Carpetas protegidas: una sola confirmación.** Copiar o mover a Windows, Archivos de programa,
  ProgramData, las carpetas de inicio comunes o a los perfiles de otros usuarios pide confirmación
  al mandar la copia, también si llega por tubería, por línea de comandos o por Ctrl+V. XoPy compara
  la **ruta real** del destino: una unión (`mklink /J`), un enlace simbólico, un `subst`, un nombre
  corto (`PROGRA~1`) o un prefijo `\\?\` no la esquivan. Se revisan todos los destinos (el principal,
  los adicionales de `--to2` y los de Opciones) y, al mover, también los orígenes que se van a borrar.
  Una vez confirmada, no vuelve a preguntar en las tandas siguientes de esa lista, mientras no cambien
  los destinos ni los orígenes.
- **`--lista` solo acepta listas temporales de XoPy o de la extensión** (`xopXXXX.tmp` en la carpeta
  temporal). Cualquier otra ruta se ignora y no se borra. La instancia elevada ya no vuelve a
  analizar los argumentos originales.
- **Ajustes de una sola ejecución por lista.** `--overwrite` y similares que llegan mientras otra
  copia está en marcha se aplican a su lista y no a la siguiente copia del usuario.
- **Nombres muy largos.** Los archivos con nombres de más de 200 caracteres usan un temporal con
  nombre corto y se copian igual.
- **Verificación fallida.** Si el hash o el tamaño no coinciden, el temporal se borra y la siguiente
  pasada copia el archivo entero: nunca se reanuda una copia que no ha pasado la verificación.
- **Robocopy verifica antes de reemplazar.** El destino anterior no se toca si la copia nueva no
  coincide.
- **Mover archivos grandes** muestra «Verificando» mientras calcula el hash.
- **Instalador:** `EnableLinkedConnections` es una casilla opcional y no se borra al desinstalar.
- **Rutas largas** en la comprobación de «mismo archivo».
- **Sin espacio y archivo antiguo en el destino.** El aviso explica qué queda intacto (el archivo
  que ya estaba y, al mover, el original) y qué hace cada opción: Reintentar, Omitir, Omitir todos
  o Detener. Se elige después de leerlo.
- **Mover sin borrar enlaces.** Si al mover quedan enlaces, uniones o archivos de la nube que no se
  copiaron (Saltar), la carpeta de origen se conserva y la fila dice por qué. Antes se borraban sin
  aviso.
- **Sin restos `.xopy-part.id`.** Al borrar un trozo se borra también su archivo de identidad.
- **Licencia:** [The Unlicense](LICENSE). Dominio público: gratuita y sin condiciones.

## Novedades de la versión 3.0.0

- Versión **3.0.0** en el ejecutable, el instalador y los metadatos (`3.0.0.0`).
- **Ajustes de la línea de comandos solo para esa copia.** `--overwrite`, `--to2`, `--secure`
  y demás ya no cambian `settings.json`: valen para la copia que los pide y después vuelven los
  ajustes guardados.
- **La tubería de instancia única no acepta borrados ni capturas.** Un proceso del mismo usuario
  puede hablar con XoPy por la tubería; las peticiones de borrado se rechazan, y el cliente abre su
  propia ventana con sus permisos.
- **Script al terminar retirado.** Desde que XoPy va elevado nunca se ejecutaba, así que se quitó del
  programa. El aviso al terminar es el sonido de Opciones.
- **Inicio automático con tarea solo en la copia instalada** (Archivos de programa). Una copia
  portable no crea la tarea con privilegios máximos, porque cualquiera que pueda escribir en su
  carpeta podría cambiar el ejecutable.
- **Comandos del sistema por ruta completa** (`robocopy`, `powershell`, `cmd`), no por el PATH.
- **Mover archivos grandes:** por encima de 16 MB el original solo se borra si el **hash** del origen
  y del destino coinciden (antes solo se comparaba el tamaño).
- **Un error «omitido» cuenta como error.** Si eliges Omitir tras un error, el archivo queda como
  fallido con su motivo. Los omitidos por la política de conflictos llevan el motivo escrito.
- **Enlaces y uniones:** al copiar una carpeta con enlaces, uniones o archivos de la nube, XoPy
  pregunta: Saltar, Seguir o Cancelar (antes se saltaban sin avisar).
- **Ctrl+V:** ya no se intercepta en las apps de la tienda (UWP) ni cuando el foco está en un
  cuadro de texto del Explorador (barra de direcciones, búsqueda, cambio de nombre).
- **Carpetas virtuales (Este equipo, Panel de control…):** el menú «Pegar con XoPy» ya no pega en el
  Escritorio. Las rutas de más de 260 caracteres ya no se truncan en la extensión del Explorador.
- **Unidades de red con XoPy elevado:** al enviar una copia a la instancia en segundo plano, y al
  arrastrar o pegar archivos que están en una unidad asignada (Z:, Y:…), XoPy cambia esa letra por su
  ruta de red (`\\\\servidor\\recurso`), que la instancia elevada sí ve. Si Windows no da la ruta, se lee
  la asignación guardada del usuario (`HKCU\\Network`). Así no hace falta cerrar sesión. El instalador
  además activa `EnableLinkedConnections` para el caso en que XoPy tenga que arrancar con UAC; en ese
  caso las unidades asignadas aparecen tras **cerrar sesión una vez**.
- **El instalador y el desinstalador preguntan antes de cerrar XoPy** si está abierto, en vez de
  matarlo sin avisar. Si dices que no, la instalación o desinstalación se cancela.
- **Solo la copia de XoPy habla por la tubería.** La instancia en segundo plano comprueba que el proceso
  que le escribe sea el mismo `XoPy.exe` que ella; cualquier otro programa del mismo usuario recibe un no.
- **Un rechazo nunca pide UAC.** Si la instancia en segundo plano no acepta una orden (borrar,
  capturas), XoPy lo dice en un aviso y no abre el aviso de administrador. Las copias que escriben en
  carpetas protegidas no pasan por aquí: se confirman antes, con la ruta real (ver «Carpetas
  protegidas»).
- **La ventana aparte también revisa sus argumentos** (no reenvía `--install-hooks`, `--self-test-*`
  ni `--screenshot`), porque se abre con un proceso hijo elevado.
- **Las herramientas del sistema se lanzan por ruta completa**: `robocopy`, `powershell`, `cmd`,
  `shutdown`, `schtasks` y `explorer` (desde `C:\Windows`), nunca por el PATH ni desde la carpeta de la app.
- **Mover archivos grandes:** antes de borrar el original, el destino se vacía a disco (no solo a la caché),
  para que un corte de luz no deje la copia a medias.
- **El instalador cierra XoPy pidiendo el cierre normal** (guarda ajustes e historial y deja las copias para
  reanudar) y solo lo fuerza si no sale en 10 segundos.
- **Pruebas unitarias** (`XoPy.Tests`, xUnit) para el escapado de argumentos, el filtro de la tubería y el
  fallo «Omitir tras error». Se ejecutan en CI antes de publicar.
- **Ajustes e historial guardados de forma atómica:** se escriben en un temporal y luego se cambian,
  así un corte de luz no deja el archivo a medias.
- **Enlaces, uniones y archivos especiales al copiar carpetas.** Antes se saltaban en silencio. Ahora XoPy pregunta: **Saltar** (no se copian, y la barra de estado lo indica), **Seguir** (se copia lo que apuntan; cada carpeta se recorre una sola vez, así que un enlace a un antepasado no entra en bucle) o **Cancelar** (la carpeta no se añade).

## Novedades de la versión 2.8.8

- Versión **2.8.8** en el ejecutable, el instalador y los metadatos (`2.8.8.0`).
- **Lista virtual para carpetas enormes.** Una carpeta con decenas de miles de archivos se despliega sin bloquear la ventana: la lista solo crea las filas que se ven (desplegar 137.399 archivos crea 32 filas y tarda menos de un segundo). Se puede ordenar, mover, quitar, cortar, copiar y seleccionar todo (Ctrl+A) sobre el árbol completo.

## Novedades de la versión 2.8.7

- **La desinstalación no deja restos de XoPy.** Además de la carpeta del programa, el menú «Enviar a», el inicio automático y los menús del Explorador, ahora se borran las claves que XoPy escribe mientras funciona (`HKCU\Software\XoPy`, con la marca de copiador predeterminado) y las de los menús contextuales de versiones anteriores, aunque nunca se hubiera abierto la versión nueva. Los datos de `%LocalAppData%\XoPy` también se eliminan.
- **La lista ya no salta al principio al mover un archivo.** La lista se reconstruye con el dibujo congelado y la posición se restaura por mensaje al control (`LVM_SCROLL`), con el orden manual aplicado. Solo se desplaza si el archivo movido sale de la pantalla. La prueba automática cubre el orden inicial; el orden distinto del inicial aún no tiene prueba automática.
- **Los elementos quitados de la lista dejan de copiarse.** Quitar un archivo durante una copia lo saca de la cola del motor: si aún no se había abierto, no se abre; si se estaba copiando, se corta.
- **Carpeta del sistema como destino.** Si el destino es Windows o Archivos de programa, XoPy ofrece «Reiniciar como administrador», «Elegir otra carpeta» o «Cancelar», en vez de fallar archivo a archivo con «Acceso denegado». Además, XoPy arranca con la carpeta del usuario como directorio actual (no `System32`), así una ruta relativa ya no cae en una carpeta del sistema.
- **Con la copia en pausa, el orden de la lista manda.** Antes, al pausar, XoPy dejaba listos hasta el número de hilos de archivos que se copiaban en cuanto se reanudara; ahora no se toma nada nuevo mientras está en pausa, y reordenar afecta a todo lo que falta por copiar.
- **«Preparando la transferencia…» solo sale cuando de verdad no hay archivo en curso.** La cabecera toma el archivo que el motor está copiando, también al eliminar elementos de la lista durante la copia.
- **Aviso de espacio al añadir.** Al añadir archivos o carpetas a cualquier lista (lista nueva, lista en marcha o en pausa), XoPy compara lo que falta por copiar con el espacio libre del destino y avisa si no cabe. Se respeta el ajuste de comprobación de espacio.
- **El rayo muestra los hilos reales.** Mientras copia, el número del rayo es la cantidad de archivos que se están copiando en ese momento, sumando todas las listas en marcha. Sin copia muestra el valor de Preferencias. Se actualiza cada décima de segundo y el aviso del ratón dice lo mismo.
- **Sin avisos de UAC.** XoPy tiene una sola instancia ELEVADA en segundo plano, arrancada por la tarea programada `XoPyInicio` (privilegios máximos). Los accesos directos, el menú contextual, «Enviar a» y Ctrl+V no abren otro proceso elevado: entregan sus archivos a esa instancia por una tubería con permisos explícitos. Si la instancia no está abierta, la tarea la arranca sin UAC. Solo como último recurso (si no existe la tarea) se pide UAC una vez.
- **Bandeja:** «Reiniciar XoPy en segundo plano» reinicia la instancia si se queda bloqueada, y «Cerrar XoPy» la cierra. El instalador y el desinstalador cierran el proceso antes de tocar archivos.
- **Cortar y subir al principio respeta el orden.** Un corte que esperaba a su copia del mismo archivo se mandaba al final de la cola en cada paso. Ahora el corte no se mueve: se adelanta su copia justo delante, y el orden que pusiste se mantiene.
- Versión **2.8.7** en el ejecutable, el instalador y los metadatos (`2.8.7.0`).

## Novedades de la versión 2.8.6

- **La misma carpeta o archivo puede estar dos veces en la lista, con destinos distintos.** Si ya está en la lista, XoPy avisa y pregunta si lo añade otra vez (antes lo ignoraba en silencio). El destino que se muestra es el que se escribe en disco.
- **Añadir no cambia los destinos de lo que ya estaba.** Cada elemento conserva su carpeta, también al añadir con la copia en marcha o en pausa.
- **Todas las formas de añadir usan la lista:** arrastrar a la ventana, copiar y pegar, «Enviar a» y el botón «Añadir». Copiar, cortar y mover trabajan con lo que haya en la lista.
- **Prueba automática de 2, 3, 4 y 5 archivos** añadidos por esas vías, con la copia en marcha y en pausa, y del repetido con otro destino.
- **La carpeta que se muestra es la que se escribe.** Con la copia en marcha, cada archivo enseña la carpeta donde va a parar (la de arranque, o la suya propia si se añadió con otro destino). Antes, al añadir o enviar, la fila podía enseñar una carpeta distinta de la del disco.
- **«Enviar a» con la copia en marcha** solo cambia los archivos que aún no han empezado; lo que ya se copia o se copió se queda donde estaba y la lista conserva su destino.
- **La tanda siguiente copia toda la lista pendiente**, aunque haya filas seleccionadas. Antes, si había una fila marcada al terminar la copia, solo se copiaba esa y el resto se quedaba pendiente.
- **Prueba de arrastre** con la copia en pausa, además de pegar, «Enviar a» y «Añadir».
- Versión **2.8.6** en el ejecutable, el instalador y los metadatos (`2.8.6.0`).

## Novedades de la versión 2.8.5

- **«Añadir» con la copia en marcha usa el destino elegido.** Con «Otro destino», el archivo va a esa carpeta y no a la de la lista. Cada elemento lleva su destino y su acción (copiar o cortar), y en la misma lista se mezclan orígenes y destinos.
- **Tras Detener, volver a añadir funciona.** Un archivo que se quedó sin copiar vuelve a la cola al añadirlo otra vez, sin duplicarse. Pegar o arrastrar a la ventana con la lista detenida la reanuda y copia lo nuevo.
- **Arrastrar y pegar tras Detener.** Antes no hacían nada; ahora se copian (o se cortan, si se eligió cortar).
- **Cada elemento de la cola conserva su destino.** La columna Destino y la preparación de una tanda usan la carpeta propia del elemento (la que se eligió al añadir o arrastrar), no la de la lista. «Guardar lista» también la guarda, y al abrirla cada elemento vuelve a su carpeta.
- **Columna «Destino» en la lista.** Cada fila enseña la carpeta donde va ese archivo (la suya si tiene carpeta propia, si no la de la lista). Antes se llamaba «Subcarpeta» y, con la ruta completa (el valor por defecto), se ocultaba en ventanas estrechas.
- **Volver a añadir un archivo ya copiado.** Si lo añades otra vez, vuelve a la cola y se copia de nuevo. Si el destino ya tiene ese archivo, se aplica la política de conflictos de siempre (preguntar, renombrar, etc.). Solo archivos sueltos: los de dentro de una carpeta copiada se vuelven a añadir eligiendo la carpeta.
- **Archivos de una carpeta pegada con destino propio.** Si pegas o arrastras una carpeta a una subcarpeta nueva mientras otra copia está en marcha, sus archivos van a esa subcarpeta y no a la carpeta de la lista, aunque el pegado caiga en la tanda siguiente.
- **Maximizar también en la vista compacta.** El botón de maximizar de Windows funciona en la vista completa y en la compacta.
- **Versión 2.8.5** en el ejecutable, el instalador y los metadatos (`2.8.5.0`).

## Novedades de la versión 2.8.4

- **Arrastrar con lista abierta: destino y copiar o cortar.** Tras elegir la lista, XoPy pregunta el destino (el mismo de la lista u otro) y después si copiar o cortar. Antes añadía con el destino de la lista y sin preguntar.
- **Icono de bandeja apagado también durante las copias.** Con el copiador desactivado, el icono de progreso de la bandeja sale en gris; al activarlo vuelve a color.
- **Devolver una copia parada desde el historial.** Pregunta si quieres la lista tal como quedó (lo copiado en Finalizados, lo que faltaba en Pendientes) o la lista inicial. Solo pregunta en copias detenidas, con pendientes o con errores.
- **Volver a copiar finalizados.** En el menú de la lista, «Volver a copiar los finalizados seleccionados» pone otra vez en la cola los archivos ya copiados (no con la lista copiando).
- **El historial nombra los errores.** Una copia con errores guarda qué orígenes fallaron, y el cuadro de devolver los muestra.
- **Arrastre con la lista copiando.** «Otro destino» abre una lista nueva con ese destino y no cambia la carpeta de la copia en marcha.
- **USB de uno en uno.** Un disco USB externo (aunque Windows lo marque como fijo) copia con un solo hilo, igual que una memoria extraíble. Un origen USB limita a dos.
- **Añadir con la copia en marcha pregunta destino y acción.** Con una lista copiando o en pausa, «Añadir» pregunta la lista, el destino (el mismo u otro) y si copiar o cortar, igual que al arrastrar. Cada elemento lleva su propio destino y acción, y una carpeta con destino propio pasa ese destino a sus archivos.
- **Maximizar con el botón de Windows en la vista completa.** Con la lista visible, el botón maximiza la ventana a toda la pantalla. En la vista reducida el botón de maximizar queda apagado, como antes.
- **Sin botón de pantalla completa.** Se quita el botón de la barra; para ocupar la pantalla se usa el botón de maximizar de la ventana.
- **Versión 2.8.4** en el ejecutable, el instalador y los metadatos (`2.8.4.0`).

## Novedades de la versión 2.8.3

**Bandeja apagada, arrastre con cuadro y parada más clara.**

- **Icono apagado.** Mientras el copiador esté desactivado desde la bandeja, el icono de XoPy se ve en gris. Al activarlo vuelve el normal. Las copias en curso siguen mostrando su progreso.
- **Arrastrar con listas abiertas.** Soltar archivos con alguna lista abierta siempre muestra el cuadro de lista (lista actual o nueva), también con la copia en pausa o sin empezar. Cada opción dice lo que pasa al pulsarla.
- **Detener deja la lista en Trabajos.** La lista parada se ve con su icono de parada y el botón pasa a «Reanudar». La ventana vuelve al tamaño compacto.
- **Lo añadido con una copia en marcha va al final**, y cortarlo otra vez no lo sube.
- **Versión 2.8.3** en el ejecutable, el instalador y los metadatos (`2.8.3.0`).

## Novedades de la versión 2.8.2

**Listas, bandeja y arrastre más coherentes; copia USB y bloqueos corregidos.**

- **Bandeja: «Desactivar».** El menú del icono de la bandeja tiene «Desactivar» (o «Activar», si ya está desactivado). Apaga solo la sustitución del copiador: Ctrl+V vuelve al de Windows. XoPy NO se cierra; «Salir» sigue siendo la única forma de cerrarlo.
- **Lo añadido va al final.** Los archivos que se añaden a una lista (con una copia en marcha también) entran detrás de lo que ya hay. Antes se metían delante de la primera carpeta y salían arriba del todo. El orden se cambia a mano, como siempre.
- **Arrastrar pregunta igual que pegar.** Soltar archivos con una copia en marcha muestra el mismo cuadro de lista y destino que al pegar o cortar (misma lista, otro destino, lista nueva…). Lo decide la preferencia «Preguntar qué hacer si ya hay una transferencia en curso».
- **Un solo cuadro por pegado.** Un mismo Ctrl+V ya no abre dos cuadros idénticos: la misma petición llegada en menos de 3 segundos se descarta.
- **Ventana de copia en tamaño mínimo.** Al empezar una copia, la ventana se pone en su tamaño mínimo (el que deja ver todos los botones), también si ya estaba delante.
- **USB en multihilo.** Un destino USB o memoria extraíble copia de uno en uno: varias escrituras a la vez a una memoria flash la hacían más lenta. Un origen extraíble limita a dos.
- **Menos trabajo en la interfaz al seleccionar y mover.** «Al principio/final», arrastrar para reordenar y la limpieza de carpetas ya no reconstruyen el índice de la lista por cada elemento seleccionado (era cuadrático).
- **Desplegar carpetas sin bloquear.** Al pulsar la flecha de una carpeta, la lista ya no se vuelve a crear entera: solo se añaden o quitan las filas de ese tramo. Con listas de decenas de miles de archivos, la ventana dejaba de responder.
- **Registro de copia más claro.** «Fin» muestra el tiempo de copia y el de reloj, y anota cada pausa y cada reanudación. Así se ve si una copia lenta fue lenta de verdad o se quedó en pausa o esperando.
- **Versión 2.8.2** en el ejecutable, el instalador y los metadatos (`2.8.2.0`).

## Novedades de la versión 2.8.1

**Copiar y mover a la vez, sin perder lo que ya se estaba copiando.**

- **Operación por elemento.** Si con una lista copiando pegas un archivo cortado y lo añades a esa misma lista, ese archivo se mueve y el resto sigue copiándose. Arrastrar archivos copia; con Mayús pulsada, mueve (si el origen lo permite). La cabecera, el panel de estado y el historial dicen «Copiar y mover» cuando la lista hace las dos cosas.
- **Detener sin tumbar XoPy.** Corregido un fallo de la copia nativa: al detenerla, la excepción salía del callback de `CopyFileExW` y podía cerrar el proceso. Ahora la parada llega a Windows como cancelación y la lista pasa al Historial.
- **Pruebas automáticas ampliadas en cada compilación.** El workflow de Windows ejecuta `--self-test-repeat`, `--self-test-fixes`, `--self-test-mixta` (operación mixta) y `--self-test-cancelar` (detener a mitad con los tres motores, nativo, administrado y Robocopy, y seguir copiando después).
- **«Enviar a» comprobado.** La instalación crea el acceso y la desinstalación no deja ningún `*XoPy*.lnk`.
- **Rendimiento medido.** El workflow copia el mismo lote con cada motor y registra MB/s. Las cifras sirven para comparar motores en el mismo runner; no son garantía de velocidad en tu equipo.
- **Cola viva.** Lo que se añade a una lista que ya copia entra en su cola en el orden de la lista: un archivo puesto al principio se copia en cuanto haya hueco, no al terminar la tanda de ahora.
- **Sin topes de velocidad.** Sin límite de velocidad configurado (por defecto), la copia va a la velocidad que dé el disco, con los archivos a la vez que pidas. Solo se bajan los hilos automáticamente cuando hay un disco mecánico: uno si origen y destino están en ese mismo disco (el cabezal no se pasa buscando), dos si son discos distintos. En SSD no se toca nada.
- **Arrastrar sin preguntar.** Con una copia en marcha, soltar archivos los añade a la lista que estás viendo, con su destino, sin ningún cuadro.
- **Mismo archivo a varios destinos y luego cortar.** Un archivo puede copiarse a varios destinos y cortarse en la misma lista. El corte espera a sus copias, se ejecuta al final, quita el origen y no crea duplicados «(1)».
- **Historial.** Devolver una lista detenida recupera la lista entera; lo ya copiado entra como terminado y no se vuelve a copiar. La columna «Resultado» se ve entera.
- **«Ya estaba en la lista».** Si se añade algo que ya está en la lista, XoPy lo dice en lugar de no hacer nada.
- **Versión 2.8.1** en el ejecutable, el instalador y los metadatos (`2.8.1.0`).

## Novedades de la versión 2.7.9

**La cola se mantiene quieta mientras se copia.**

- **Sin parpadeos al actualizar.** El bloqueo de dibujo del `ListView` ahora se anida correctamente con `AddRange`; Windows solo vuelve a pintar cuando las filas, las columnas y el desplazamiento ya están en su sitio.
- **Sin salto al principio.** En las actualizaciones automáticas se conserva la fila que estabas viendo, incluso si delante entran o salen archivos. Si esa fila acaba de terminar, se usa la siguiente que siga visible.
- **El orden de la cola no cambia por actualizar el estado.** Las pruebas automáticas comprueban el orden y la posición de desplazamiento al quitar filas de «En cola» y al añadirlas o retirarlas de «Finalizados».
- **Versión comprobada en el ejecutable y el instalador.** El workflow de Windows valida los metadatos `2.7.9.0`, guarda el SHA del commit de origen y genera huellas SHA-256 para los artefactos.

## Novedades de la versión 2.7.8

**Cuarto repaso con la aplicación delante: catorce pegas, y la gorda es la de siempre —137.399 archivos.**

- **Las listas enormes ya no cuelgan la ventana.** «XoPy — en pausa · 1,5 % (No responde)». El repaso de la lista se da tres veces por segundo y recalculaba el texto de **todas** las filas: con 137.000 archivos eran casi un millón de textos por segundo en el mismo hilo que atiende los clics y reparte el trabajo de la copia. Ahora solo se repasa **lo que se ve en pantalla** (treinta filas), las filas se crean de una tacada y el espacio libre del disco se consulta una vez por segundo, no por archivo.
- **Saltarse los archivos repetidos es instantáneo.** Quitar cada fila de la lista obligaba a Windows a buscarla una por una: con miles de saltos, la espera era eterna. Y encima los saltados se iban a la carpeta de errores. Ahora se quitan por bloques (o se repinta la lista entera de golpe si son muchos).
- **Omitir no es fallar.** La pestaña «Errores» pasa a llamarse **«Sin copiar»** —ahí está todo lo que no llegó al destino: lo omitido, lo cancelado y lo que falló— y solo se pinta de rojo si hay errores de verdad. El historial lo cuenta igual: «Detenida · 2 errores · 1.500 omitidos · faltan 30».
- **Copiar, Mover y Verificar vuelven a ser solo iconos.** Con su explicación al pasar el ratón por encima.
- **El número del rayo es el de la configuración.** Ponía «1» y copiaba cuatro archivos a la vez.
- **Con la copia en pausa, la tarjeta de TRABAJOS dice «En pausa»**, no «Copiando ahora».
- **«Enviar a → XoPy» desaparece al desinstalar.** El acceso directo se quedaba en la carpeta SendTo. El desinstalador lo borra ahora, y `herramientas\RESCATAR-XoPy.bat` también.
- **Ni una lista vacía de adorno.** La lista en blanco se cerraba sola solo si no era la que estabas mirando; ahora se va igual, siempre que quede otra con archivos.
- **La ventana no se encoge si ya estaba abierta.** Al empezar una copia, XoPy se pone en su tamaño reducido **solo si no estaba a la vista**; si ya la tenías abierta, se queda como la tenías.
- **Guardar la lista de copia y volver a abrirla**, desde la propia cabecera de TRABAJOS: dos botones, uno guarda el `.xopyq` y el otro lo abre en una lista nueva.
- **Aviso sonoro al terminar, encendido de fábrica** y con sonido a elegir en Preferencias (se puede probar antes de aceptar).
- **La pestaña vuelve a «En cola» al abrir otra lista o al añadir archivos.** Si una copia acababa de terminar, XoPy dejaba delante «Finalizados»; añadías archivos a otra lista y parecía que no se hubiera añadido nada.

## Novedades de la versión 2.7.7

**Tercer repaso con la aplicación delante: las trece pegas de la lista.**

- **Un toque en la flecha de subir mueve UNA fila.** Movías un archivo que estaba debajo de varias carpetas plegadas y pegaba un salto de cinco filas, colándose en medio. El motivo: el sitio al que se mandaba se calculaba con respecto a **una carpeta**, y una carpeta con contenido no ocupa una fila propia —su cabecera se dibuja delante de su primer archivo—, así que «ponerse antes de la carpeta» no significaba «ponerse encima de esa fila». Ahora el salto se calcula siempre contra una fila de verdad.
- **Dos botones nuevos: al principio y al final.** Al lado de las flechas de subir y bajar. Con una lista de ochocientos archivos, pulsar ↑ ochocientas veces no era forma de trabajar.
- **La lista y el panel TRABAJOS enseñan siempre lo mismo.** Este era el fallo gordo detrás de «se va liando con varias listas»: había un camino que cambiaba de lista activa **sin cambiar los archivos que se enseñan**, y XoPy quedaba partido en dos —la rejilla llena de archivos y, al lado, la tarjeta diciendo «Sin archivos añadidos» y la pestaña «En cola (0)»—. Ya no puede pasar: la rejilla no es una copia de la lista, **es** la lista.
- **Mandar dos veces lo mismo al mismo sitio no monta dos listas gemelas.** Si eso ya está a medias en otra lista, se sigue en esa. A otra carpeta distinta sí se crea otra, claro.
- **Los archivos grandes se copian mucho más rápido.** El bucle leía 4 MiB, esperaba, escribía 4 MiB, esperaba… con un disco siempre parado. Ahora hay dos búferes que se turnan: mientras un trozo sale hacia el destino, el siguiente ya se está leyendo del origen. Los dos discos trabajan a la vez.
- **Copiar, Mover y Verificar llevan su nombre escrito.** Eran tres iconos sueltos —dos cuadraditos, unas tijeras y un visto— y nadie sabía qué hacían, siendo la acción principal del programa.
- **Ordenar por tamaño ordena de verdad.** Una carpeta que no se hubiera abierto valía cero, así que todas empataban y la lista parecía no moverse. Y el cálculo recorría la lista entera una vez por archivo: con una carpeta grande, la ventana se colgaba.
- **«Cancelar» por falta de espacio cancela del todo.** Salía el cartel de «no cabe», dabas a Cancelar… y volvía a salir, hasta tres veces. Cancelar solo cortaba ese intento y la lista seguía apuntada para empezar.
- **Al terminar, la cuenta clara.** «Copiados 812 archivos · 4,3 GB · sin copiar 6 · CON ERROR 2. Están en la pestaña Errores», y en el registro cada archivo que no llegó, con su nombre y su motivo.
- **«En cola» y «Pendiente» eran el mismo estado con dos nombres.** Ahora las dos cosas dicen «En cola».
- **Las tarjetas de TRABAJOS se leen.** El estado se llevaba todo el ancho y el nombre salía como «Lista d…». Ahora manda el nombre, la columna es más ancha y una copia parada dice «A medias», no «En pausa» (nadie la había pausado).
- **El botón del rayo ocupa lo que necesita** y no el doble.
- **La franja blanca del Historial, fuera.** Y XoPy ya no va diciendo «reemplazo del copiador de Windows» en la bandeja ni en la barra de título: lo hace, pero no hace falta anunciarlo.

## Novedades de la versión 2.7.6

**Segundo repaso con la aplicación delante: las trece pegas, una por una.**

- **Una carpeta con muchísimos archivos ya no cuelga la ventana.** Al soltar una carpeta grande XoPy se quedaba en «(No responde)». Buscaba los hijos de cada elemento recorriendo la lista entera **una vez por archivo**: con veinte mil archivos eso son cientos de millones de comparaciones. Ahora se hace un índice una sola vez y lo que tardaba minutos tarda milisegundos.
- **Toda copia arranca en vista compacta.** Le das a Copiar y la ventana se encoge sola a la barra de progreso, sin la lista por delante. No se guarda en Preferencias: es solo mientras dura esa copia.
- **Al terminar, la ventana se quita de en medio.** Si era la última copia se va **a la bandeja**; si quedan otras en marcha **salta a la siguiente** que esté copiando. Lo mismo al detener. Ya no se queda una ventana grande en pantalla esperando a que la cierres.
- **La columna «Archivo y ruta» se ve entera.** La ruta más larga de la lista cabe en su columna, sin «C:\…\informe.pdf». Si por eso hay que desplazarse en horizontal, la barra de abajo sale en oscuro como el resto de la ventana.
- **Reordenar ya no manda la lista al principio.** Movías un archivo y el listado pegaba el salto hacia arriba. Era el congelado del dibujo, que al soltarlo recolocaba el desplazamiento desde cero.
- **Un archivo sube por encima de las carpetas sin atascarse.** Llegaba a una carpeta plegada y ahí se plantaba. Ahora el movimiento se calcula sobre lo que de verdad estás viendo, así que salta el bloque entero de una vez.
- **Y las carpetas enteras se mueven igual que un archivo.** Carpeta, subcarpetas y archivos viajan juntos y en su sitio.
- **El Historial, de arriba abajo.** Dos columnas nuevas: **qué** se copiaba y **de dónde** salía. Los anchos se reparten con lo que hay dentro, la ventana nace más ancha y la franja blanca de la cabecera se ha ido.
- **Sin copia en marcha no hay lista de propina.** Al abrir XoPy ya no te espera una lista vacía que nadie ha pedido.
- **Arrastrar sin lista activa pregunta primero a dónde.** Eliges la carpeta y después te ofrece **copiar ahora, mover ahora o dejarla preparada**.
- **Se acabó la barra blanca al mover la ventana.** Las barras de desplazamiento que ya existían se repintan con el tema oscuro en cuanto se aplica, en lugar de esperar a que Windows se dé por enterado.

## Novedades de la versión 2.7.5

**Primer repaso con la aplicación delante.**

- **Guardar la lista de copia y volver a abrirla.** «Guardar esta lista de copia…» (Ctrl+S) deja un archivo `.xopyq` con los archivos **en el orden en que tú los has dejado** y con su carpeta de destino. Al abrirlo, la lista entra **en una lista nueva**, sin tocar la que tuvieras montada, y espera a que pulses Copiar. Lo que ya no exista se avisa y se salta.
- **Mover un archivo ya no da el tirón hacia arriba.** La lista se iba un instante al principio y volvía. Era que se recolocaba el desplazamiento desde cero; ahora se mueve con la orden propia de Windows y se queda clavada donde estabas.
- **La columna de la ruta se ve entera.** Se medían solo las primeras 400 filas para decidir el ancho, así que la ruta más larga se cortaba. Ahora se miran todas.
- **Las carpetas van en dorado.** Tamaño, estado y progreso de carpetas y subcarpetas se pintan en dorado para distinguir de un vistazo lo que es una carpeta de lo que es un archivo. Si algo falla, manda el rojo.
- **Comprobado que el multihilo es de verdad multihilo.** Hay una prueba automática que cuenta cuántos archivos se copian a la vez: con el rayo apagado, **uno y solo uno**; encendido, varios. Si alguna vez dejara de cumplirse, la compilación se para.
- **Detener una copia la manda al Historial.** Ya no se queda ocupando sitio en Trabajos con la copia a medias: sale de ahí y queda apuntada como «Detenida · faltan N».
- **…y desde el Historial vuelve a Trabajos.** Dos botones nuevos: «Devolver a Trabajos» (la prepara y la deja quieta) y «Devolver y reanudar» (la prepara y arranca). Lo que ya estaba copiado se salta solo. También vale con doble clic.
- **Se acabaron las listas vacías de propina.** Al terminar una copia con otras en marcha se quedaba una lista en blanco que nadie había pedido. Ahora se salta a la que esté copiando o a la que tenga archivos esperando, y las vacías se barren.
- **Lo que no se copia va a «Errores», no a «Finalizados».** Hay un tercer botón de vista: **En cola · Finalizados · Errores**. En «Finalizados» solo entra lo que se copió bien; lo fallido, lo saltado y lo cancelado va a «Errores».
- **Copiar un archivo y cortarlo después ya no da el error 32.** El programa que tenía el archivo cogido **era el propio XoPy**, que lo había dejado abierto al comprobarlo. Arreglado. Y cuando el que lo tenga abierto sea otro programa, XoPy **te dice cuál es y con qué número**, en vez del «lo está usando otro proceso» de siempre.
- **El pie ya no parpadea cuando hay un aviso esperando.** Mientras el cuadro de error espera tu respuesta no se copia nada, así que ahora pone **«Esperando tu respuesta»** y el tiempo se congela, en lugar de ir alternando «0 B/s · quedan 08:01» con el dato viejo.
- **Al arrastrar y pedir «lista nueva con otro destino», XoPy pregunta qué hacer.** Después de elegir la carpeta ya no se queda la lista ahí parada: te ofrece **copiar ahora, mover ahora o dejarla preparada**.
- **Los cuadros de aviso parten el texto por palabras.** Una ruta larga ya no se corta a mitad de palabra ni se sale del cuadro.

## Novedades de la versión 2.7.4

**El repaso del usuario con la aplicación delante, pega por pega.**

- **La copia va en el orden en que tú dejas la lista.** Ordenabas a mano, subías un archivo al principio… y la copia seguía yendo por donde le daba la gana. Eran dos cosas a la vez: al ordenar se borraba el orden que habías puesto, y al motor nadie se lo contaba. Ahora **el orden vive en cada lista** (cambias de lista y vuelves y sigue igual) y **se le pasa al motor en caliente**: si mueves un archivo arriba con la copia en marcha, se adelanta de verdad, y la barra de estado te dice cuántos quedan por copiar en ese orden.
- **Cerrar varias listas de una vez.** En TRABAJOS las listas se marcan como en el Explorador —Ctrl para ir sumando, Mayús para un bloque, **Ctrl+A** para todas— y se cierran juntas con **Supr**, con el botón o desde el menú. **Mayús+Supr** las cierra sin preguntar.
- **Se acabó el parpadeo de TRABAJOS.** La columna se rehacía entera varias veces por segundo mientras se copiaba. Ahora las tarjetas se reaprovechan (ya no se borran y se vuelven a crear), la lista no borra su propio fondo y el cambio de lista se hace con el dibujo congelado: lo único que se mueve son los números.
- **Los botones con flechita ya no se ponen blancos al desplegarse.** Al abrir su menú, el botón quedaba en blanco de Windows en mitad de la barra oscura. Era el pintor del menú, no el botón.
- **La rueda del ratón mueve LO QUE ESTÁS SEÑALANDO.** Antes había que pinchar primero para que la rueda hiciera caso. Ahora basta con poner el ratón encima de la lista, de TRABAJOS o del panel de detalles y girar.
- **Al marcar un archivo se señalan también los tramos hermanos.** Si una carpeta está partida en «carpeta 1», «carpeta 2» y «carpeta 1 (continuación)», se iluminan todos los trozos del mismo bloque, no solo el de abajo.
- **La ventana en «vista corta» ya obedece, aunque esté maximizada.** «Ocultar lista» con la ventana maximizada no hacía nada: Windows se guarda el tamaño «para cuando la restaures» y pasa de él. Ahora XoPy **sale de maximizado primero** y después encoge, así que el botón y el Ctrl+V funcionan siempre.
- **Cortar y pegar en la misma carpeta no dice nada.** Salía un cuadro «Eso ya está en esa carpeta». Mover algo adonde ya está no es un error: no es nada. Ahora no sale ningún cuadro, no se toca ni un archivo y se dice de pasada en la barra de estado. Si de lo que pegas una parte viene de fuera, **esa parte sí se mueve** y la que ya estaba se deja en paz.
- **Lo que se salta deja de contar.** Un archivo saltado, fallido o cancelado seguía pesando en el total como si estuviera por copiar: la barra no llegaba nunca al cien por cien y el **tiempo que queda** se calculaba con unos megas que ya nadie iba a escribir, así que se quedaba inflado hasta el final (hasta cinco veces lo que faltaba de verdad). Ahora se descuenta lo que no se va a copiar, y lo que sí se copió de ese archivo antes de rendirse sigue contando.
- **Con varias listas, Copiar vuelve a copiar.** Le dabas a Copiar y no pasaba nada: XoPy buscaba el contenido de las carpetas en la lista que tenías delante, no en la que había pulsado, y la copia salía vacía. Lo mismo con el destino, con el resultado de analizar una carpeta (se perdía o aparecía en la lista equivocada) y con el relanzado al terminar (arrancaba la lista que no era). **Ahora cada lista lleva lo suyo**: sus archivos, su destino, su análisis, su orden y lo que tiene que hacer al acabar.

## Novedades de la versión 2.7.3

**Lo que el usuario volvió a pedir después de la 2.7.2.**

- **«Añadir» abre UN cuadro que sirve para todo.** Ya no hay que decidir antes si quieres archivos o carpetas: el buscador propio de XoPy enseña las carpetas **y** los archivos juntos en la misma lista, marcas los que sean —uno, varios, mezclados— y «Añadir» se los lleva todos. También vale escribir o pegar una ruta, y entrar en una carpeta y pulsar «Añadir» sin marcar nada la añade entera. (El cuadro de Windows no permite esto: o archivos o carpetas, nunca las dos cosas.)
- **La ventana nace con el ancho que de verdad necesita la barra.** «Detener» se escondía en el desplegable nada más abrir el programa cuando Windows usa la letra al 125 %. Ahora XoPy mide la barra con la letra que tengas puesta y la ventana no puede abrirse más estrecha que eso: **desde el primer momento se ven todos los botones**.
- **Nada de textos cortados en Preferencias.** El botón «Examinar…» tenía el ancho clavado a 124 px y con letra grande se quedaba en «Examina…»; las filas de las pestañas crecen ahora con la letra, y las dos columnas de opciones llevan aire por debajo para que la última opción no quede partida contra el borde.
- **El rayo dice «NO» en mayúsculas.**
- **La ruta marcada baja en escalera, sin rayas de más.** Al marcar un archivo se pintaban en azul las líneas verticales de **todos** los niveles de su izquierda, una debajo de otra. Ahora cada nivel llega **solo hasta su hijo**, donde está el codo: un único trazo que va siguiendo la ruta y nada más.
- **Se acabó el pestañeo al mover un archivo o cambiar de lista.** Rehacer las filas no era un solo repintado: detrás venían el ajuste de columnas, el desplazamiento y la franja de la barra, y cada uno enseñaba la lista a medio hacer. Ahora Windows no pinta nada mientras dura la faena y la lista aparece de una vez, ya terminada.
- **Añadir a una lista EN PAUSA ya no abre otra lista.** Los archivos entran en la lista que está parada y se copian en cuanto le das a Reanudar. Y al soltar archivos con una copia en marcha, XoPy **pregunta** dónde van (o no pregunta y abre lista nueva) según lo que tengas marcado en Preferencias → «Al añadir o soltar con una copia en marcha, preguntar en qué lista van».
- **El icono del reloj enseña el porcentaje Y la copia que es.** El numerito de la copia iba en una chapa encima de las cifras y a 16 px se tapaban el uno al otro. Ahora el icono se parte: el porcentaje a la izquierda y la copia en su propia banda a la derecha; se leen las dos cosas.

## Novedades de la versión 2.7.2

**Las ocho pegas de la 2.7.1, una por una.**

- **La línea que une la carpeta con su archivo ya va marcada.** Al marcar un archivo se iluminan él y sus carpetas, y ahora **el trazo vertical que los une** se pinta en azul en todas las filas por las que pasa (y solo en esas). Antes el archivo y la carpeta se encendían, pero el camino entre los dos se quedaba gris.
- **La carpeta se parte en tramos: «carpeta 1», «carpeta 2» y «carpeta 1 (continuación)».** Si cuelas un archivo de otra carpeta en medio de la primera, la lista lo enseña tal cual: cada tramo con su cabecera, su tamaño y su flecha, y **cada tramo se pliega y se despliega por separado**. Plegada, la carpeta se comporta igual que desplegada: no se recoloca nada.
- **El botón dice «Pausar» o «Reanudar» según la lista que estés mirando.** Con dos copias a la vez, una en pausa y otra corriendo, el botón ya no se queda con el texto de la última que tocaste: se recalcula en cada repaso a partir del motor de **esa** lista.
- **Un icono junto al reloj por cada copia.** Cada copia en marcha tiene su propio icono con **su** porcentaje; al pasar el ratón se leen todas. Según terminan, su icono desaparece, y cuando acaba la última vuelve el icono normal de XoPy.
- **Copiar va MUCHO más rápido con lotes de muchos archivos.** **Cuántos archivos copia a la vez** lo decide XoPy mirando los discos (automático, por defecto), o lo fijas tú en Preferencias desmarcando «Automático». El multihilo se puede encender en cualquier disco y en cualquier momento, también con una copia ya en marcha. Además ya no pide crear la carpeta de destino archivo por archivo (se recuerda la que ya existe), al **mover** se dejan de releer los archivos grandes para compararlos, y repasar la lista de miles de elementos dejó de recorrerla entera tres veces por segundo. **De fábrica viene encendido** (si vienes de una versión anterior se enciende al actualizar).
- **Un solo botón «Añadir»**, que acepta archivos **y** carpetas en el mismo cuadro. El hueco que deja lo ocupa **«Listas»**: todas tus listas de copia con su estado, sus archivos y su porcentaje, para saltar de una a otra de un vistazo.
- **Se acabó la palabra «multihilo».** El botón del rayo dice **«no»** o el **número** de archivos que se copian a la vez, y en Opciones pone «Copiar varios archivos a la vez (se puede encender en cualquier disco y en cualquier momento)».
- **«Saltar» funciona también con la copia en pausa.** Si los hilos se habían quedado esperando justo antes de abrir el siguiente archivo, el botón no hacía nada; ahora marca el que viene y, al reanudar, se lo salta sin llegar a abrirlo.
- **Ordenar por tamaño ordena TODOS los archivos**, estén en la carpeta que estén: se abren todos los tramos, los archivos se colocan de mayor a menor y las carpetas quedan al final. Funciona también pulsando en la cabecera «Tamaño» (o en «%»), y al segundo clic se invierte.

## Novedades de la versión 2.7.1

- **Al terminar, la copia se guarda en el Historial y queda una lista nueva y vacía.** Era el fallo gordo: la lista se quedaba con todo lo ya copiado y, al pegar otra cosa, XoPy repasaba la lista entera otra vez (de ahí los «archivo (1)» por miles) o contestaba «ya está todo copiado» y no hacía nada. Si la copia ha terminado con errores **no** se archiva: se deja a la vista para poder reintentarla.
- **Pegar hace algo SIEMPRE.** Haya una copia en marcha, en pausa o ya terminada, lo pegado (o arrastrado) empieza en una lista limpia y arranca al momento, a la vez que las demás.
- **Copiar un montón de archivos (o mover cualquier cosa) a la carpeta donde ya están: ahora se pregunta antes de tocar el disco.** Mover el Escritorio al propio Escritorio dejó 3396 errores y miles de duplicados sin avisar de nada. Ahora sale un cuadro que dice qué está ya ahí y ofrece elegir otra carpeta, duplicar a propósito o cancelar. Duplicar **uno, dos o tres** archivos en su propia carpeta se sigue haciendo sin preguntar, como en Windows.
- **La lista ya no parpadea mientras se copia.** No se vuelve a construir entera en cada archivo terminado (como mucho una vez por segundo, y la última al acabar), solo se repintan las filas que han cambiado de verdad y **las columnas dejan de moverse solas**: el ancho medido ya nunca se encoge solo.
- **El resaltado marca el archivo y sus carpetas, y NADA más.** Se ha quitado de raíz el resaltado por niveles que encendía filas vecinas.
- **Reordenar funciona con las carpetas abiertas y cerradas.** El orden que dejas es el que se ve, el que se guarda al plegar y desplegar, y **el orden en el que copia el motor**. Mover un archivo entre dos carpetas no le cambia la carpeta de destino.

## Novedades de la versión 2.7.0

- **El tiempo que queda ya no se infla.** Decía «15 minutos» en una copia de dos. Ahora se calcula con la velocidad de los últimos doce segundos **y** con la media desde que se movió el primer byte (sin contar el rato de preparar la lista ni las pausas), se queda con la mejor de las dos y baja casi al momento cuando la copia va rápida; subir sigue siendo lento, para que no dé bandazos. La prueba automática compara, muestra a muestra, lo que decía que faltaba con lo que faltó de verdad.
- **Al marcar un archivo se iluminan el archivo y sus carpetas, y nada más.** Las filas que quedan en medio ya no se encienden: de ellas solo se pinta en azul la **línea discontinua** que une la carpeta con su archivo.
- **Pegar (o arrastrar) con una copia en pausa vuelve a funcionar.** Antes no pasaba absolutamente nada: los archivos entraban en la lista pausada y se quedaban esperando una copia que nadie iba a reanudar. Ahora se abre **otra lista** y **empieza a copiar al momento**, a la vez que la que está parada. Vale para Ctrl+V, para «Pegar» del Explorador, para «Enviar a» y para arrastrar a la ventana.
- **La lista es un árbol de verdad.** Cada archivo y cada carpeta ocupan **su** sitio: plegar y desplegar ya no recoloca nada, porque las filas no se construyen a partir de los archivos. Subir y bajar mueve el elemento entre sus hermanos (una carpeta, con todo lo que lleva dentro).
- **Las columnas enseñan el dato entero.** Se miden con el contenido más largo y con el título de la cabecera: se acabó el «Pro…» y el «C:\…\informe.pdf». Si entre todas no caben, se desplaza la lista, pero no se esconde el texto. Con F8 se vuelve al reparto automático.

## Novedades de la versión 2.6.9

- **Se ilumina la ruta entera, no solo el archivo y sus carpetas.** Al marcar un archivo, XoPy enciende **todas las filas por las que pasa el camino** desde la carpeta de arriba hasta él —incluidas las de los archivos que quedan en medio—, con una franja azul a la izquierda que va de arriba abajo sin cortes: la fila marcada con la banda gruesa, sus carpetas con la banda media y el resto del recorrido con la banda fina, más el trazo azul continuo que las une. Así se sigue el camino con la vista de un tirón aunque la lista esté reordenada a mano.
- Con varias filas marcadas no se ilumina nada, como antes: el resaltado contesta a «¿de dónde sale **este** archivo?».
- La prueba automática comprueba ahora que el camino **no tenga huecos** entre la carpeta de arriba y el archivo.

## Novedades de la versión 2.6.8

**Las nueve pegas de la 2.6.7, una por una.**

Copiar varias listas

- **El botón «Copiar» copia la lista que estás viendo. Siempre.** Aunque otra lista vaya copiando, aunque otra esté en pausa: la tuya arranca en el acto, en su propio motor, a la vez que las demás. Antes no pasaba nada, o salía un cuadro preguntando «¿dónde pongo estos archivos?» que ya no existe.
- **Cada lista tiene su copia.** Ya no son «dos copias como mucho»: son tantas como listas tengas abiertas, cada una con sus archivos, su destino y su propio porcentaje. A partir de cuatro a la vez XoPy avisa de que el disco puede ir más lento, pero manda el usuario.
- **Pausar, Saltar y Detener actúan sobre la lista que miras**, no sobre «la que esté copiando». Puedes tener la lista A en pausa y la B copiando sin que los botones se confundan.
- **Si te cambias de lista mientras XoPy analiza las carpetas, sigue copiando la que pulsaste.** Antes, en ese hueco, podía acabar copiando la lista equivocada.
- **Menú nuevo en la columna TRABAJOS** (botón derecho sobre una lista): «Copiar esta lista ahora (a la vez que las demás)» y «Copiar cuando terminen las demás».

Velocidad y tiempo

- **El tiempo restante deja de dar saltos.** Se calcula con la velocidad de los últimos 30 segundos y se acerca poco a poco al valor nuevo, en vez de pasar de «2 minutos» a «1 hora» y volver.
- **Vuelve la velocidad en SSD y memorias USB.** La copia solo se limita a un archivo cada vez cuando el disco es de platos (disco duro mecánico), que es donde el multihilo estorba de verdad; en SSD se copia a la velocidad que dé el disco.

Ventana

- **La columna TRABAJOS, con tarjetas.** Cada lista ocupa una ficha con su nombre, origen, destino, estado y barra de progreso, al estilo de FlashCopy Pro, y la columna es más ancha para que quepa sin recortes.
- **Plegar y desplegar carpetas ya no recoloca nada.** El orden que pones a mano se respeta vuelta tras vuelta: al plegar, la carpeta aparece una sola vez en el sitio donde empieza su contenido, y al desplegar todo vuelve exactamente a como estaba.
- **El resaltado de rama marca solo lo que toca.** Con un archivo marcado se iluminan ese archivo y sus carpetas padre, y el trazo vertical une la carpeta con su hijo sin pintar media lista por medio. Con varias filas marcadas no se resalta ninguna rama.

Por debajo: la prueba automática de cada compilación (`--self-test-arreglos`) reproduce ahora estos nueve casos **sin frenar la copia** —1200 archivos por lista, dos listas a la vez, una tercera arrancada con otra en pausa— y mide el tiempo restante para comprobar que no se dispara.

## Novedades de la versión 2.6.7

**Los doce fallos de la 2.6.6, uno por uno.**

Ventana y lista

- **El icono vuelve a ser uno solo.** El de la 2.6.6 enseñaba dos hojas superpuestas y descentradas; ahora es una hoja única, centrada en el círculo, con el rayo bien ancho para que se lea también a 16 píxeles en la barra de tareas.
- **Se acabó el parpadeo al mostrar y esconder la lista**, y **la ventana conserva su ancho**: si la habías estirado, al volver a enseñar la lista sigue igual de ancha en vez de encogerse a la medida de fábrica.
- **El ancho de columna que arrastras se queda puesto.** Antes el reparto automático te lo pisaba al momento; ahora manda tu arrastre, se guarda y sigue ahí al abrir XoPy de nuevo. Para volver al reparto automático: menú de la lista → **«Restablecer anchos de columna»** (o F8).
- **La cabecera está del derecho**: arriba la ruta completa del archivo de **origen**, abajo la ruta completa del **destino** (archivo incluido, no solo la carpeta).
- **El orden que pones a mano ya no se pierde al replegar una carpeta** y volver a desplegarla.
- **Al marcar un archivo se resalta su rama entera**, con el codo y la línea de puntos en azul, aunque pasen por filas de otros archivos.

Copia

- **«Saltar» funciona también con la copia en pausa.** Pausas, saltas el archivo que se ha atascado, reanudas y la copia sigue con el siguiente; antes el botón no hacía nada hasta reanudar y a veces se saltaba el archivo equivocado.
- **Dos copias a la vez, en la misma ventana.** «Copiar a la vez que la copia en marcha» (**Mayús+F5**, menú *Transferencia*) arranca la lista que estás viendo en paralelo con la que ya iba, sin abrir otro XoPy. Cada copia se lleva **sus** archivos: antes la segunda copiaba un solo archivo, o los de la primera.
- **Arrastrar archivos sobre XoPy pregunta qué hacer** —añadir a la lista, copiar ya, nueva lista o copiar a la vez— en vez de decidir por su cuenta.

Área de notificación

- **Un icono por programa.** Con la ventana a la vista no se queda un segundo icono junto al reloj; aparece al minimizar a la bandeja y desaparece al volver. Si prefieres tenerlo siempre, hay una casilla nueva en **Preferencias**.

Y, por debajo: una prueba automática nueva (`--self-test-arreglos`) que reproduce estos doce fallos en cada compilación, para que no vuelvan.

## Novedades de la versión 2.6.6

**Los trece fallos de la 2.6.5, uno por uno.**

Ventana

- **Las dos barras, en el orden que toca:** arriba el **total** de la copia y debajo el **archivo concreto**, que además se ve mejor (antes el azul del archivo era tan oscuro que parecía que no avanzaba).
- **La línea «Total» lo dice todo**: archivos copiados y los que faltan, megas copiados y los que faltan, velocidad y tiempo restante, sin recortes aunque la ventana sea estrecha.
- **La vista reducida ya no se puede estirar hacia abajo**: es una banda de alto fijo, sin franja vacía debajo (y sin botón de maximizar, que hacía lo mismo de un clic).
- **Esconder la lista con la ventana maximizada ya no hace desaparecer XoPy.** La banda se queda en la pantalla en la que estaba, y si por lo que sea la ventana acabara fuera del escritorio, XoPy la trae de vuelta sola.
- **Ctrl+V abre siempre la ventana pequeña**, sin el parpadeo de verla primero grande y luego encogerse.
- **El botón «Historial» ya cabe entero.**
- **Preferencias deja de salir enmarcada en blanco**: el cuadro de pestañas pinta sus propios bordes y los huecos entre pestañas.
- **Fuera la barra blanca a la derecha de la lista** al desplazarse en horizontal: la cabecera se pinta hasta el borde pase lo que pase con las columnas.
- **En el árbol se resalta la ruta entera, línea de puntos incluida**: el trazo que une la carpeta con el archivo marcado va en azul aunque pase por encima de las filas de otros archivos.

Copia

- **Se acabaron los «Acceso denegado (error 5)» al reanudar.** Si el resto de una copia anterior (`.archivo.xopy-part`) no se deja tocar, XoPy lo tira y copia el archivo entero en vez de volver a estrellarse contra él una y otra vez; antes de escribir quita los atributos que estorban y, si hace falta, borra el destino.
- **Reanudar vuelve a ir rápido.** Un trozo pequeño ya no obliga a usar el motor lento: por debajo de 8 MB se copia el archivo entero con el motor nativo. Y la pausa se abre con un cerrojo de verdad, así que al reanudar los hilos arrancan en el acto en vez de esperar su turno de sondeo.
- **«Copiar a la vez» copia de verdad.** Antes los archivos acababan al final de la lista que ya estaba copiando; ahora se abre otra ventana de XoPy con su propia lista y las dos copias van en paralelo.

Explorador

- **Se acabaron los «aquÃ­» del menú del botón derecho**: la extensión se compila en UTF-8 y los acentos salen bien.

## Novedades de la versión 2.6.5

**Copiar rápido otra vez, y los avisos que faltaban.**

- **Se acabaron los tirones y la velocidad en bytes por segundo.** Cada archivo pedía a Windows un bloque de memoria de 4 MB (y otros dos para los flujos de lectura y escritura), así que copiar una carpeta con miles de archivos pequeños se pasaba el rato recogiendo basura: copiaba un poco, se paraba, copiaba un poco. Ahora el bloque se ajusta al tamaño del archivo y se reutiliza.
- **La verificación ya no apaga el motor rápido.** Con «verificar al copiar» activado, XoPy dejaba de usar la copia nativa de Windows y escribía cada archivo a mano en un temporal oculto (`.archivo.xopy-part`) que luego renombraba: el triple de trabajo de disco… y justo el temporal que el antivirus, la protección contra ransomware y OneDrive bloquean con «acceso denegado». Ahora copia rápido y verifica después, sobre el archivo ya colocado.
- **El registro de transferencias ya no abre y cierra el archivo en cada archivo copiado.** Se mantiene abierto y se vuelca una vez por segundo.
- **La ventana deja de parecer colgada.** Cuando la copia se para a preguntar algo, la cabecera lo dice («Esperando · contesta al aviso») en vez de enseñar el mismo archivo con «0 B/s» y «quedan 00:00». Y con la lista escondida ya no se repasan tres mil filas invisibles tres veces por segundo.
- **«Acceso denegado (error 5)» con datos, no con sospechas.** El aviso dice si el archivo ya existía en el destino y con qué atributos, si quedaba un resto de una copia anterior y si la carpeta la sincroniza OneDrive. El botón **«Permitir XoPy y reintentar»** aparece siempre que el fallo huela a protección de Windows, no solo cuando se puede leer el registro del sistema.
- **Pegar en la raíz de un disco («E:\») ya no da «Carpeta de destino no válida».** La barra final se comía la comilla de cierre y XoPy recibía la línea de comandos entera como si fuera la carpeta. Arreglado en la extensión del Explorador y, por si quedara instalada una versión anterior suya, XoPy también sabe deshacer el estropicio.
- **El menú del Explorador se actualiza de verdad.** El Explorador guarda en memoria la extensión antigua, así que seguía enseñando «Pegar  (XoPy)» después de actualizar. El instalador ofrece reiniciarlo (un parpadeo de la barra de tareas) y hay una opción nueva en **Herramientas → «Refrescar el menú del Explorador…»**.
- **Con la lista escondida ya no queda media pantalla vacía.** La vista reducida es una banda: si la ventana estaba maximizada, se deja de maximizar; y si la maximizas con la lista escondida, se enseña la lista.
- **La línea de puntos del árbol no se corta.** Al marcar un archivo, toda la guía —desde su carpeta hasta él, pasando por las subcarpetas— se pinta resaltada, también sobre la fila seleccionada.
- **Pegar con otra copia en marcha pregunta lo que hay que preguntar:** «añadir a esa lista (mismo destino)», «dejarlos en esta y esperar turno» o «copiar a la vez». Ya no empieza por «reanudar aquella».

## Novedades de la versión 2.6.4

**Los siete fallos de la 2.6.3, uno por uno.**

- **Se acabó el falso «Carpeta de destino no válida».** La ruta se limpia antes de juzgarla (comillas de «Copiar como ruta de acceso», espacios o puntos al final, barras repetidas, %VARIABLES%) y, si la carpeta ya existe, no se vuelve a crear. Cuando de verdad hay un problema, el aviso dice la ruta exacta y qué carácter sobra.
- **El icono del área de notificación es el PORCENTAJE de la copia.** Al terminar vuelve el icono de XoPy. Con varias copias a la vez, el icono lleva una chapita con cuántas son y el texto del ratón las enseña todas con su porcentaje; van desapareciendo según terminan.
- **Menú «Ordenar» limpio**: nueve opciones, ninguna repetida, y la primera es **«Archivos más grandes primero»**, que ordena archivo por archivo (no por carpetas) y es el orden en el que se copia de verdad, aunque los archivos estén dentro de carpetas.
- **Con la lista oculta no queda ninguna franja clara**, y la línea «Total» muestra **cuántos archivos van copiados de cuántos** — también en la ventana reducida.
- **«Acceso denegado (error 5)» explicado y resuelto.** XoPy comprueba si puede escribir en el destino ANTES de empezar, distingue si el problema está al leer el origen o al escribir en el destino y, cuando la causa es el **Acceso controlado a carpetas** de Seguridad de Windows (lo que bloquea el Escritorio y Documentos), ofrece permitir XoPy con un botón. También está en Herramientas → «Permitir XoPy en el acceso controlado a carpetas…».
- **En el Explorador queda solo «Pegar»**, con el icono de XoPy y sin «(XoPy)» entre paréntesis.
- **El informe se guarda donde quieras**: el cuadro de guardar empieza en una carpeta en la que de verdad se pueda escribir (se acabó el aviso de Windows «¿Desea guardar en Documents?»), y si falla, se explica por qué y se ofrece otra carpeta o la carpeta de XoPy. El archivo se escribe entero o no se escribe: nunca más un informe de 0 bytes.
- **Ningún botón vuelve a salir cortado**: todos se miden con el tamaño de letra real de Windows (125 %, 150 %…), igual que las franjas de la ventana.

## Novedades de la versión 2.6.3

**Los doce fallos que apareciste probando la 2.6.2, uno por uno.**

Ventana

- **XoPy abre SIEMPRE en vista reducida.** Era lo pedido desde el principio: se abre pequeño, con los datos justos, y se agranda solo si lo pides. Si ya tenías ajustes guardados, se cambian solos al actualizar.
- **Se acabó el hueco negro de la vista reducida**: la ventana mide exactamente lo que ocupan la barra, las dos barras de progreso y el pie.
- **Vuelven las DOS barras de progreso**: arriba la del archivo que se está copiando, abajo la del total, cada una con su rótulo.
- **Fuera el cuadradito blanco de la esquina superior derecha** de la lista y del historial: solo se reserva sitio para la barra de desplazamiento cuando esa barra existe de verdad.
- **Los botones del historial ya no salen cortados** y la columna «Destino» se ajusta sola al ancho de la ventana.
- **Las barras de desplazamiento de las opciones avanzadas ya no salen blancas.**
- **La lista deja de parpadear mientras copia**: se repintan solo las filas que cambian, no las dos mil.
- **Al marcar un archivo se resalta su ruta completa hasta la raíz**: la fila y todas sus carpetas padre se tiñen y llevan su banda azul, así se sigue con la vista de dónde sale.

Icono

- **Icono redondo de verdad**, recortado en círculo y con el fondo transparente: igual en el escritorio, en la barra de tareas y en el área de notificación, sin el cuadrado alrededor.

Copia

- **Mover dentro del mismo disco es INSTANTÁNEO.** Antes se copiaban los 3 GB, se comprobaban y luego se borraba el original; ahora se renombra, que es lo que hace Windows. De paso desaparecen los cientos de errores que salían al mover una carpeta grande de un sitio a otro del mismo disco.
- **Segunda copia sobre archivos que ya están**: los atributos que bloquean (solo lectura, oculto, de sistema) se quitan ANTES de copiar, no después de fallar.

Registro

- **Botón «Guardar informe para enviar…»** en la pestaña Registro: crea un único archivo de texto con la versión, Windows, los discos, los ajustes, los archivos que han fallado, las últimas transferencias y el registro técnico. Es el archivo que hay que adjuntar cuando algo falle.
- **Cada error se apunta con su código de Windows**, el tamaño del origen y los atributos del destino, y el registro ya no se borra solo a los 2 MB (ahora 8 MB y guarda la vuelta anterior).

Explorador de Windows

- **Copiar y mover arrastrando.** XoPy se registra como manejador de arrastrar y soltar: al soltar archivos sobre una carpeta aparecen «Copiar aquí con XoPy» y «Mover aquí con XoPy», y si XoPy es el copiador predeterminado esa es la acción que se hace al soltar con el botón izquierdo. Con miles de archivos la lista viaja en un archivo temporal, así que no hay límite de longitud de la línea de comandos.

## Novedades de la versión 2.6.2

**Repaso a fondo de los fallos que se arrastraban de versiones anteriores.**

Ventana e interfaz

- **La X minimiza al área de notificación** (junto al reloj) en vez de cerrar el programa, y el ajuste viene activado de fábrica. Para salir de verdad: menú «Archivo → Salir» o el icono de la bandeja.
- **XoPy ya no abre maximizado** y recuerda el tamaño que tenía, siempre dentro de la pantalla.
- **Se acabó el hueco vacío** debajo de la lista: la cabecera y el pie se ajustan al contenido real, y en vista compacta el pie desaparece entero.
- **Una sola barra de progreso**, la del total. Antes había dos (una encima de otra) y no se entendía cuál era cuál.
- **Los botones de los cuadros de diálogo son todos iguales**, sin colores ni resaltes: ninguna opción «tira» del ratón.
- **El cuadro «Añadir archivos a la copia» es pequeño**, del tamaño justo de lo que enseña.
- **La ruta del archivo marcado se ve de un vistazo**: la fila seleccionada lleva una banda azul y toda su rama se marca con una línea de puntos hasta la raíz. Al reordenar la lista ya no se pierde de vista de dónde sale cada archivo.

Copia

- **Segunda copia sobre la misma carpeta: se acabaron los «Acceso denegado (error 5)» en cadena.** Al sobrescribir se quitan también los atributos **oculto** y **de sistema**, no solo el de solo lectura; es lo que hacía fallar cientos de archivos seguidos en carpetas de juegos y programas.
- **Reintentos con cabeza.** Solo se reintenta lo que puede arreglarse esperando (archivo en uso por otro programa, corte de red). Con «acceso denegado», «no existe» o «ruta no encontrada» no se insiste cuatro veces por archivo: antes eso convertía la segunda copia en una tortura de varios minutos para acabar fallando igual.
- **«Hacer lo mismo con el resto»** en el cuadro de error: una respuesta vale para todos los archivos que fallen después. Con doscientos archivos rotos, contestar doscientas veces no es una opción.

Explorador de Windows

- **«Pegar» del menú contextual vuelve a ser el de XoPy.** La extensión tenía una comprobación mal escrita que la invalidaba siempre, así que la entrada no llegaba a aparecer nunca y pegaba Windows. Además, con XoPy puesto como gestor de copias predeterminado, **el «Pegar» del sistema se sustituye por el de XoPy** en el menú.

Icono

- **Icono nuevo**, en la línea del de FlashCopyPro: anillo azul, fondo oscuro y el rayo sobre las dos hojas, con el azul y los tonos oscuros del propio programa.

## Novedades de la versión 2.5.9

**Arreglo crítico: el equipo podía quedarse «pensando» y no abrir nada** (ni XoPy, ni el instalador, ni ningún otro programa).

- **Causa**: desde la 2.5.7, el interceptor de Ctrl+V leía el portapapeles **dentro del gancho global de teclado**. Esa rutina la ejecuta Windows dentro de la cola de entrada del sistema, y hablar con el portapapeles desde ahí puede bloquearse esperando al Explorador… que a su vez espera a que el gancho termine. Interbloqueo: teclado y ratón se quedan «pensando» y los dobles clic no llegan a procesarse.
- **Arreglo**: el gancho ahora no hace absolutamente nada lento — solo encola el trabajo y devuelve el control. La lectura del portapapeles vuelve a hacerse en el hilo propio de XoPy.
- **La extensión del menú contextual ya no muestra ningún cuadro de diálogo**: se ejecuta dentro del Explorador y un aviso modal puede dejar el escritorio bloqueado.
- **Fusible automático**: si XoPy no cierra limpiamente con el interceptor puesto dos veces seguidas, la siguiente vez arranca sin él y lo dice. Se reactiva desde Preferencias.
- **Modo seguro**: `XoPy.exe --safe` abre solo la ventana, sin integración con el Explorador ni interceptor.
- **Script de rescate** `RESCATAR-XoPy.bat` (adjunto en la release): cierra XoPy, quita la extensión del menú y el arranque automático y reinicia el Explorador. Funciona aunque el escritorio no responda, lanzándolo desde el Administrador de tareas.

**Prueba nueva en cada compilación**: con el interceptor activo se pulsa Ctrl+V varias veces y se exige que XoPy, el Bloc de notas y la apertura de otras aplicaciones **sigan respondiendo**. Si el sistema se atasca, no se publica la versión.

### Si el ejecutable no llega ni a arrancar

Algunos equipos no ejecutan el formato de **archivo único** (se descomprime en una carpeta temporal al abrirlo, y si el antivirus o el sistema lo impiden no aparece ni el proceso). Por eso cada versión publica ahora:

- `XoPy-portable-carpeta-win-x64.zip` — la misma aplicación **en carpeta**, sin archivo único ni compresión: se descomprime y se abre `XoPy.exe`. Es la opción más compatible.
- `SHA256.txt` — huellas de los tres archivos, para comprobar que la descarga no se ha corrompido.
- `DIAGNOSTICO-XoPy.bat` — genera un informe en el Escritorio con lo que impide arrancar (bloqueo por descarga de Internet, detecciones de Windows Defender, errores del sistema y registro de arranque).
- `RESCATAR-XoPy.bat` — deja el equipo limpio de la integración si algo se atasca.

El ejecutable único también se genera **sin compresión**, que es lo que más desconfianza genera en los antivirus y una causa frecuente de que un programa «no abra» sin dar ningún error.

## Novedades de la versión 2.5.8

**Arreglo urgente: la 2.5.7 podía quedarse sin abrir.** Tres fallos encadenados, los tres corregidos:

- **Al abrir XoPy estando ya en la bandeja, la ventana se mostraba y volvía a esconderse sola.** La lógica de «arrancar en el área de notificación» también se ejecutaba al activar la aplicación, así que el usuario hacía doble clic y no aparecía nada. Ahora esa decisión se toma **una sola vez, al arrancar**; cualquier activación termina siempre con la ventana a la vista.
- **El aviso entre instancias se daba por bueno sin confirmación.** Bastaba con que el mensaje se entregara: si la instancia abierta estaba bloqueada, el proceso nuevo se cerraba creyendo que todo había ido bien. Ahora la instancia abierta **contesta solo cuando la ventana ha atendido la orden**.
- **Una instancia colgada dejaba a XoPy sin poder abrirse nunca más.** Si nadie contestaba, el proceso nuevo se cerraba en silencio. Ahora **abre su propia ventana**: antes una ventana de más que ninguna.

Además:

- **Abrir XoPy a mano muestra siempre la ventana.** La casilla «arrancar minimizado» solo se aplica al inicio con Windows, y su texto ahora lo dice.
- **Si el icono de la bandeja no llega a aparecer, la ventana se queda visible**, para que XoPy no pueda quedar en marcha sin nada a la vista.

**Para que no vuelva a pasar, la compilación ahora ejecuta la aplicación y exige que abra**, en siete situaciones: doble clic; con «arrancar minimizado» guardado; con `--tray` (debe quedarse en la bandeja); abriéndolo otra vez estando en la bandeja; con el bloqueo de instancia ocupado por un proceso que no responde; al actualizar sobre ajustes, historial y cola de una versión anterior; y con los datos de configuración corruptos. La **prueba del instalador deja de ser manual** y se ejecuta en cada compilación: instala en silencio, abre la aplicación instalada, exige ventana visible y desinstala. Si algo de esto falla, **no se publica la versión**.

## Novedades de la versión 2.5.7

- **El instalador ya no cierra el Explorador ni pide reiniciar**: nunca se mata `explorer.exe`, no se relanza una ventana nueva al terminar ni al desinstalar, y se acabó el diálogo «Seleccione acción» (Reintentar / Ignorar). Si la DLL sigue en uso, se sustituye al reiniciar más adelante, sin interrumpir la instalación. El refresco del menú contextual se hace notificando al shell (`SHChangeNotify`), no abriendo el Explorador.
- **Cortar + Ctrl+V funciona**: el efecto «cortar» del portapapeles se lee al interceptar el pegado (antes se leía después y en otro hilo, así que la copia se hacía como copia o no se hacía). Se aceptan las dos formas en que Windows entrega «Preferred DropEffect» (`MemoryStream` y `byte[]`), sin consumir el flujo. El pegado espera a que la lista esté preparada antes de arrancar el motor, y al terminar el movimiento se vacía el portapapeles.
- **«Pegar con XoPy» del menú contextual ya no falla en silencio**: se reconoce el argumento `--replace` que envía la extensión (antes se ignoraba) y, si algo no puede ejecutarse, sale un aviso en vez de no pasar nada.
- **«Enviar a» vuelve a existir**: el arranque lo creaba y lo borraba a la vez (y además quitaba la aprobación de la extensión). Ahora se crea y se conserva, el menú contextual lista también los destinos recientes del historial y «Enviar a» mantiene la estructura de subcarpetas al enviar.
- **Al añadir archivos se pregunta siempre**: «Abrir en una lista nueva» (opción marcada por defecto) o «Añadir a la lista actual». Solo se salta la pregunta si la lista activa está vacía. Antes, con una sola lista, los archivos se apilaban al final sin avisar.
- **Recopiar tras borrar el destino**: si el archivo ya no está en el destino, se vuelve a copiar. El mensaje «ya está copiado» solo sale cuando de verdad sigue estando ahí, y si el origen desapareció se explica con su motivo.
- **Al empezar una copia la ventana pasa sola a su versión reducida**, y si estaba en la bandeja aparece para que se vea el progreso.
- **Cerrar deja de reabrir**: el arranque en la bandeja (`--tray` / «arrancar minimizado») no muestra la ventana ni un instante ni lanza el globo de aviso.
- **Sin saltos en la lista**: al mover, borrar o reordenar se conserva la posición del desplazamiento (antes volvía al principio de la lista).
- **Interfaz sin duplicados** (captura 18): el total de archivos y el tamaño están una sola vez, en la barra de progreso del pie con su resumen; la cabecera de la lista solo cuenta elementos; la cabecera «Copiando» muestra el avance y el tiempo restante, y «Destino» la ruta real de la carpeta en curso.
- **Ventana estable al redimensionar**: los recálculos de columnas y de alto se agrupan (90 ms) en lugar de ejecutarse en cada píxel, que es lo que hacía que la ventana «se volviera loca».
- **Auto-pruebas ampliadas**: `--self-test-repeat` comprueba ahora también «borrar el destino y volver a copiar» (que no aparezca «ya está copiado») y la detección del efecto cortar del portapapeles.

## Novedades de la versión 2.5.6

- **Seguridad al mover (lo más importante de esta versión)**: el original **solo** se borra si la copia de destino existe, tiene el mismo tamaño y el mismo contenido: byte a byte hasta 16 MB y por hash (SHA-256 u otro elegido) por encima de 16 MB. Si no se puede confirmar, el original se queda y se avisa. Mover a la **misma carpeta** está bloqueado. Las carpetas de origen **nunca** se borran si dentro queda algún archivo o si hubo cualquier error. Antes de mover se guarda `%LOCALAPPDATA%\XoPy\mover-FECHA.txt` con todas las rutas `origen -> destino`, para poder recuperar nada más fallar. Ver `docs/RECUPERAR-ARCHIVOS.md`.
- **«Error» al 0 % en toda la lista** (el fallo de la captura): al volver a pulsar Copiar sobre una lista ya copiada, o después de mover, se volvía a procesar todo y cada archivo acababa en Error porque su origen ya no existía. Ahora lo completado no se reintenta, lo que ya no está en disco se explica con su motivo («El archivo de origen ya no existe…») y las carpetas de otras listas ya no se cuelan en la selección.
- **Mover dentro de la lista**: las flechas ↑/↓ y quitar/vaciar ya no se deshabilitan con una transferencia en curso, así que reordenar funciona siempre (el motor trabaja con su propia copia y la ruta de destino no cambia).
- **Ya no se reabre la ventana**: cerrar con la X cierra de verdad (solo se queda en la bandeja si se marca «Minimizar al cerrar»). «Cerrar al terminar» viene desactivado y, si se activa, deja la ventana visible.
- **Arranque contraído**: la ventana abre en modo reducido y no se vuelve a agrandar al aplicar la posición guardada. Se conserva la posición, no el tamaño de la sesión anterior.
- **Historial de listas ocultable y mostrable** con un botón « en la cabecera de trabajos, con la entrada del menú Ver y con la casilla de Preferencias. El estado se guarda.
- **Multihilo inconfundible**: activado, el botón se pinta con el color de acento y el rayo en blanco; desactivado queda apagado.
- **Porcentaje del icono de la barra de tareas**: se dibuja solo el número, ocupando todo el icono, en lugar de número y «%» diminutos que a 16 px no se leían.
- **Desinstalación sin restos**: el desinstalador cierra XoPy, desregistra la extensión «Pegar», borra `%LOCALAPPDATA%\XoPy` (ajustes, historial, cola y registro) y las claves del registro. El CI comprueba que no queda exe, carpeta, CLSID, menú ni autoarranque.
- **Diagnóstico de errores**: al seleccionar una fila en Error se muestra el motivo completo en la barra de estado (antes solo en el tooltip).
- **Rutas largas**: soporte explícito de rutas de más de 260 caracteres (una de las causas de Error más comunes en los copiadores de Windows).
- **Preferencias**: la casilla «Mostrar la barra de menús superior» existía pero no se mostraba en ninguna página; ahora está, junto a la del historial.
- **Salvaguarda del desinstalador**: si la carpeta de la aplicación no es la de XoPy o está dentro de Escritorio, Documentos, Descargas, Juegos, Series, Música, Imágenes o Vídeos, **no se borra nada**. Para dejar `{app}` vacía, la DLL y el desinstalador bloqueados se mueven a `%TEMP%` antes de borrar.

## Novedades de la versión 2.5.5

- **Instalador**: ya no aparece «DeleteFile falló; código 5». El instalador cierra XoPy, desregistra la extensión, libera la DLL del Explorador (reiniciándolo solo si sigue bloqueada, con reintentos) y, si aun así no puede, la sustituye al reiniciar en vez de abortar.
- **Opciones avanzadas**: ya no da «No se puede agregar 'Button' a 'TabControl'». El botón «← Volver» va donde corresponde.
- **Pegar en el escritorio**: el destino es el escritorio, no la carpeta de origen. Antes salía «origen y destino son el mismo archivo» y usaba la carpeta de copia como destino.
- **Pegar sobre el mismo archivo**: crea una copia con otro nombre (`archivo (1).txt`), sin preguntar y sin tocar el original, como Windows. Antes abría un diálogo por archivo.
- **Multihilo con un solo botón** (icono de rayo): activa o desactiva. El número de hilos se ajusta en Preferencias → Transferencia.
- **Barra de menús oculta** por defecto (opcional en Preferencias): ocupaba una fila entera y todo estaba ya en la barra de iconos.
- **Sin «Eliminar del disco»**: XoPy copia y mueve; para borrar está el Explorador. (La lista se puede vaciar, que no borra archivos.)
- **Barra de progreso visible**: general y de destino, de 16 px y con relleno claro, también en la vista reducida.
- **Resumen sin duplicados**: se quitaron las filas «Origen»/«Destino» repetidas y el «Filtro · Todos los archivos», que no hacía nada.
- **Guarda tamaño y posición** de la ventana (antes se recortaba a 1080×660) y conserva el maximizado.
- **Lista con la ruta completa**: al arrastrar una carpeta se añade cada archivo con su raíz y subcarpetas, y se reordena sin perder la ruta.

## Novedades de la versión 2.5.4

- **Instalador arreglado**: ya no falla con «DeleteFile falló; código 5». Antes de copiar archivos se desregistra la extensión y se libera la DLL del Explorador (reiniciándolo solo si sigue bloqueada), y XoPy se cierra solo durante la instalación.
- **«Pegar» en todos los contextos**: fondo de carpeta, sobre una carpeta **y escritorio**. Antes solo estaba en el fondo de carpeta, por eso al pegar en el escritorio seguía copiando Windows. El registro se completa siempre y se avisa al shell.
- **Lista plana**: una fila por archivo, venga de la carpeta que venga, siempre con su **ruta completa (raíz incluida)**. Se reordena archivo a archivo con los botones ↑/↓ y la ruta de destino no cambia.
- **Reordenar con los botones funciona de verdad**: antes solo se intercambiaban archivos de la misma carpeta y casi siempre respondía «ya está en el extremo».
- **Icono de la bandeja → ventana al frente**: se usa `AttachThreadInput`, que sí funciona aunque el clic lo haya recibido el área de notificación.
- **Una sola ventana**: una segunda instancia ya no abre otra ventana; se reenvía a la que está abierta y, si no responde, se sale.
- **Maximizado se conserva** al reabrir desde la bandeja.
- **Cerrar con la X deja XoPy en la bandeja** mientras sustituye al copiador, avisando la primera vez (para cerrarlo del todo: icono → Salir).
- **Pruebas automáticas**: copia real de 200 MB (81,6 MB/s con hash correcto) y 300 archivos (81 archivos/s), reordenación entre raíces distintas, botones ↑/↓ reales y edición de la lista.

## Novedades de la versión 2.5.3

- **Integración real con el Explorador**: la DLL registra ahora su servidor COM (`DllRegisterServer`/`DllUnregisterServer`), de modo que «Pegar» sustituye de verdad al copiador de Windows.
- **Modo de ventana**: «Al abrir» → reducida (por defecto), completa o automático; la ventana recuerda el tamaño elegido y se puede redimensionar.
- **Icono de bandeja**: al pulsarlo, la ventana siempre aparece delante y restaurada.
- **Un solo engranaje**: el menú «⋯» duplicaba «Preferencias» y se ha retirado.
- **Pausar / Reanudar / Detener** siempre visibles, también en vista reducida.
- **Renombrar y reordenar** mientras la copia sigue en marcha, sin tocar la ruta de destino.
- **Ruta completa** en la columna Nombre, con la carpeta atenuada.

## Novedades de la versión 2.5.2

- **La integración con Windows sustituye de verdad el copiador**: el instalador registra la
  extensión «Pegar» y XoPy ya no la borra al arrancar (antes se eliminaba la clave y por eso
  Ctrl+V seguía siendo el de Windows).
- **Al terminar una copia la ventana se cierra, pero XoPy sigue funcionando** en la bandeja
  para las próximas copias (antes se cerraba la aplicación entera).
- **Vista reducida**: la ventana se ajusta a su contenido en vez de recortarse y
  los botones de pausar, reanudar y detener siguen visibles.
- **Sin destino heredado**: la carpeta de destino ya no se rellena sola al arrancar.
- **Menú de los tres puntos**: solo «Preferencias…»; se quitó el selector «Lista de copia».
- **Sin espacio en el destino**: se puede continuar, copiar solo lo que quepa o cancelar.
- **Lista editable**: renombrar cualquier elemento con F2 o desde el menú contextual.
- **Pausa y reanudación rápidas**: al reanudar ya no se arrastra el tiempo en pausa en el
  cálculo del límite de velocidad («copiaba superlento»).
- **Porcentaje de la barra de tareas** dibujado a 64 px: el número se lee bien con escalado.
- **Instalador**: copia y registra `XoPyShell.dll` (sin ella el comando «Pegar» no existía).

## Novedades de la versión 2.5.1

- **Preferencias en una sola pantalla**: dos columnas, con las secciones
  *Integración con el Explorador*, *Cola*, *Ventana*, *Al finalizar* y *Comportamiento*, y los
  botones **Guardar/Cancelar** abajo a la derecha. Todo el texto está en español.
- **La ventana abre con la lista visible** a 940×600 (antes arrancaba recortada) y la columna
  de archivos se reparte al ancho real, sin franjas claras.
- **Reordenar mientras copia**: se puede mover, arrastrar entre subcarpetas y ordenar la cola
  (incluido el orden global por tamaño) con la transferencia en marcha o en pausa.
- **El destino nunca viene prefijado**: al añadir archivos se pregunta siempre la carpeta.
- **Varios destinos a la vez** (`--to2`): un fallo en un destino ya no cancela los demás, y
  `--exit` espera a que terminen todos antes de cerrar.
- **Comprobaciones automáticas en CI**: el workflow *UI preview* ejecuta copia, conflicto,
  verificación, movimiento, Robocopy, jerarquía con varios destinos, reanudación y una prueba
  de la cola (`--self-test-queue`), y regenera las capturas de esta página.

## Novedades de la versión 2.4.0

- **Pegado con teclado en el Explorador**: `Ctrl+V` se intercepta cuando el portapapeles contiene archivos y se usa XoPy; si venías de «Cortar», se mueven y se eliminan del origen. Se puede desactivar en Preferencias → Integración.
- **Ya no aparece en «Enviar a»**: el pegado con teclado es la forma de usarlo.
- **Motor elegible**: Nativo (CopyFileEx), **Robocopy** o Administrado, en Preferencias → Transferencia.
- **Mover borra siempre el origen**, incluidos los archivos y las carpetas que quedan vacías.
- **Tiempo estimado** en la barra de título, en el encabezado y en el pie.
- **En pausa la velocidad es 0 B/s**.
- **Porcentaje más grande** en el icono de la bandeja y en el botón de la barra de tareas, con barra de progreso propia.
- **Clic izquierdo en el icono de la bandeja abre la ventana**.
- **Nueva copia con otra en curso**: XoPy pregunta si añadirla a la actual o abrir otra ventana.
- **Columna de trabajos plegable**, orden por origen/destino/tamaño/tipo/nombre/estado y reinicio como administrador.

