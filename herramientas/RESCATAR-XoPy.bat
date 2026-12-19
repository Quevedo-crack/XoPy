@echo off
rem ============================================================================
rem  RESCATE DE XoPy
rem  Para cuando el equipo se queda "pensando" y no abre nada.
rem
rem  Qué hace, por orden:
rem    1. Cierra XoPy (es lo que puede tener el teclado interceptado).
rem    2. Quita el registro de la extension del menu contextual, que es la DLL
rem       que el Explorador carga dentro de si mismo.
rem    3. Quita el arranque automatico con Windows (tarea XoPyInicio).
rem    4. Reinicia el Explorador de Windows para que suelte la DLL.
rem
rem  NO borra ningun archivo tuyo. NO desinstala XoPy.
rem
rem  Como ejecutarlo si el escritorio no responde:
rem    Ctrl + Shift + Esc  ->  Archivo  ->  Ejecutar nueva tarea
rem    Marca "Crear esta tarea con privilegios administrativos"
rem    Escribe la ruta de este archivo y acepta.
rem ============================================================================

echo.
echo === RESCATE DE XoPy ===
echo.

echo [1/5] Cerrando XoPy...
rem Codigos de taskkill: 0 = cerrado, 128 = no estaba abierto, otro = fallo real (permisos).
taskkill /IM XoPy.exe /F >nul 2>&1
set "TK=%errorlevel%"
if "%TK%"=="0" echo       cerrado.
if "%TK%"=="128" echo       no habia ningun XoPy abierto.
if not "%TK%"=="0" if not "%TK%"=="128" echo       NO SE PUDO CERRAR (codigo %TK%). Cierralo desde el Administrador de tareas.

echo [2/5] Quitando la extension del menu contextual...
reg delete "HKCU\Software\Classes\Directory\Background\shellex\ContextMenuHandlers\XoPyPaste" /f >nul 2>&1
reg delete "HKCU\Software\Classes\Directory\shellex\ContextMenuHandlers\XoPyPaste" /f >nul 2>&1
reg delete "HKCU\Software\Classes\Directory\shellex\DragDropHandlers\XoPyCopier" /f >nul 2>&1
reg delete "HKCU\Software\Classes\Drive\shellex\DragDropHandlers\XoPyCopier" /f >nul 2>&1
reg delete "HKCU\Software\Classes\Folder\shellex\DragDropHandlers\XoPyCopier" /f >nul 2>&1
reg delete "HKCU\Software\Classes\CLSID\{3B1E92A7-7AD6-4E71-A218-75449CE13061}" /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved" /v "{3B1E92A7-7AD6-4E71-A218-75449CE13061}" /f >nul 2>&1
echo       hecho.

echo [3/5] Quitando el arranque automatico...
rem Arranque actual: tarea programada XoPyInicio. Tambien se quita la entrada antigua de Run.
schtasks /Delete /TN XoPyInicio /F >nul 2>&1
set "ST=%errorlevel%"
if "%ST%"=="0" echo       tarea XoPyInicio eliminada.
if not "%ST%"=="0" echo       no habia tarea XoPyInicio (o no se pudo borrar, codigo %ST%).
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v XoPy /f >nul 2>&1
echo       hecho.

echo [4/5] Quitando XoPy de "Enviar a"...
rem Lo crea XoPy al arrancar con la integracion encendida. Si desinstalaste el
rem programa y la entrada sigue en el menu "Enviar a", esto la borra.
del /f /q "%APPDATA%\Microsoft\Windows\SendTo\XoPy.lnk" >nul 2>&1
del /f /q "%APPDATA%\Microsoft\Windows\SendTo\*XoPy*.lnk" >nul 2>&1
echo       hecho.

echo [5/5] Reiniciando el Explorador de Windows...
taskkill /IM explorer.exe /F >nul 2>&1
timeout /t 2 /nobreak >nul
start "" explorer.exe
echo       hecho.

echo.
echo ============================================================
echo  Listo. El equipo deberia responder con normalidad.
echo.
echo  XoPy sigue instalado, pero SIN el menu contextual y SIN
echo  interceptar Ctrl+V. Puedes abrirlo normalmente y volver a
echo  activar la integracion desde Preferencias cuando quieras.
echo ============================================================
echo.
pause
