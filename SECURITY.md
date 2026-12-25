# Seguridad de XoPy

Este documento describe qué protege XoPy y qué no. Versión de referencia: 3.1.5.

## Modelo de ejecución

- XoPy corre como administrador: es una decisión de diseño («se hizo como administrador por algo»), necesaria para copiar archivos bloqueados o de carpetas protegidas.
- Hay dos instancias posibles: la **normal** (sin privilegios) y la **elevada** (administrador). La normal se comunica con la elevada por una tubería con nombre local (`XoPy.SingleInstance.5C1A93`) y un mutex (`Local\XoPy.SingleInstance.5C1A93`).

## Peticiones por la tubería (P1-2)

Lo que llega por la tubería **no puede imponer opciones peligrosas** a la instancia elevada. Se eliminan de la petición (y se registran en el log) estas opciones:

| Opción | Qué pasa |
|---|---|
| Conflicto «Saltar» o «Preguntar» | Se quita: vuelve la política de la instancia. |
| Saltar archivos bloqueados (`CopyLockedFiles`) | Se fuerza a apagado. |
| Borrado seguro (`SecureDeletePasses`) | Se quita. |
| Motor (`Engine`) | Se quita: manda el motor de Preferencias. |
| Destinos extra | Solo se admiten los que ya están guardados en Preferencias; el resto se quita. |

Lo normal sigue funcionando: copiar, sobrescribir y mover con un destino. **Mover** desde una petición externa exige **confirmación** del usuario en la ventana elevada.

Esto no cambia la comunicación normal↔elevada: las peticiones válidas llegan igual.

Prueba: `Tuberia_NoAceptaOpcionesPeligrosas` (`XoPy.Tests/RondaRevision312Tuberia.cs`).

## Instalador (P1-3, P1-5)

- La tarea programada `XoPyInicio` con `/RL HIGHEST` **no se crea** si la carpeta de instalación es escribible por usuarios no administradores (comprobación con ACL). Sin esa comprobación, un usuario podría cambiar `XoPy.exe` y que se ejecutara con privilegios.
- `AppMutex` es `Local\XoPy.SingleInstance.5C1A93` (una barra invertida, la misma que usa la aplicación). Antes el instalador tenía dos y no detectaba la instancia en ejecución.

## Papelera de reciclaje (P1-4)

- Se usa `FOF_WANTNUKEWARNING`: si Windows no puede enviar un elemento a la Papelera, **pregunta** antes de borrarlo para siempre, en vez de hacerlo en silencio.
- XoPy da por enviado un elemento solo si Windows devuelve éxito, la operación no fue cancelada (`fAnyOperationsAborted`) y el origen ya no existe.

Prueba: `Papelera_AbortadaOQueSigueExistiendoEsFallo`.

## Firma de código

Los ejecutables y el instalador **no están firmados** (Authenticode). Windows SmartScreen puede mostrar un aviso de editor desconocido.

Qué hace falta y qué no garantiza:

- Una firma Authenticode con un certificado de firma de código (`signtool`, con sello de tiempo) identifica al editor y permite comprobar que el fichero no se ha modificado después de firmarlo. El proyecto todavía no tiene ese certificado, y la CI no firma nada.
- Firmar **no garantiza** que SmartScreen deje de avisar. Su decisión depende también de la reputación del certificado y del fichero, que se acumula con las descargas y el tiempo. Por eso este documento no promete un resultado concreto.
- Mientras tanto, para comprobar una descarga: compara su SHA-256 con el de `SHA256.txt` de la release.

## CI (P1-6)

- Permisos `contents: read` por defecto; el job que publica una release pide `contents: write`.
- Las acciones de terceros están fijadas a un SHA de commit completo.
- Inno Setup se instala en la versión fija 6.7.1.
- Dependabot revisa semanalmente las acciones y los paquetes NuGet.

Pruebas: `XoPy.Tests/RondaRevision312Ci.cs`.

## Limitaciones conocidas

- Arrastre desde el Explorador hacia la ventana elevada: se amplió el permiso UIPI al canal OLE, **sin verificar en Windows todavía**.
- Ninguna de estas medidas sustituye la firma de código ni una revisión externa.

## Notificar un problema

Abre un issue en el repositorio o escribe al mantenedor. No incluyas contraseñas ni datos personales en el reporte.
