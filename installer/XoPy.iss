; Instalador de XoPy para Windows 10/11 x64

[Setup]
AppName=XoPy
AppVersion=3.2.0
AppVerName=XoPy 3.2.0
AppPublisher=Quevedo-crack
AppPublisherURL=https://github.com/Quevedo-crack/XoPy
AppSupportURL=https://github.com/Quevedo-crack/XoPy/issues
AppUpdatesURL=https://github.com/Quevedo-crack/XoPy/releases
DefaultDirName={autopf}\XoPy
DefaultGroupName=XoPy
DisableProgramGroupPage=yes
OutputDir=..\installer-output
OutputBaseFilename=XoPy-Setup-win-x64
UninstallDisplayIcon={app}\XoPy.exe
UninstallDisplayName=XoPy 3.2.0
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; 3.2.0 (estilo compacto): sin pantalla de bienvenida ni de «listo»; la instalación va en dos pasos
; (opciones → instalar) y el último paso ofrece «Iniciar XoPy al terminar».
DisableWelcomePage=yes
DisableReadyPage=yes
WizardResizable=no
; Asistente con la identidad de XoPy: panel oscuro con el icono y las dos imágenes del asistente
; (se regeneran con herramientas/generar-imagenes-instalador.py).
WizardImageFile=asistente-grande.bmp
WizardSmallImageFile=asistente-pequena.bmp
WizardSizePercent=110
SetupIconFile=..\XoPy\Assets\xopy.ico
PrivilegesRequired=admin
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0
; NINGÚN copiador pide reiniciar Windows ni cierra el Explorador. Antes, cuando el
; Explorador tenía la DLL cargada, el instalador lo MATABA: el escritorio desaparecía,
; la barra de tareas se quedaba sin responder y la instalación parecía colgada («no
; avanza»). Ahora la DLL se sustituye en el próximo arranque con restartreplace
; (silencioso) y XoPy.exe se cierra solo, sin tocar el Explorador.
CloseApplications=no
RestartApplications=no
; Permite que «restartreplace» programe la sustitución de la DLL al reiniciar, sin abortar
; y sin pedir confirmación al usuario.
RestartIfNeededByRun=no
; No se reinicia jamás el equipo: AlwaysRestart=no es el valor por defecto y se deja
; explícito para que nadie lo cambie por accidente.
AlwaysRestart=no
AppMutex=Local\XoPy.SingleInstance.5C1A93
AllowNoIcons=yes
VersionInfoVersion=3.2.0.0
VersionInfoProductVersion=3.2.0.0
VersionInfoProductName=XoPy
VersionInfoDescription=Gestor de copias XoPy
VersionInfoCompany=Quevedo-crack

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear un icono en el escritorio"; GroupDescription: "Opciones:"
Name: "replacecopier"; Description: "Gestor predeterminado: usar XoPy al copiar y pegar (Ctrl+V) en el Explorador"; GroupDescription: "Integración con Windows:"; Flags: checkedonce
Name: "autostart"; Description: "Inicio con Windows (en segundo plano)"; GroupDescription: "Integración con Windows:"
; Avanzado: solo hace falta si usas unidades de red con permisos de administrador. Requiere cerrar sesión.
Name: "linkedconnections"; Description: "Ver las unidades de red también con permisos de administrador (requiere cerrar sesión)"; GroupDescription: "Avanzado:"; Flags: unchecked

[Messages]
spanish.WelcomeLabel2=Se instalará [name/ver] en tu equipo.%n%nNo hace falta cerrar otros programas ni reiniciar Windows. Pulsa Siguiente para continuar.

[Files]
Source: "..\publish\XoPy.exe"; DestDir: "{app}"; Flags: ignoreversion
; restartreplace: si Windows no deja reemplazarla en caliente, se sustituye al reiniciar en
; lugar de abortar con «DeleteFile falló; código 5».
Source: "..\publish\XoPyShell.dll"; DestDir: "{app}"; Flags: ignoreversion 64bit restartreplace
; Extensión del Explorador que añade «Pegar» al menú contextual de las carpetas.
; Sin ella, el instalador prometía el comando pegar y luego no quedaba registrado.
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
; Comprobación de permisos de la carpeta de instalación (ACL reales). Se extrae a {tmp} solo al instalar.
Source: "comprobar-carpeta.ps1"; Flags: dontcopy
Source: "reglas-acl.ps1"; Flags: dontcopy

[InstallDelete]
Type: files; Name: "{sendto}\*XoPy*.lnk"
Type: files; Name: "{userappdata}\Microsoft\Windows\SendTo\*XoPy*.lnk"

[Icons]
Name: "{autoprograms}\XoPy"; Filename: "{app}\XoPy.exe"; Comment: "Gestor de copias XoPy"
Name: "{autodesktop}\XoPy"; Filename: "{app}\XoPy.exe"; Comment: "Gestor de copias XoPy"; Tasks: desktopicon

[Registry]
; Ruta de la aplicación (se borra automaticamente al desinstalar con uninsdeletekey)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\XoPy.exe"; ValueType: string; ValueData: "{app}\XoPy.exe"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\XoPy.exe"; ValueType: string; ValueName: "Path"; ValueData: "{app}"; Flags: uninsdeletekey
; Extensión COM del comando «Pegar» (CLSID 3B1E92A7-7AD6-4E71-A218-75449CE13061).
Root: HKCU; Subkey: "Software\Classes\CLSID\{{3B1E92A7-7AD6-4E71-A218-75449CE13061}"; ValueType: string; ValueData: "XoPy Shell Extension"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\CLSID\{{3B1E92A7-7AD6-4E71-A218-75449CE13061}\InprocServer32"; ValueType: string; ValueData: "{app}\XoPyShell.dll"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\CLSID\{{3B1E92A7-7AD6-4E71-A218-75449CE13061}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Apartment"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shellex\ContextMenuHandlers\XoPyPaste"; ValueType: string; ValueData: "{{3B1E92A7-7AD6-4E71-A218-75449CE13061}}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved"; ValueType: string; ValueName: "{{3B1E92A7-7AD6-4E71-A218-75449CE13061}}"; ValueData: "XoPy Pegar"; Flags: uninsdeletevalue
; XoPy va elevado. Sin esto, las unidades de red asignadas (Z:, Y:…) no aparecen en las copias con
; privilegios de administrador. Windows lo aplica al iniciar sesión de nuevo (no hace falta reiniciar
; el equipo, sí cerrar sesión una vez).
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"; ValueType: dword; ValueName: "EnableLinkedConnections"; ValueData: "1"; Flags: noerror; Tasks: linkedconnections

[Run]
; «--install-hooks» fija en XoPy las dos casillas del asistente: copiador de Ctrl+V (--sin-copiador si
; está desmarcada) y arranque con Windows (--sin-arranque si está desmarcada). Se ejecuta SIEMPRE, también en
; instalación silenciosa, para que el resultado sea el mismo que el de la casilla. Va antes de las tareas
; schtasks, que crean la tarea con la misma casilla.
Filename: "{app}\XoPy.exe"; Parameters: "{code:HooksParams}"; Flags: runhidden waituntilterminated
; Arranque automático: tarea programada con privilegios máximos (sin UAC al iniciar sesión).
; Antes se borra la entrada Run antigua, que pedía UAC.
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKCU\Software\Microsoft\Windows\CurrentVersion\Run"" /v XoPy /f"; Flags: runhidden waituntilterminated
; Sin «Inicio automático» la tarea existe igualmente (disparador de fecha lejana: no arranca sola),
; para que XoPy pueda arrancar en segundo plano sin UAC desde el primer momento.
Filename: "{sys}\schtasks.exe"; Parameters: "/Create /TN XoPyInicio /TR ""\""{app}\XoPy.exe\"" --tray"" /SC ONCE /ST 00:00 /SD 01/01/2099 /RL HIGHEST /F"; Flags: runhidden waituntilterminated; Check: not IsTaskSelected('autostart') and not ElevatedTaskForbidden
; Con «Inicio automático» marcado, la tarea arranca al iniciar sesión (la versión anterior de la línea).
Filename: "{sys}\schtasks.exe"; Parameters: "/Create /TN XoPyInicio /TR ""\""{app}\XoPy.exe\"" --tray"" /SC ONLOGON /RL HIGHEST /F"; Flags: runhidden waituntilterminated; Tasks: autostart; Check: not ElevatedTaskForbidden
Filename: "{app}\XoPy.exe"; Description: "Iniciar XoPy al terminar"; Flags: postinstall nowait skipifsilent

[Code]
const
  FondoOscuro = $1E1E1E;
  FondoPanel = $2B2B2B;
  TextoClaro = $F0F0F0;

var
  BotonFlecha: TNewButton;
  BotonMenuInstalar: TNewButton;
  BotonMenuConfigurar: TNewButton;

// P1 (3): una tarea con privilegios máximos (/RL HIGHEST) NO se crea si la carpeta de la aplicación
// es escribible por usuarios normales: cualquiera podría cambiar el .exe que Windows ejecuta con
// privilegios. Se comprueban los permisos reales con icacls (Users/Usuarios, Everyone, Authenticated Users).
function AppDirWritableByUsers(const Dir: String): Boolean;
var
  Tmp, Linea: String;
  Lineas: TArrayOfString;
  Codigo, I: Integer;
  Concede: Boolean;
begin
  Result := True;   // ante la duda, NO se crea la tarea
  Tmp := ExpandConstant('{tmp}\xopy-acl.txt');
  if not Exec(ExpandConstant('{sys}\cmd.exe'), '/c icacls "' + Dir + '" > "' + Tmp + '"', '', SW_HIDE, ewWaitUntilTerminated, Codigo) then Exit;
  if not LoadStringsFromFile(Tmp, Lineas) then Exit;
  Result := False;
  for I := 0 to GetArrayLength(Lineas) - 1 do
  begin
    Linea := Lowercase(Lineas[I]);
    Concede := (Pos('users', Linea) > 0) or (Pos('usuarios', Linea) > 0) or (Pos('everyone', Linea) > 0)
      or (Pos('todos', Linea) > 0) or (Pos('authenticated', Linea) > 0) or (Pos('autentica', Linea) > 0);
    if Concede and ((Pos('(m)', Linea) > 0) or (Pos('(f)', Linea) > 0) or (Pos('(w)', Linea) > 0)
      or (Pos('(d)', Linea) > 0) or (Pos('(ad)', Linea) > 0)) then Result := True;
  end;
  DeleteFile(Tmp);
end;

function ElevatedTaskForbidden: Boolean;
begin
  Result := AppDirWritableByUsers(ExpandConstant('{app}'));
end;

// Notificación al shell para refrescar el menú contextual sin reiniciar el Explorador.
// (SHCNE_ASSOCCHANGED = $08000000, SHCNF_IDLIST = 0)
procedure SHChangeNotify(wEventId: Longint; uFlags: Cardinal; dwItem1, dwItem2: Cardinal);
  external 'SHChangeNotify@shell32.dll stdcall';

// Notifica el propio directorio «Enviar a» con SHCNF_PATHW. SHCNE_ASSOCCHANGED a secas
// no invalida la lista de accesos que Explorer guarda para ese menú.
procedure SHChangeNotifyPath(wEventId: Longint; uFlags: Cardinal; dwItem1: String; dwItem2: Cardinal);
  external 'SHChangeNotify@shell32.dll stdcall';

// ─────────────────────────────────────────────────────────────────────────────
// El Explorador mantiene cargada XoPyShell.dll mientras la extensión «Pegar» está
// registrada. Windows no permite reemplazar un archivo en uso: de ahí el error
// «DeleteFile falló; código 5. Acceso denegado» al instalar encima de otra versión.
// Orden: desregistrar la extensión → cerrar XoPy → copiar archivos → volver a registrar
// (lo hace [Registry]). El Explorador NO se cierra ni se reinicia nunca: si la DLL sigue
// en uso, restartreplace programa la sustitución para el próximo arranque.
// ─────────────────────────────────────────────────────────────────────────────
const
  CLSID_XoPy = '{3B1E92A7-7AD6-4E71-A218-75449CE13061}';
  MutexXoPy = 'Local\XoPy.SingleInstance.5C1A93';

// Salvaguarda: el desinstalador SOLO puede borrar la carpeta de la aplicación
// ({autopf}\XoPy). Si por un fallo de configuración {app} apuntara a una carpeta con datos
// del usuario (Escritorio, Documentos, Descargas, Juegos, Series…), no se borra NADA.
function SafeToDeleteAppDir(const Dir: String): Boolean;
var
  Normalized: String;
begin
  Normalized := Lowercase(Dir);
  // La carpeta debe ser la de XoPy y no debe estar dentro de una carpeta de datos.
  Result := (Pos('\xopy', Normalized) > 0)
    and (Pos('\desktop', Normalized) = 0)
    and (Pos('\escritorio', Normalized) = 0)
    and (Pos('\documents', Normalized) = 0)
    and (Pos('\downloads', Normalized) = 0)
    and (Pos('\juegos', Normalized) = 0)
    and (Pos('\series', Normalized) = 0)
    and (Pos('\pictures', Normalized) = 0)
    and (Pos('\music', Normalized) = 0)
    and (Pos('\videos', Normalized) = 0);
end;
// Parámetros de --install-hooks según las casillas del asistente. Los nombres deben coincidir EXACTAMENTE
// con «Name:» en [Tasks] (antes se escribió «autostar» y la casilla nunca se leía: el arranque quedaba
// desactivado aunque el usuario lo marcara). Comprobado por herramientas/comprobar-instalador.py.
function HooksParams(Param: String): String;
begin
  Result := '--install-hooks';
  if not WizardIsTaskSelected('autostart') then
    Result := Result + ' --sin-arranque';
  if not WizardIsTaskSelected('replacecopier') then
    Result := Result + ' --sin-copiador';
end;

// XoPy se ejecuta con privilegios máximos desde una tarea programada: NO puede instalarse en una carpeta
// que un usuario normal pueda modificar (perfil, Public, temporales, ProgramData o AppData).
function DirEsSegura(const Dir: String): Boolean;
var
  Up: String;
begin
  Up := Uppercase(RemoveBackslash(Dir));
  Result := not (
    (Pos(Uppercase(ExpandConstant('{%USERPROFILE}')), Up) = 1)
    or (Pos(Uppercase(ExpandConstant('{%PUBLIC}')), Up) = 1)
    or (Pos(Uppercase(ExpandConstant('{%TEMP}')), Up) = 1)
    or (Pos(Uppercase(ExpandConstant('{%SystemDrive}\Users')), Up) = 1)
    or (Pos(Uppercase(ExpandConstant('{commonappdata}')), Up) = 1)
    or (Pos(Uppercase(ExpandConstant('{userappdata}')), Up) = 1)
    or (Pos(Uppercase(ExpandConstant('{localappdata}')), Up) = 1));
end;

// Comprueba con permisos reales (ACL, propietario, uniones, archivos existentes y carpetas superiores) que
// ningún usuario sin privilegios pueda modificar la carpeta. Devuelve True si es segura.
function CarpetaSegura(const Dir: String): Boolean;
var
  Script, Informe, Args: String;
  Codigo: Integer;
begin
  ExtractTemporaryFile('reglas-acl.ps1');
  ExtractTemporaryFile('comprobar-carpeta.ps1');
  Script := ExpandConstant('{tmp}\comprobar-carpeta.ps1');
  Informe := ExpandConstant('{tmp}\xopy-comprobar-carpeta.txt');
  Args := '-NoProfile -ExecutionPolicy Bypass -File "' + Script + '" -Ruta "' + Dir + '" -Informe "' + Informe + '"';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Args, '', SW_HIDE,
              ewWaitUntilTerminated, Codigo) then
    Codigo := 2;
  // Si no se puede comprobar, NO se instala (se falla cerrado).
  Result := Codigo = 0;
end;

function MensajeCarpetaNoSegura(): String;
begin
  Result := 'Esa carpeta puede modificarla un usuario sin privilegios, y XoPy se ejecuta con privilegios de ' +
            'administrador al iniciar sesión. Elige una carpeta de Archivos de programa (la predeterminada). ' +
            'El detalle está en: ' + ExpandConstant('{tmp}\xopy-comprobar-carpeta.txt');
end;

// Crea la carpeta de instalación con permisos restringidos: SYSTEM y Administradores control total;
// los usuarios normales solo leen y ejecutan (XoPy se abre también sin privilegios). Sin herencia.
function CrearCarpetaRestringida(const Dir: String): Boolean;
var
  Codigo: Integer;
begin
  Result := ForceDirectories(Dir);
  if not Result then Exit;
  Exec(ExpandConstant('{sys}\icacls.exe'),
       '"' + Dir + '" /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-32-545:(OI)(CI)RX"',
       '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  Result := Codigo = 0;
end;

// AUDITORÍA 3.1.3 (punto 2), prueba real en CI: en instalación SILENCIOSA, el mensaje de PrepareToInstall
// abre un cuadro que /SUPPRESSMSGBOXES no cierra, y el instalador se queda esperando para siempre (ocurrió en
// /VERYSILENT /DIR="carpeta escribible"). Por eso, en silencio, la carpeta del parámetro /DIR se comprueba AQUÍ,
// antes del asistente, y si no es segura se aborta sin mostrar nada (InitializeSetup devuelve False).
function DirDeParametro(): String;
var
  Cmd: String;
  p, q: Integer;
begin
  Result := '';
  Cmd := GetCmdTail;
  p := Pos('/DIR=', Uppercase(Cmd));
  if p = 0 then Exit;
  Result := Copy(Cmd, p + 5, Length(Cmd));
  if Copy(Result, 1, 1) = '"' then
  begin
    Delete(Result, 1, 1);
    q := Pos('"', Result);
    if q > 0 then Result := Copy(Result, 1, q - 1);
  end
  else
  begin
    q := Pos(' ', Result);
    if q > 0 then Result := Copy(Result, 1, q - 1);
  end;
end;

function InitializeSetup(): Boolean;
var
  Dir: String;
begin
  Result := True;
  if WizardSilent() then
  begin
    Dir := DirDeParametro();
    if (Dir <> '') and (not DirEsSegura(Dir) or not CarpetaSegura(Dir)) then
    begin
      Log('Instalación silenciosa rechazada: carpeta no segura: ' + Dir);
      Result := False;
    end;
  end;
end;

// Botón del paso de opciones: «Instalar» (antes «Siguiente»), con un desplegable ▾ al lado
// con «Instalar» y «Configurar ruta». Solo cambia controles de la interfaz; las comprobaciones
// de carpeta (NextButtonClick) siguen igual para los dos caminos.
// El desplegable son dos botones de la propia ventana, encima de «Instalar» (Pascal Script no tiene
// TPopupMenu). La flecha muestra u oculta el menú.
procedure ArrowClick(Sender: TObject);
begin
  BotonMenuInstalar.Visible := not BotonMenuInstalar.Visible;
  BotonMenuConfigurar.Visible := BotonMenuInstalar.Visible;
end;

procedure OcultarMenuInstalar;
begin
  BotonMenuInstalar.Visible := False;
  BotonMenuConfigurar.Visible := False;
end;

// Pulsar un botón de Inno desde código: se le envía BM_CLICK (Pascal Script no tiene un método Click).
// Es el mismo mensaje que genera un clic real, así que pasa por la misma lógica de NextButtonClick.
function PostMessageW(hWnd: Integer; Msg: Cardinal; wParam, lParam: Longint): Boolean;
  external 'PostMessageW@user32.dll stdcall';

procedure PulsarBoton(Boton: TNewButton);
begin
  if Boton.Enabled then PostMessageW(Boton.Handle, $00F5, 0, 0);
end;

procedure MenuInstalarClick(Sender: TObject);
begin
  OcultarMenuInstalar;
  PulsarBoton(WizardForm.NextButton);
end;

procedure MenuConfigurarClick(Sender: TObject);
begin
  // Vuelve a la página de la carpeta de instalación para cambiar la ruta.
  OcultarMenuInstalar;
  PulsarBoton(WizardForm.BackButton);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then WizardForm.NextButton.Caption := 'Instalar';
  if Assigned(BotonFlecha) then
  begin
    BotonFlecha.Visible := (CurPageID = wpSelectTasks);
    OcultarMenuInstalar;
  end;
end;

// Tema oscuro del asistente: fondo, paneles y texto. Recorre los controles del formulario.
procedure AplicarTemaOscuro;
var
  I: Integer;
  C: TComponent;
begin
  WizardForm.Color := FondoOscuro;
  WizardForm.InnerPage.Color := FondoOscuro;
  // Las páginas tienen su propia superficie (fondo blanco por defecto). Sin oscurecerla, el texto claro
  // queda casi invisible sobre blanco (captura del usuario, 3.2.0).
  PageFromID(wpSelectDir).Surface.Color := FondoOscuro;
  PageFromID(wpSelectTasks).Surface.Color := FondoOscuro;
  PageFromID(wpReady).Surface.Color := FondoOscuro;
  PageFromID(wpInstalling).Surface.Color := FondoOscuro;
  PageFromID(wpFinished).Surface.Color := FondoOscuro;
  for I := 0 to WizardForm.ComponentCount - 1 do
  begin
    C := WizardForm.Components[I];
    if C is TPanel then TPanel(C).Color := FondoOscuro
    else if C is TLabel then TLabel(C).Font.Color := TextoClaro
    else if C is TNewCheckBox then TNewCheckBox(C).Font.Color := TextoClaro
    else if C is TNewRadioButton then TNewRadioButton(C).Font.Color := TextoClaro
    else if C is TNewStaticText then TNewStaticText(C).Font.Color := TextoClaro
    else if C is TNewEdit then begin TNewEdit(C).Color := FondoPanel; TNewEdit(C).Font.Color := TextoClaro; end
    else if C is TNewListBox then begin TNewListBox(C).Color := FondoPanel; TNewListBox(C).Font.Color := TextoClaro; end;
  end;
end;

procedure InitializeWizard;
var
  Ancho: Integer;
begin
  AplicarTemaOscuro;
  // Hueco para la flecha ▾: Atrás y Siguiente se corren a la izquierda; la flecha va a la derecha de
  // «Instalar» y antes de «Cancelar». Ningún botón se oculta ni cambia de función.
  Ancho := ScaleX(28);
  WizardForm.BackButton.Left := WizardForm.BackButton.Left - Ancho;
  WizardForm.NextButton.Left := WizardForm.NextButton.Left - Ancho;

  BotonFlecha := TNewButton.Create(WizardForm);
  BotonFlecha.Parent := WizardForm;
  BotonFlecha.Caption := '▾';
  BotonFlecha.Left := WizardForm.NextButton.Left + WizardForm.NextButton.Width + ScaleX(2);
  BotonFlecha.Top := WizardForm.NextButton.Top;
  BotonFlecha.Width := ScaleX(24);
  BotonFlecha.Height := WizardForm.NextButton.Height;
  BotonFlecha.OnClick := @ArrowClick;
  BotonFlecha.Visible := False;

  // Desplegable: dos botones apilados encima de la flecha, ocultos hasta pulsarla.
  BotonMenuInstalar := TNewButton.Create(WizardForm);
  BotonMenuInstalar.Parent := WizardForm;
  BotonMenuInstalar.Caption := 'Instalar';
  BotonMenuInstalar.Left := WizardForm.NextButton.Left;
  BotonMenuInstalar.Width := WizardForm.NextButton.Width + ScaleX(26);
  BotonMenuInstalar.Height := WizardForm.NextButton.Height;
  BotonMenuInstalar.Top := WizardForm.NextButton.Top - (2 * WizardForm.NextButton.Height) - ScaleX(4);
  BotonMenuInstalar.OnClick := @MenuInstalarClick;
  BotonMenuInstalar.Visible := False;

  BotonMenuConfigurar := TNewButton.Create(WizardForm);
  BotonMenuConfigurar.Parent := WizardForm;
  BotonMenuConfigurar.Caption := 'Configurar ruta de instalación';
  BotonMenuConfigurar.Left := WizardForm.NextButton.Left;
  BotonMenuConfigurar.Width := WizardForm.NextButton.Width + ScaleX(26);
  BotonMenuConfigurar.Height := WizardForm.NextButton.Height;
  BotonMenuConfigurar.Top := WizardForm.NextButton.Top - WizardForm.NextButton.Height - ScaleX(2);
  BotonMenuConfigurar.OnClick := @MenuConfigurarClick;
  BotonMenuConfigurar.Visible := False;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and not DirEsSegura(WizardDirValue) then
  begin
    MsgBox('Esa carpeta no está permitida (carpeta personal, del escritorio, de otro usuario o temporal). ' +
           'Elige una carpeta de Archivos de programa.', mbError, MB_OK);
    Result := False;
    Exit;
  end;
  if (CurPageID = wpSelectDir) and not CarpetaSegura(WizardDirValue) then
  begin
    MsgBox(MensajeCarpetaNoSegura(), mbError, MB_OK);
    Result := False;
  end;
end;

// MoveFileEx permite programar el borrado de un archivo bloqueado para el próximo arranque.
// Es la vía canónica de Windows cuando un DLL sigue cargado (aquí, XoPyShell.dll mientras el
// Explorador tenga mapeada la extensión). Sin ella, la desinstalación dejaba esa DLL.
function MoveFileEx(lpExistingFileName, lpNewFileName: String; dwFlags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

procedure UnregisterShellExtension();
var
  ResultCode: Integer;
  DllPath: String;
begin
  DllPath := ExpandConstant('{app}\XoPyShell.dll');
  if FileExists(DllPath) then
  begin
    // Las exportaciones DllRegisterServer/DllUnregisterServer registran en HKCU, así que
    // basta con invocarlas sobre la DLL que se va a reemplazar.
    Exec(ExpandConstant('{sys}\regsvr32.exe'), '/u /s "' + DllPath + '"', '',
         SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
  // Se quitan las claves igualmente: si regsvr32 no puede cargarla (DLL ya bloqueada),
  // el Explorador deja de pedirla en el siguiente arranque.
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\CLSID\' + CLSID_XoPy);
  RegDeleteKeyIncludingSubkeys(HKCU,
    'Software\Classes\Directory\Background\shellex\ContextMenuHandlers\XoPyPaste');
  RegDeleteKeyIncludingSubkeys(HKCU,
    'Software\Classes\Directory\shellex\ContextMenuHandlers\XoPyPaste');
  RegDeleteKeyIncludingSubkeys(HKCU,
    'Software\Classes\DesktopBackground\shellex\ContextMenuHandlers\XoPyPaste');
end;

// El enlace de «Enviar a» se genera en el perfil del usuario al arrancar XoPy. Se borra
// tanto de {sendto} como de la ruta de perfil explícita: durante una desinstalación elevada
// no siempre se resuelven al mismo directorio. Se identifica por el nombre, incluso si el
// .lnk ya apunta a un ejecutable que se eliminó en una versión anterior.
procedure RemoveXoPySendToEntries(const SendToDir: String);
var
  FindRec: TFindRec;
  Changed: Boolean;
begin
  if not DirExists(SendToDir) then exit;
  Changed := False;
  if FindFirst(AddBackslash(SendToDir) + '*.lnk', FindRec) then
  begin
    try
      repeat
        if Pos('xopy', Lowercase(FindRec.Name)) > 0 then
          if DeleteFile(AddBackslash(SendToDir) + FindRec.Name) then Changed := True;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
  if Changed then
    SHChangeNotifyPath($00001000, $0005, SendToDir, 0);
end;

procedure RemoveAllXoPySendToEntries();
var
  SendToDir, ProfileSendToDir: String;
begin
  SendToDir := ExpandConstant('{sendto}');
  ProfileSendToDir := ExpandConstant('{userappdata}\Microsoft\Windows\SendTo');
  RemoveXoPySendToEntries(SendToDir);
  RemoveXoPySendToEntries(ProfileSendToDir);
  SHChangeNotify($08000000, 0, 0, 0);
end;

// Si el Explorador conserva la DLL cargada, se reinicia ANTES de copiar archivos.
// Renombrarla es la prueba fiable: si se puede renombrar, no está bloqueada.
// Borra los XoPyShell.dll.old que dejó una desinstalación anterior (o un borrado
// programado para el arranque). Se hace con RemoveDir/DeleteFile directos: sin bucles.
procedure RepeatDeleteOld(const Dir: String);
begin
  if not DirExists(Dir) then exit;
  DeleteFile(Dir + '\XoPyShell.dll.old');
  DeleteFile(Dir + '\XoPyShell.dll.probe');
end;

// ¿El Explorador tenía cargada la DLL vieja? Si es así, el menú del botón derecho sigue
// enseñando el texto ANTIGUO («Pegar  (XoPy)») hasta que el Explorador se reinicia: el
// código ya está en su memoria y cambiar el archivo en el disco no lo toca. Es el motivo
// de que un arreglo del menú no se notara después de actualizar.
var
  ShellWasLoaded: Boolean;

procedure ReleaseShellExtensionQuietly();
var
  DllPath, TempOld: String;
begin
  // Restos .old de una desinstalación anterior que Windows programó para el arranque.
  RepeatDeleteOld(ExpandConstant('{app}'));
  DllPath := ExpandConstant('{app}\XoPyShell.dll');
  if not FileExists(DllPath) then exit;

  // 1) Si se puede borrar, el Explorador no la tiene cargada y no hay nada más que hacer.
  if DeleteFile(DllPath) then exit;

  ShellWasLoaded := True;

  // 2) Está en uso. Windows NO deja BORRAR un DLL mapeado, pero SÍ deja RENOMBRARLO: se
  //    aparta a la carpeta temporal para que el archivo nuevo se escriba en una ruta libre.
  //    Así no hace falta restartreplace y el instalador NO pide reiniciar el equipo.
  TempOld := ExpandConstant('{tmp}\XoPyShell-anterior.dll');
  if RenameFile(DllPath, TempOld) then
  begin
    Log('XoPyShell.dll estaba en uso: apartada a la carpeta temporal.');
    exit;
  end;

  // 3) Si el temporal está en otra unidad, se aparta dentro de la misma carpeta y se
  //    programa su borrado para el próximo arranque (sin avisos ni reinicio forzado).
  if RenameFile(DllPath, DllPath + '.old') then
  begin
    MoveFileEx(DllPath + '.old', '', $4);
    Log('XoPyShell.dll estaba en uso: renombrada y marcada para borrarse al reiniciar.');
    exit;
  end;

  // 4) Último recurso: lo resuelve restartreplace. NUNCA se cierra el Explorador.
  Log('XoPyShell.dll sigue bloqueada: se sustituirá en el próximo arranque.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    // Se desregistra y se libera la DLL antes de que se copien los archivos nuevos.
    UnregisterShellExtension();
    ReleaseShellExtensionQuietly();
  end;
  if CurStep = ssPostInstall then
  begin
    // Avisar al shell basta para que APAREZCA la entrada nueva...
    SHChangeNotify($8000000, 0, 0, 0);
    Log('Integración con el Explorador refrescada.');

    // ...pero NO para cambiar una entrada que ya estaba: el Explorador conserva en memoria
    // la DLL anterior y seguiría enseñando su texto viejo («Pegar  (XoPy)») hasta cerrar la
    // sesión. Si la DLL estaba cargada, el cambio se ve al iniciar sesión de nuevo: no se
    // reinicia ni se mata el Explorador.
    if ShellWasLoaded then
    begin
      // XoPy NO mata ni reinicia el Explorador (lo dice el README): el menú nuevo aparece al iniciar sesión.
      Log('La extensión del Explorador estaba en uso: el menú nuevo aparecerá al iniciar sesión de nuevo.');
      if not WizardSilent() then
        MsgBox('XoPy ha actualizado el menú del botón derecho del Explorador. Para que el cambio se vea, ' +
               'cierra la sesión o reinicia el equipo; XoPy no reinicia el Explorador.', mbInformation, MB_OK);
    end;
  end;
end;

// Pregunta antes de cerrar XoPy si está abierto. Antes se mataba sin avisar, aunque hubiera
// una copia en curso. Si el usuario dice que no, la instalación o desinstalación se cancela.
// Las copias interrumpidas se reanudan después desde su último trozo.
function XoPyEnEjecucion(): Boolean;
var
  Code: Integer;
begin
  Code := 1;
  // find devuelve 0 solo si XoPy aparece en la lista de procesos.
  Exec(ExpandConstant('{sys}\cmd.exe'),
       '/c tasklist /FI "IMAGENAME eq XoPy.exe" /NH | find /I "XoPy.exe" >nul', '', SW_HIDE,
       ewWaitUntilTerminated, Code);
  Result := (Code = 0);
end;

// Pregunta antes de cerrar XoPy si está abierto. Si el usuario dice que no, se cancela.
// Primero se pide el cierre NORMAL (WM_CLOSE): XoPy guarda ajustes e historial y deja las
// copias en curso para reanudarlas. Solo si no sale en 10 segundos se fuerza.
function StopXoPyAsking(Question: String): Boolean;
var
  Code: Integer;
  I: Integer;
begin
  Result := True;
  if XoPyEnEjecucion() then
  begin
    if MsgBox(Question, mbConfirmation, MB_YESNO) = IDYES then
    begin
      Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM XoPy.exe', '', SW_HIDE,
           ewWaitUntilTerminated, Code);
      for I := 1 to 20 do
      begin
        if not XoPyEnEjecucion() then break;
        Sleep(500);
      end;
      // Sin cierre limpio en 10 s puede que XoPy esté copiando: no se fuerza sin preguntar.
      if XoPyEnEjecucion() then
        if MsgBox('XoPy no ha cerrado en 10 segundos. Puede que esté copiando. Si lo fuerzas, las copias en curso se interrumpen (las que tengan un trozo guardado se pueden reanudar después). ¿Forzar el cierre?', mbConfirmation, MB_YESNO) = IDYES then
          Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM XoPy.exe /F', '', SW_HIDE,
               ewWaitUntilTerminated, Code)
        else
          Result := False;
    end
    else
      Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Dir: String;
  Existia: Boolean;
begin
  Dir := ExpandConstant('{app}');
  Existia := DirExists(Dir);
  if not DirEsSegura(Dir) then
  begin
    Result := 'Carpeta no permitida: ' + Dir + '. Elige una carpeta de Archivos de programa.';
    Exit;
  end;
  if not CarpetaSegura(Dir) then
  begin
    Result := MensajeCarpetaNoSegura();
    Exit;
  end;
  if not Existia then
  begin
    if not CrearCarpetaRestringida(Dir) then
    begin
      Result := 'No se pudo crear la carpeta de instalación con permisos restringidos: ' + Dir;
      Exit;
    end;
    // Se comprueba la carpeta recién creada: si algo la hizo escribible, no se instala.
    if not CarpetaSegura(Dir) then
    begin
      Result := MensajeCarpetaNoSegura();
      Exit;
    end;
  end;
  if not StopXoPyAsking('XoPy está abierto. Si tiene copias en curso se interrumpirán (las que tengan un trozo guardado se pueden reanudar después). ¿Cerrarlo para instalar?') then
    Result := 'Instalación cancelada: cierra XoPy o espera a que terminen sus copias y vuelve a intentarlo.'
  else
  begin
    UnregisterShellExtension();
    Result := '';
  end;
end;

// Claves que XoPy escribe en tiempo de ejecución (no las crea el instalador) y los menús
// contextuales de versiones anteriores. XoPy los borra al arrancar, pero si el usuario
// desinstala sin haber abierto la versión nueva, se quedaban en el registro (HKCU).
procedure RemoveRuntimeRegistry();
begin
  // Indicador «copiador predeterminado» (HKCU\Software\XoPy, lo escribe la app).
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\XoPy');
  // Menús contextuales de archivos y carpetas de versiones anteriores.
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\XoPyCopy');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\XoPyCopyTo');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\XoPyMove');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\XoPyMoveTo');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\XoPyVerify');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shellex\ContextMenuHandlers\XoPyPaste');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\XoPyCopy');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\XoPyCopyTo');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\XoPyMove');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\XoPyMoveTo');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\XoPyVerify');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\Background\shell\XoPyPaste');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\Background\shell\XoPyOpen');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\Background\shellex\ContextMenuHandlers\XoPyPaste');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shellex\ContextMenuHandlers\XoPyPaste');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\DesktopBackground\shellex\ContextMenuHandlers\XoPyPaste');
  // Manejador de arrastrar y soltar («copiar» en vez del Explorador): se registra en tres sitios.
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shellex\DragDropHandlers\XoPyCopier');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Drive\shellex\DragDropHandlers\XoPyCopier');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Folder\shellex\DragDropHandlers\XoPyCopier');
  // Clase COM de la extensión «Pegar» (por si la DLL ya no se pudo desregistrar).
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\CLSID\' + CLSID_XoPy);
  // Clave de «Aplicaciones registradas» (la crea la app y el instalador).
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Microsoft\Windows\CurrentVersion\App Paths\XoPy.exe');
end;

function InitializeUninstall(): Boolean;
begin
  // Sin esto la desinstalación avisaba «Algunos elementos no pudieron eliminarse»: XoPy
  // seguía en la bandeja con XoPy.exe y XoPyShell.dll cargados, y el Explorador mantenía
  // la DLL de la extensión «Pegar». Se pregunta, se desregistra, se cierran los procesos y se espera.
  Result := StopXoPyAsking('XoPy está abierto. Si tiene copias en curso se interrumpirán. ¿Cerrarlo para desinstalar?');
  if not Result then exit;
  UnregisterShellExtension();
  Sleep(600);
end;

procedure RemoveAutoStartTask();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN XoPyInicio /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  AppDir: String;
  DataDir: String;
  DllPath: String;
  TempOld: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    AppDir := ExpandConstant('{app}');
    if not SafeToDeleteAppDir(AppDir) then
    begin
      // No es la carpeta de XoPy: nunca se borra. (El resto de la limpieza sigue igual.)
      AppDir := '';
    end;
  end;
  if (CurUninstallStep = usUninstall) and (AppDir <> '') then
  begin
    // La causa real de «Algunos elementos no pudieron eliminarse» era XoPyShell.dll: el
    // Explorador la mantiene cargada y Windows no deja borrarla. Se desregistra primero
    // (para que deje de pedirla) y, si sigue bloqueada, se renombra y se mueve a %TEMP% o
    // se programa su borrado al reiniciar. NUNCA se cierra el Explorador.
    UnregisterShellExtension();
    DllPath := AppDir + '\XoPyShell.dll';
    // La DLL solo se puede borrar si el Explorador ya la soltó. Se intenta en varios
    // pasos y, si sigue en uso, se programa su borrado para el próximo arranque, que es
    // lo que hace Windows: así no queda el aviso de «elementos que no se pudieron eliminar».
    if FileExists(DllPath) and not DeleteFile(DllPath) then
    begin
      // Windows NO permite borrar un DLL que el Explorador tiene mapeado… pero SÍ permite
      // RENOMBRARLO (el nombre es solo una entrada del directorio; los datos siguen en uso).
      // Renombrar y borrar es la forma fiable de que la carpeta quede vacía sin reiniciar.
      if not RenameFile(DllPath, DllPath + '.old') then
      begin
        // NO se mata el Explorador: se deja para que se sustituya al reiniciar.
        MoveFileEx(DllPath, '', $4);
      end;
      // El .old aún está mapeado por el Explorador, así que tampoco se puede borrar. La
      // solución es la misma que ya funcionó para renombrar el DLL: se mueve a %TEMP% (fuera
      // de {app}) y allí se borra o se deja para el próximo arranque. Así {app} queda vacía.
      if FileExists(DllPath + '.old') then
      begin
        if not DeleteFile(DllPath + '.old') then
        begin
          TempOld := ExpandConstant('{tmp}\XoPyShell.dll.old');
          DeleteFile(TempOld);
          if MoveFileEx(DllPath + '.old', TempOld, 0) then
          begin
            if not DeleteFile(TempOld) then MoveFileEx(TempOld, '', $4);
          end
          else
            MoveFileEx(DllPath + '.old', '', $4);
        end;
      end
      else if FileExists(DllPath) then
        MoveFileEx(DllPath, '', $4);
    end;
    DelTree(AppDir, True, True, True);
    // El propio desinstalador (unins000.exe) sigue en ejecución dentro de {app}: se mueve a
    // %TEMP% igual que la DLL para que la carpeta quede realmente vacía ahora, sin esperar
    // al reinicio.
    if FileExists(AppDir + '\unins000.exe') then
    begin
      TempOld := ExpandConstant('{tmp}\unins000.exe');
      DeleteFile(TempOld);
      MoveFileEx(AppDir + '\unins000.exe', TempOld, 0);
    end;
    DeleteFile(AppDir + '\unins000.dat');
    DelTree(AppDir, True, True, True);
    if DirExists(AppDir) then
      // Último recurso: la carpeta se borra al arrancar si algún archivo seguía mapeado.
      MoveFileEx(AppDir, '', $4);
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    // Datos del usuario: ajustes, historial, última cola y registro. Quedaban en
    // %LOCALAPPDATA%\XoPy tras desinstalar y son «elementos que no se pudieron eliminar».
    DataDir := ExpandConstant('{localappdata}\XoPy');
    DelTree(DataDir, True, True, True);
    // Restos de la integración con el Explorador que no dependen de {app}.
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shellex\ContextMenuHandlers\XoPyPaste');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\DesktopBackground\shellex\ContextMenuHandlers\XoPyPaste');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved', CLSID_XoPy);
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'XoPy');
    // Windows guarda aparte si el usuario desactivó la entrada desde «Inicio»: también se borra.
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', 'XoPy');
    RemoveAutoStartTask();
    RegDeleteKeyIfEmpty(HKCU, 'Software\Microsoft\Windows\CurrentVersion\App Paths\XoPy.exe');
    // «Enviar a → XoPy»: la búsqueda por nombre borra también accesos obsoletos, no solo
    // el XoPy.lnk que crea la versión actual. Se revisan las dos rutas posibles del perfil.
    RemoveAllXoPySendToEntries();
    // Claves de la app en tiempo de ejecución y menús de versiones anteriores.
    RemoveRuntimeRegistry();
    // NO se lanza explorer.exe: abriría una ventana nueva («Este equipo») al desinstalar.
  end;
end;

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
; EL ACCESO DE «ENVIAR A» SE VA CON EL PROGRAMA. Lo crea XoPy al arrancar (en
; %APPDATA%\Microsoft\Windows\SendTo) y hasta ahora se quedaba ahí después de
; desinstalar: el usuario seguía viendo «XoPy» en «Enviar a» sin tener XoPy.
Type: files; Name: "{sendto}\XoPy.lnk"
Type: files; Name: "{sendto}\*XoPy*.lnk"
Type: files; Name: "{userappdata}\Microsoft\Windows\SendTo\*XoPy*.lnk"
