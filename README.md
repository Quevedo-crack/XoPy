# XoPy

![Interfaz de XoPy](docs/xopy-preview.png)

XoPy es un gestor de copias gratuito y sin versiones de pago para **Windows 10/11 de 64 bits**, con una interfaz compacta y las opciones que se usan a diario,
pero sin pagos, sin límites de prueba y sin funciones bloqueadas.

**Versión actual: 3.2.5** · [Notas de la versión](https://github.com/Quevedo-crack/XoPy/releases) · [Todas las versiones](https://github.com/Quevedo-crack/XoPy/releases)

## Descargar el instalador

**[XoPy-Setup-win-x64.exe](https://github.com/Quevedo-crack/XoPy/releases/download/v3.2.5/XoPy-Setup-win-x64.exe)**

También está disponible la versión portable (un único `.exe`, sin instalar):
<https://github.com/Quevedo-crack/XoPy/releases/download/v3.2.5/XoPy.exe>

El instalador es autocontenido: no hace falta tener .NET instalado. Está compilado para
Windows x64 y funciona en Windows 11 (AMD Ryzen, Intel, etc.) sin requisitos adicionales.

Preferencias e integración con el Explorador:

![Preferencias de XoPy](docs/xopy-options.png)

Así se ve una verificación correcta (SHA-256 comparado con el original):

![Verificación en XoPy](docs/xopy-verify.png)

Y el historial, que se puede editar sin tocar los archivos:

![Historial de XoPy](docs/xopy-history.png)

## Automatización y línea de comandos

XoPy acepta órdenes para usarlo desde scripts o desde el Explorador:

```
XoPy.exe --copy  --to "D:\Copias" "C:\Datos\informe.pdf"
XoPy.exe --move  --to "D:\Copias" "C:\Datos\carpeta"
XoPy.exe --test  --to "D:\Copias" "C:\Datos\informe.pdf"
XoPy.exe --copy  --overwrite --verify --algo sha256 --to "D:\Copias" "C:\Datos\informe.pdf"
XoPy.exe --paste --to "D:\Copias"
XoPy.exe --copy --engine robocopy --to "D:\Copias" "C:\Datos\carpeta"
XoPy.exe --multi --copy --to "D:\Copias" "C:\Datos\informe.pdf"
```

- `--overwrite`, `--skip`, `--rename` fuerzan la política de conflictos de esa ejecución.
- `--verify` y `--algo crc32|md5|sha1|sha256|sha512` activan la verificación al copiar.
- `--to2 "E:\Espejo"` añade un segundo destino (se puede repetir) y `--checksums` genera el archivo
  de checksums al terminar.
- `--engine native|robocopy|managed` elige el motor de copia solo para esa ejecución.
- `--multi` abre una ventana nueva de XoPy (permite dos copias a la vez).
- `--locked` activa «Saltar permisos» (lee archivos bloqueados o sin acceso con privilegios de copia de seguridad; va desactivado por defecto), `--no-resume` desactiva la reanudación y
  `--secure N` sobrescribe N veces antes de borrar.
- `--ask-destination` abre el selector de carpeta antes de empezar (es lo que hace «Copiar a… con XoPy»).

## Cómo funciona

- **Una sola instancia en segundo plano.** XoPy trabaja con un proceso elevado (con privilegios de
  administrador) que se queda en segundo plano. Las demás veces, la orden llega a ese proceso por una
  tubería interna: un acceso directo, el menú contextual, «Enviar a», Ctrl+V o el menú Inicio no piden
  UAC cada vez. Si el proceso en segundo plano no está en marcha, XoPy lo arranca con su tarea
  programada `XoPyInicio` (sin UAC). Solo si nada de eso funciona se pide UAC una vez.
- **Bandeja.** El icono de la bandeja tiene «Abrir XoPy», «Reiniciar XoPy en segundo plano» y
  «Cerrar XoPy». Si el proceso en segundo plano no responde, se puede reiniciar a mano desde ahí.
- **Arranque con Windows.** En la copia instalada, «Inicio automático» decide si XoPy arranca al iniciar
  sesión, en la bandeja, mediante la tarea `XoPyInicio` (sin UAC). La copia portable tiene su propia opción,
  «Iniciar XoPy al encender el equipo», **desactivada de fábrica**: al desactivarla se borran por completo su
  entrada de inicio, su aprobación de «Inicio» de Windows y cualquier entrada obsoleta. Si hay una copia
  instalada en el equipo, la portable no añade otra entrada, así no aparecen dos XoPy en «Inicio».
- **Listas.** Cada lista tiene sus elementos, cada uno con su destino y su acción (copiar, cortar o
  mover). Un elemento añadido a una lista en marcha entra en la carpeta de esa lista; el destino que
  se muestra es el que se escribe en disco. Si el mismo archivo o carpeta ya está en la lista con el
  mismo destino, XoPy avisa y pregunta antes de añadirlo otra vez.
- **Conflictos.** Si el destino ya tiene un archivo con el mismo nombre, puedes elegir: preguntar,
  sobrescribir, omitir, renombrar, sobrescribir solo si es más antiguo o solo si es más pequeño.
- **Enlaces y uniones.** Al encontrar un enlace simbólico, una unión o un archivo de la nube dentro
  de una carpeta, XoPy pregunta si lo saltas, lo sigues o cancelas la carpeta. Si lo sigues, cada
  carpeta real se recorre una sola vez.
- **Copia y pausa.** Los archivos a medio copiar se escriben en un temporal junto al destino, y el
  destino anterior no se toca hasta que la copia nueva está completa. **Pausar** no borra nada: la
  copia espera y sigue al reanudar. **Cancelar** depende del motor: el nativo (el predeterminado)
  borra el temporal de ese archivo; el administrado conserva su `.xopy-part` para reanudar después.
  Al reanudar, la copia continúa desde ese punto solo si el origen sigue siendo el mismo (XoPy guarda
  su tamaño y fecha en `.xopy-part.id`), y **una copia reanudada siempre se compara por hash completo**
  antes de dar el archivo por bueno, tenga o no activada la verificación. Si no coincide, se descarta
  y el archivo se copia entero.
- **Motores.** Nativo (`CopyFileExW` de Windows), administrado (lectura y escritura propias con
  búfer configurable) y Robocopy. Se elige en Opciones.
- **Verificación.** Opcional, con CRC32, MD5, SHA-1, SHA-256 o SHA-512. En una operación de mover,
  el original solo se borra cuando la copia está confirmada: los archivos de hasta 16 MB se comparan
  byte a byte, y los mayores comparando su hash con el de un archivo leído de nuevo.
- **Unidades de red con XoPy elevado.** Las unidades asignadas (Z:, Y:…) se envían a la instancia
  elevada como su ruta de red (`\\\\servidor\\recurso`), que sí es visible para ella.
- **Datos.** La configuración (`settings.json`), el historial (`history.json`) y los informes se
  guardan en `%LOCALAPPDATA%\XoPy`.
- **Desinstalación.** El desinstalador pregunta antes de cerrar XoPy si está abierto. Si dices que
  no, se cancela la desinstalación. Las copias interrumpidas se reanudan después desde su último trozo.

## Funciones

- **Copia, mueve, elimina y verifica** archivos o carpetas completas (con subcarpetas).
- **Motor nativo de Windows** (`CopyFileExW` + `CopyProgressRoutine`): la copia la hace el propio
  sistema, con pausa, saltar archivo y límite de velocidad, y sin dobles lecturas. Si algo falla,
  XoPy reintenta con la copia administrada y con permisos de copia de seguridad.
- **Cola jerárquica**: al añadir una carpeta se ve la carpeta y dentro cada archivo, con sus
  subcarpetas. Puedes expandirla o contraerla, **ordenar** por nombre, tamaño, **fecha de
  modificación**, carpeta de destino o ruta de origen (menú Cola, menú del botón derecho o el
  botón ⇅) y **quitar** elementos de la cola antes de transferir.
- **Orden libre, sin ataduras**: cualquier archivo se puede llevar a cualquier sitio de la lista
  —arrastrándolo, con ↑/↓, con Alt+↑/Alt+↓ o con «Llevar al principio / al final» (Alt+Inicio y
  Alt+Fin)—, aunque salga de otra carpeta. Si un archivo de «Carpeta 2» se cuela entre los de
  «Carpeta 1», la lista enseña *Carpeta 1 → sus archivos → Carpeta 2 → ese archivo → Carpeta 1 →
  lo que quedaba → Carpeta 2 → el resto*, repitiendo la cabecera (marcada «(sigue)») y las
  subcarpetas que hagan falta. **Reordenar solo cambia el orden en que se copia**: ni la carpeta
  de origen ni la de destino de un archivo cambian nunca. Y lo que se ve es lo que se copia: el
  motor sigue ese mismo orden.
- **Ruta completa a la vista**: cada elemento de la lista enseña de qué carpeta del disco sale. Si
  no cabe, se recorta por el medio (`C:\Users\…\foto.jpg`) y el nombre del archivo siempre se lee.
  Se puede apagar en Preferencias o con el menú del botón derecho de la lista.
- **La lista se puede ocultar**: el botón «Ocultar lista» de la barra (o F9) deja solo los botones,
  el progreso y el pie. El mismo botón, encendido en azul y con el texto «Mostrar lista», es el
  camino de vuelta: ocultar algo nunca deja la ventana sin forma de recuperarlo.
- **Multihilo con un clic**: el botón «Multihilo · N» de la barra se enciende en azul cuando está
  activado y el cambio se aplica al instante, incluso con una copia en marcha.
- **Pegar empieza solo**: `Ctrl+V` y la opción «Pegar» del menú del Explorador arrancan la copia
  directamente con lo que haya en el portapapeles, sin cuadros por el medio. Si ya hay una lista
  empezada con otro destino, se abre una lista nueva para no mezclarlos.
- **La estructura se conserva**: copiar `C:\Fotos` crea `Destino\Fotos\sub\archivo.jpg`, nunca
  archivos sueltos en la raíz del destino. Las carpetas vacías también se crean.
- **Varios destinos por tarea**: cada archivo se copia a la vez en el destino principal y en los
  destinos adicionales configurados en Opciones.
- **Archivos con permisos restrictivos**: se leen con `SeBackupPrivilege`, que salta las listas de
  control de acceso. **No** sirve para archivos abiertos por otro programa: para esos haría falta
  una copia en sombra (VSS), que XoPy todavía no usa. Si un archivo está en uso, la copia falla y se
  avisa; se puede reintentar más tarde.
- **Reanudar**: si una copia se interrumpe, el siguiente intento continúa desde el byte donde se
  quedó el archivo `.xopy-part`. Solo se continúa un trozo que XoPy escribió desde **el mismo
  origen** (tamaño y fecha guardados en `.xopy-part.id`); si el origen cambió, el trozo se descarta
  y el archivo se copia entero. La cola se guarda sola al cerrar y se puede reabrir desde
  Archivo → «Abrir la última cola y reanudar».
- **Checksums y sonido al terminar**: genera archivos `.sfv/.md5/.sha1/.sha256/.sha512`, avisa con un
  sonido al terminar (Opciones → «Reproducir un sonido al terminar», con el del sistema o un .wav propio)
  y permite el borrado seguro con 1–7 pasadas.
- **Informes HTML y CSV** de la transferencia en curso y del historial.
- **Ajustes por defecto para equipos modernos** (4 transferencias simultáneas y búfer de 4 MB,
  pensados para un Ryzen 7 con 24 GB de RAM y NVMe). Todo se puede cambiar en Opciones.
- **Pausar, reanudar, saltar el archivo actual y detener** en cualquier momento. Los archivos a medio
  copiar se escriben en un temporal junto al destino. **Al pausar, el temporal se conserva**. **Al
  cancelar**, el motor nativo (predeterminado) borra el temporal de ese archivo, y el administrado
  conserva su `.xopy-part` para reanudar después. El destino anterior no se toca hasta que la copia
  nueva está completa, salvo en «Reemplazar sin espacio para los dos» (ver más abajo). Si la carpeta no permite crear el temporal (permisos, rutas largas o protección
  contra ransomware), XoPy usa otro temporal y lo anota en el registro; no se pierde el archivo.
- **Verificación real**: CRC32, MD5, SHA-1, SHA-256 y SHA-512, comparando origen y destino.
- **Límite de velocidad**, tamaño de búfer y transferencias simultáneas configurables.
- **Resolución de conflictos**: preguntar, sobrescribir, omitir, cambiar nombre, sobrescribir si
  es más antiguo o si es más pequeño.
- **Gestión de errores**: reintentos automáticos, omitir el archivo o detener la transferencia.
- **Conservar fechas** y atributos, y opción de enviar a la **Papelera de reciclaje**.
- **Favoritos**, historial de transferencias con exportación a CSV/HTML y sonido al terminar.
- **Historial editable**: borra una entrada o todo el historial desde el propio diálogo; solo se
  quita el registro, nunca el archivo copiado.
- **Quitar de la lista ≠ borrar**: `Supr` o el botón de la papelera quitan el elemento de la cola
  y no tocan el archivo original. Para borrar de verdad está «Eliminar» y el menú «Eliminar del disco…».
- **Pestañas Lista de archivos / Destino / Opciones / Estado / Registro**, encabezado «Copiando /
  Destino» con porcentaje por archivo, gráfica de velocidad y tabla de categorías (Correctos,
  Verificados, Fallidos, Total). Sin parpadeo: doble búfer y actualizaciones incrementales.
- **Icono de bandeja con el porcentaje** de la copia.
- **Registro técnico** en `%LOCALAPPDATA%\XoPy\transfer.log` para diagnosticar cualquier error.
- **Acciones al terminar**: apagar el equipo, cerrar XoPy o abrir la carpeta de destino.
- Icono de progreso en el **área de notificación** y modo minimizado.
- Temas **oscuro** y **claro**.

## Fusión con FlashCopyPro

XoPy incorpora el aspecto y las opciones de [FlashCopyPro](https://github.com/Quevedo-crack/FlashCopyPro),
el otro gestor de copias de este mismo autor, y resuelve de paso lo que allí faltaba:

| De FlashCopyPro | Cómo queda en XoPy |
| --- | --- |
| Paleta oscura de grises neutros, acento azul de Windows 11 e iconos Segoe Fluent | Tema oscuro de toda la aplicación, también en la barra de título y en las barras de desplazamiento de los cuadros |
| Lista con la ruta completa y recorte por el medio | Columna «Archivo y ruta», con el árbol de carpetas de XoPy encima |
| No se podía ocultar la lista de copia | Botón «Ocultar lista» / «Mostrar lista» y F9 |
| No había interruptor de multihilo | Botón «Multihilo · N» que se enciende en azul y se aplica en caliente |
| «Pegar» del menú abría otro menú en vez de copiar | Pegar arranca directamente con lo que hay en el portapapeles |
| Ordenar solo por nombre y tamaño | También por fecha de modificación, carpeta de destino y ruta de origen |

## Novedades de la versión 2.4.6

- **Corregido el arranque**: el programa ya no falla con error 0xc00000fd (desbordamiento de pila) al abrir, ni en la versión portable ni en la instalada. El hook de pegado de teclado (Ctrl+V) se instala ahora después de que la ventana se muestra, no durante el constructor.
- **Nuevo argumento `--no-shell-hook`**: permite iniciar XoPy sin instalar el hook de teclado, útil para diagnosticar o evitar conflictos en sistemas donde el hook cause problemas.
- Se eliminó la llamada redundante a `ShellIntegration.Cleanup()` al inicio del programa (ya se ejecuta en el formulario principal).
- **Instalador corregido**: `AppId` con llave de cierre completa, `faDirectory` reemplazado por valor numérico, función `RegDeleteKeyIncludingSubkeys` definida y constantes de Inno Setup válidas (`mbYesNo`, `mbIconQuestion`).
- Desinstalación completa opcional que borra `%LOCALAPPDATA%\XoPy` (historial, registros, ajustes).
- Menú contextual «Pegar» funcional mediante la extensión COM x64.
- Estética mejorada del asistente de instalación.

## Novedades de la versión 2.4.1

- XoPy ya no instala acciones con su nombre en el menú contextual ni accesos «Enviar a»; instala una extensión COM x64 con el comando «Pegar» que lanza la operación en XoPy desde el fondo de una carpeta. En Windows 11, las extensiones clásicas pueden aparecer en «Mostrar más opciones».
- Al actualizar, se eliminan las entradas antiguas «Copiar con XoPy», «Mover con XoPy», «Pegar con XoPy», etc.
- La primera apertura tras actualizar se muestra en pantalla y desactiva el ocultamiento heredado en bandeja.
- Si una transferencia encuentra un destino no válido, se puede elegir otra carpeta, crearla, usar la carpeta predeterminada o cancelar.
- En la barra de copia se puede alternar entre modo secuencial y multihilo, también durante una transferencia; un archivo se puede pausar/reanudar individualmente desde el menú contextual de la lista. La lista admite reordenado por arrastre; las carpetas se muestran contraídas al añadirse y se pueden desplegar con la flecha o desde el menú. La columna de trabajos también empieza plegada y puede expandirse.
- El instalador limpia las antiguas claves del menú contextual antes de iniciar la aplicación.

## Novedades de la versión 3.2.5

Correcciones sobre 3.2.4. Detalle en [CHANGELOG.md](CHANGELOG.md).

- **Instalador:** sin el botón «Configurar»: la carpeta se elige con «…». El logo tiene el mismo fondo que la ventana. Si ya hay una versión de XoPy instalada, se actualiza en su sitio.
- **Ventana:** al copiar o mover, la ventana sale directamente en tamaño compacto, sin pasar por la maximizada.
- **Listas:** una lista cargada a medias queda parada con «Reanudar». Una lista en espera que no arranca lo dice en la barra de estado.
- **Columnas:** cada cambio de tamaño reajusta la lista, también con columnas fijadas a mano.
- **Copias a la vez:** el máximo de Preferencias se aplica a todas las listas (Copiar, Copiar a la vez, Reanudar). Las que superan el máximo esperan turno.

## Novedades de la versión 3.2.4

Revisión sobre 3.2.3, a partir de la prueba en Windows. Detalle en [CHANGELOG.md](CHANGELOG.md).

- **Instalador en una sola pantalla:** «¿Instalar XoPy?» en español, con el tema oscuro en todas partes, casillas y botones dibujados (sin blancos ni texto ilegible), carpeta, tareas y «Iniciar XoPy al terminar» a la vista. Sin selector de idioma ni páginas de Inno.
- **Ventana:** al empezar una copia desde la vista completa maximizada, la ventana pasa a la banda pequeña sin quedarse maximizada.
- **Columnas:** al cambiar el tamaño de la ventana, la columna que no has fijado a mano se reajusta; las que fijaste se respetan.

## Novedades de la versión 3.2.3

Correcciones sobre 3.2.2, a partir de la prueba en Windows. Detalle por cambio y lo pendiente en [CHANGELOG.md](CHANGELOG.md).

- **Instalador con estilo TeraCopy:** una sola ventana compacta en español: «¿Instalar XoPy?», editor, versión, logo arriba a la derecha, casilla «Iniciar XoPy al terminar» y botón «Instalar ▾» (Instalar / Configurar). «Instalar» usa las opciones por defecto; «Configurar» muestra la carpeta y las tareas adicionales.
- **Ventana:** al copiar con la ventana abierta se oculta un instante mientras cambia a la banda, así que sale pequeña desde el primer fotograma. Al volver a la vista completa se recupera su tamaño y se reajustan las columnas.
- **Velocidad:** sin límite de velocidad activo en el uso normal (el freno solo existe en las autopruebas). Pendiente de medir contra SuperCopier en Windows.

## Novedades de la versión 3.2.2

Correcciones sobre 3.1.9 (en curso). Detalle por cambio y lo pendiente en [CHANGELOG.md](CHANGELOG.md).

- **Saltar y cabecera:** la cabecera y «Saltar» usan el mismo archivo, el que el motor copiará a continuación en el orden de la cola. Al saltar, los contadores se actualizan al momento.
- **Rayo del multihilo:** clic izquierdo alterna «no» y el número exacto de Preferencias; clic derecho = automático. El modo manual ya no queda marcado como automático.
- **Orden de la cola:** un único código para la interfaz y el motor, con pruebas por cada criterio.
- **Instalador:** tema oscuro y botón «Instalar ▾» con «Configurar ruta de instalación». Pendiente de revisar en Windows.
- **Mover en el mismo volumen:** una carpeta completa se mueve con el movimiento nativo de Windows también cuando el destino tiene subcarpetas nuevas o la lista mezcla copiar y mover. Pendiente de comprobar en Windows.

## Novedades de la versión 3.1.8

Correcciones sobre 3.1.7. Detalle por cambio en [CHANGELOG.md](CHANGELOG.md).

- **Listas:** al devolver una lista del historial no aparece una lista vacía duplicada; el desplegable muestra las mismas listas que el panel Trabajos.
- **Símbolos de depuración:** se publican como artefacto aparte (`XoPy-Simbolos-win-x64`), no en el instalador.
- **Pendiente:** ventana maximizada al iniciar, salto al desplegar por tamaño, «Saltar» en pausa y autopruebas en el ejecutable (ver CHANGELOG).

## Novedades de la versión 3.1.7

Correcciones de la ronda 3.1.7 sobre 3.1.6. Detalle por cambio en [CHANGELOG.md](CHANGELOG.md).

- **Textos de la bandeja:** un único formato para todas las copias: «XoPy — copia N: P %», y «· en pausa» al final cuando está parada.
- **Ventana:** al pasar de maximizada a la vista reducida, Windows la coloca en una sola operación (sin el tamaño grande intermedio). Al iniciar una copia sale ya pequeña.
- **Detener:** la ventana va a la bandeja junto al reloj, sin reducir antes su tamaño. Una copia detenida ya no vuelve a ponerse en marcha sola.
- **Lista de copia:** al desplegar o plegar carpetas (flechas, «Expandir todo», menú) la vista se queda en su sitio.

- **Mover o copiar con elementos sin carpeta:** lo que ya estaba en la lista sin carpeta propia no hereda la carpeta ni la acción de lo añadido después. Si la lista no tenía destino, lo nuevo lleva su carpeta y lo anterior la pedirá al copiar.

## Novedades de la versión 3.1.6

Correcciones de la ronda 3.1.6 sobre 3.1.5. Detalle por cambio en [CHANGELOG.md](CHANGELOG.md).

- **Portable:** vuelve a ser un único `XoPy.exe`. La versión en carpeta (zip) ya no se publica en la release.
- **Detener:** no cambia el tamaño ni la vista de la ventana, y ya no la manda a la bandeja.
- **Mover en el mismo disco:** lo hace Windows también con nombres ya ocupados (Windows pregunta) y con carpetas vacías. Sigue por XoPy: otro disco, destinos adicionales, enlaces y rutas muy largas.

## Novedades de la versión 3.1.5

Correcciones de la ronda 3.1.5 sobre 3.1.4. Detalle por cambio en [CHANGELOG.md](CHANGELOG.md). Lo que CI no puede comprobar queda marcado como prueba manual pendiente.

- **Arrastre desde el Explorador hacia XoPy elevado:** la entrega usa el canal clásico de Windows (WM_DROPFILES). Se permite al proceso al arrancar, la ventana y sus controles aceptan archivos, y ningún control tiene destino OLE. Prueba manual en Windows pendiente.
- **Mover dentro del mismo disco:** lo hace Windows (SHFileOperation, el copiador del Explorador), no XoPy. El resto de operaciones sigue por XoPy.
- **Reanudar desde el historial:** el porcentaje cuenta lo que ya está en Finalizados y lo que estaba a medias, y no vuelve a 0,0 %.
- **Orden:** la cabecera tiene tres estados (ascendente, descendente, orden inicial). El menú incluye «Orden inicial».
- **Cerrar con Mayús / Supr:** con varias listas marcadas, se cierran todas.
- **Lista en pausa:** el archivo que se salta se muestra con «Saltando…».

## Novedades de la versión 3.1.4

Correcciones sobre 3.1.3. Detalle por cambio en [CHANGELOG.md](CHANGELOG.md).

- **Ventana:** abre y copia en tamaño compacto, sin saltar al tamaño de la última copia. Solo «Abrir XoPy» desde la bandeja vuelve a la vista completa.
- **Lista en pausa:** al saltar un archivo, el que está en curso sigue visible.
- **Orden inicial:** vuelve al orden original, también en listas guardadas y en el historial.
- **Arrastre desde el Explorador hacia XoPy elevado:** corrección de los filtros de Windows (UIPI). Prueba manual en Windows pendiente.
- **Tubería:** comprobación de permisos del cliente para rutas no protegidas, y registro de los fallos del servidor.

## Novedades de la versión 3.1.3

Auditoría externa de 19 puntos sobre 3.1.2. Detalle por cambio en [CHANGELOG.md](CHANGELOG.md). Lo que no se puede probar en CI (ventana, arrastre real, Papelera con elementos bloqueados en un equipo real, benchmarks de motores) queda indicado como pendiente de prueba manual.

- **Borrado: los enlaces no se siguen.** Una unión (junction) o enlace simbólico como origen de un borrado no recorre ni borra su destino; un enlace de archivo se envía a la Papelera como enlace.
- **Instalador: permisos de carpeta.** Las reglas que solo afectan a los hijos usan `InheritOnly` (valor 2) en lugar de un valor incorrecto.
- **Arrastre con «Otro destino».** Elegir otro destino no cambia la lista hasta confirmar la operación.
- **Comunicación entre instancias.** El servidor crea la primera instancia de la tubería y el cliente comprueba que el proceso que responde es el de esta copia. Un rechazo no provoca un segundo intento.
- **Listas de la extensión de Windows.** Si no se puede escribir la lista de archivos, no se abre XoPy con una lista incompleta y se borra el temporal.
- **Registro de la extensión.** Los errores de registro se devuelven y el desregistro borra primero las subclaves y el valor `Approved`.
- **Mover conserva atributos.** Atributos de solo lectura, ocultos y de sistema del origen y del destino previo; si no se pueden restaurar, se avisa «movido, pero no restaurado».
- **Carpetas de la cola.** «Volver a la cola» incluye los descendientes cancelados, saltados o fallidos, sin duplicar ni tocar los completados.
- **«Tal como quedó» valida cada elemento.** Los finalizados conservan su estado; los pendientes que siguen en su origen vuelven a «En cola»; los que ya no existen quedan como no disponibles con su motivo.
- **Pegados y arrastres sin eco.** El anti-eco se decide por la clave de cada gesto, no por un plazo de tres segundos. Dos pegados iguales seguidos son dos pegados.
- **Arranque.** La ventana se marca como lista solo al terminar la interfaz completa; si falla un paso esencial, los pegados y arrastres lo dicen en vez de esperar.
- **Ventana al arrancar.** La posición guardada se valida contra su monitor; un monitor desconectado vuelve al principal y el tamaño cabe en el área de trabajo.
- **Diálogos con DPI.** Altura y mínimos de pestañas escalados por DPI; el mínimo del diálogo no supera el área de trabajo.
- **Papelera.** Ruta completa y fallos registrados con su código. Los flags de `SHFileOperation` no cambian.
- **Multihilo.** El rayo marca multihilo solo si hay más de un archivo a la vez. El modo automático mira todos los volúmenes y «mismo volumen» se comprueba por volumen real.
- **Doble búfer.** Si falla la segunda reserva, los búferes se liberan siempre.
- **Compilación de pruebas.** La suite incluye pruebas de borrado, ACL, destinos, IPC, mover, búferes, CI, cola, gestos, arranque, geometría, diálogos, Papelera, multihilo y registro de fallos.
- **CI.** Permisos de escritura solo en el job de publicación; capturas como artefactos.

## Novedades de la versión 3.1.2

Revisión de 3.1.1 (informe provisional). Detalle por cambio en [CHANGELOG.md](CHANGELOG.md).

- **Mover un archivo de solo lectura** ya no borra el original antes de terminar la copia (la copia se vacía antes de renombrar y de aplicar atributos).
- **Arrastre desde el Explorador**: permiso UIPI también para el canal OLE de la ventana elevada (sin quitar la ejecución como administrador). Pendiente de prueba en Windows.
- **Ventana**: abre directamente en tamaño compacto mínimo, sin pasar por el tamaño de la última copia.
- **Lista detenida**: al reanudar sigue por el porcentaje donde se quedó; «Sin copiar» no desaparece; «Saltar» en pausa alinea el siguiente archivo pendiente; «Volver a la cola» funciona con los «Sin copiar» seleccionados.
- **Mover dentro de la misma partición**: se delega en el copiador de Windows (renombrado instantáneo) siempre que el nombre esté libre.
- **Historial**: «Tal como quedó» y «Sin copiar» también en las listas guardadas y cargadas desde Opciones.
- **Multihilo**: usa el número de Preferencias. El clic derecho en el rayo permite volver a Automático.
- **Tubería (instancia elevada)**: las peticiones externas no pueden imponer opciones peligrosas (conflictos que omiten o preguntan, archivos bloqueados, borrado seguro, motor, destinos extra no guardados). Ver [SECURITY.md](SECURITY.md).
- **Papelera**: se comprueba que el origen desaparece y que la operación no fue cancelada.
- **Instalador**: el instalador no crea la tarea elevada si la carpeta de instalación es escribible por usuarios; `AppMutex` corregido.
- **CI**: permisos de solo lectura por defecto, acciones de terceros fijadas por SHA, Inno Setup en versión fija y Dependabot.

Las versiones anteriores están en [CHANGELOG.md](CHANGELOG.md).

## Integración con el Explorador de Windows

XoPy no añade opciones con su nombre al menú contextual ni a «Enviar a». El hook sustituye `Ctrl+V`
cuando el portapapeles contiene archivos; además, la extensión COM x64 aporta un comando llamado
«Pegar» en el fondo de las carpetas y lanza XoPy con el destino de esa carpeta. Si ya está abierto,
la transferencia se incorpora a la ventana existente. En Windows 11 el comando puede aparecer en
«Mostrar más opciones». La opción nativa que aporta Windows sigue siendo del sistema; la extensión
no modifica ni elimina componentes de Windows.

## Uso rápido

1. Instala XoPy y ábrelo.
2. Añade archivos o carpetas con los botones, con `Ctrl+O`, o arrastrándolos a la ventana.
3. Elige la carpeta de destino en **Copiar a:** (o usa un favorito).
4. Pulsa **Copiar**, **Mover**, **Eliminar** o **Verificar**.
5. Sigue el progreso y la velocidad en la barra inferior. Puedes pausar o detener cuando quieras.

### Atajos de teclado

| Atajo | Acción |
| --- | --- |
| `Ctrl+O` | Añadir archivos |
| `Ctrl+Shift+O` | Añadir carpeta |
| `F5` | Copiar |
| `Ctrl+F5` | Mover |
| `F6` | Verificar |
| `Espacio` | Pausar / reanudar |
| `Esc` | Detener |
| `Supr` | Quitar de la lista |

## Compilar

Requisitos para compilar desde el código fuente: Windows 10/11 y .NET 10 SDK. El instalador publicado incluye el runtime y no requiere instalar .NET por separado.

```powershell
dotnet publish .\XoPy\XoPy.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Para generar el instalador, compila `installer\XoPy.iss` con Inno Setup 6:

```powershell
& "$env:ProgramFiles(x86)\Inno Setup 6\ISCC.exe" installer\XoPy.iss
```

El flujo **Build Windows x64** de GitHub Actions hace ambas cosas automáticamente y publica
el instalador como artefacto. Al crear una etiqueta `v*` también se publica en *Releases*.

## Estructura

| Archivo | Contenido |
| --- | --- |
| `XoPy/MainForm.cs` | Ventana principal |
| `XoPy/CopyEngine.cs` | Motor de copia, movimiento, borrado y verificación |
| `XoPy/SettingsStore.cs` | Preferencias e historial en `%LOCALAPPDATA%\XoPy` |
| `XoPy/ShellIntegration.cs` | Menú contextual del Explorador y arranque con Windows |
| `XoPy/Dialogs.cs` | Preferencias, conflictos, errores e historial |
| `installer/XoPy.iss` | Instalador de Inno Setup |
