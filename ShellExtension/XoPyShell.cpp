#define UNICODE
#define _UNICODE
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <mutex>
#include <shlobj.h>
#include <shlguid.h>
#include <shellapi.h>
#include <strsafe.h>
#include <string>
#include <vector>
#include <new>
#include <wchar.h>
#include "ListaArchivos.h"
#include "RegistroCom.h"

// El icono del menú necesita GDI (CreateDIBSection, SelectObject, DeleteDC…). Se declara
// aquí además de en la línea de enlazado para que cualquier compilación local funcione.
#pragma comment(lib, "gdi32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "shell32.lib")

// Classic Windows Explorer context-menu handler. It contributes exactly one verb,
// captioned "Pegar con XoPy" with its own icon, and forwards the selected folder to XoPy.
static const CLSID CLSID_XoPyPaste = { 0x3b1e92a7, 0x7ad6, 0x4e71, {0xa2,0x18,0x75,0x44,0x9c,0xe1,0x30,0x61} };
static HINSTANCE g_module = nullptr;
static long g_objects = 0;

// Adaptador de E/S de la lista para la API de Windows. Los fallos se anotan con OutputDebugString
// (visibles con DebugView): esta DLL vive dentro del Explorador y no escribe en el registro de sucesos.
struct WinListaApi
{
    using Handle = HANDLE;

    bool CrearTemporal(std::wstring& ruta)
    {
        wchar_t folder[MAX_PATH] = {};
        if (!GetTempPathW(MAX_PATH, folder)) return false;
        wchar_t file[MAX_PATH] = {};
        if (!GetTempFileNameW(folder, L"xop", 0, file)) return false;
        ruta = file;
        return true;
    }

    bool Abrir(const std::wstring& ruta, HANDLE& h)
    {
        h = CreateFileW(ruta.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_TEMPORARY, nullptr);
        return h != INVALID_HANDLE_VALUE;
    }

    bool Escribir(HANDLE h, const void* datos, std::size_t n)
    {
        return XoPyLista::EscribirTodo(
            [h](const void* p, DWORD cuantos, DWORD* escritos) { return WriteFile(h, p, cuantos, escritos, nullptr) != FALSE; },
            datos, n);
    }

    bool Cerrar(HANDLE h) { return CloseHandle(h) != FALSE; }

    void Borrar(const std::wstring& ruta) { DeleteFileW(ruta.c_str()); }

    bool Utf8(const std::wstring& ruta, std::string& salida)
    {
        const int bytes = WideCharToMultiByte(CP_UTF8, 0, ruta.c_str(), -1, nullptr, 0, nullptr, nullptr);
        if (bytes <= 0) return false;
        // Búfer con sitio para el cero final (&buffer[0] y no .data(): el compilador usa C++14 por omisión).
        std::vector<char> buffer(static_cast<size_t>(bytes), '\0');
        if (WideCharToMultiByte(CP_UTF8, 0, ruta.c_str(), -1, &buffer[0], bytes, nullptr, nullptr) <= 0) return false;
        salida.assign(&buffer[0]);
        return true;
    }

    void Registrar(const wchar_t* motivo)
    {
        wchar_t linea[512] = {};
        StringCchPrintfW(linea, 512, L"XoPyShell: %ls (error de Windows %lu)\n", motivo, GetLastError());
        OutputDebugStringW(linea);
    }
};

// Lee «App Paths\XoPy.exe» de un hive. Búfer propio por llamada: antes se usaba un MAX_PATH fijo (una ruta
// más larga fallaba en silencio) y el tamaño de la primera lectura se reutilizaba en la segunda.
static bool ReadAppPathFrom(HKEY hive, std::wstring& salida)
{
    std::vector<wchar_t> value(32768, L'\0');
    DWORD bytes = static_cast<DWORD>(value.size() * sizeof(wchar_t));
    const LSTATUS estado = RegGetValueW(hive,
        L"Software\\Microsoft\\Windows\\CurrentVersion\\App Paths\\XoPy.exe",
        nullptr, RRF_RT_REG_SZ, nullptr, value.data(), &bytes);
    if (estado != ERROR_SUCCESS || value[0] == L'\0') return false;
    salida.assign(value.data());
    return true;
}

static std::wstring ReadAppPath()
{
    std::wstring ruta;
    if (ReadAppPathFrom(HKEY_CURRENT_USER, ruta)) return ruta;
    if (ReadAppPathFrom(HKEY_LOCAL_MACHINE, ruta)) return ruta;
    wchar_t programFiles[MAX_PATH] = {};
    if (GetEnvironmentVariableW(L"ProgramFiles", programFiles, MAX_PATH)) {
        std::wstring candidate = programFiles;
        candidate += L"\\XoPy\\XoPy.exe";
        if (GetFileAttributesW(candidate.c_str()) != INVALID_FILE_ATTRIBUTES) return candidate;
    }
    return L"";
}

// Convierte un HICON en HBITMAP de 32 bits con alfa: es lo que acepta el menú contextual.
static HBITMAP IconToBitmap(HICON icon, int size);
static HBITMAP g_menuBitmap = nullptr;

static HBITMAP MenuBitmap(const wchar_t* iconPath)
{
    static std::once_flag once;
    std::call_once(once, [iconPath]() {
        HICON icon = nullptr;
        if (ExtractIconExW(iconPath, 0, nullptr, &icon, 1) > 0 && icon)
        {
            g_menuBitmap = IconToBitmap(icon, 16);
            DestroyIcon(icon);
        }
    });
    return g_menuBitmap;
}

static HBITMAP IconToBitmap(HICON icon, int size)
{
    BITMAPINFO info = {};
    info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth = size;
    info.bmiHeader.biHeight = -size; // negativo: de arriba abajo
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HDC screen = GetDC(nullptr);
    HDC memory = CreateCompatibleDC(screen);
    HBITMAP bitmap = CreateDIBSection(screen, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (bitmap && memory && bits)
    {
        HGDIOBJ previous = SelectObject(memory, bitmap);
        DrawIconEx(memory, 0, 0, icon, size, size, 0, nullptr, DI_NORMAL);
        SelectObject(memory, previous);
    }
    else if (bitmap) { DeleteObject(bitmap); bitmap = nullptr; }
    if (memory) DeleteDC(memory);
    if (screen) ReleaseDC(nullptr, screen);
    return bitmap;
}

// ¿Está XoPy puesto como gestor de copias predeterminado? Lo escribe la propia aplicación
// al guardar las preferencias. Si no se puede leer, se responde que NO: nunca se toca el
// menú de Windows «por si acaso».
static bool IsDefaultCopier()
{
    DWORD value = 0;
    DWORD size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\XoPy", L"DefaultCopier",
                     RRF_RT_REG_DWORD, nullptr, &value, &size) == ERROR_SUCCESS) return value != 0;
    return false;
}

// Busca el «Pegar» que pone Windows en el menú. Se compara el texto sin el & del acelerador
// y sin puntos suspensivos, y se descartan «Pegar acceso directo» y los de otros programas.
static int FindNativePaste(HMENU menu)
{
    const int count = GetMenuItemCount(menu);
    for (int i = 0; i < count; ++i)
    {
        wchar_t text[128] = {};
        if (GetMenuStringW(menu, static_cast<UINT>(i), text, 128, MF_BYPOSITION) <= 0) continue;
        std::wstring clean;
        for (wchar_t c : std::wstring(text))
        {
            if (c == L'&') continue;
            if (c == L'\t') break;   // el atajo («Ctrl+V») va detrás de una tabulación
            clean += c;
        }
        while (!clean.empty() && (clean.back() == L' ' || clean.back() == L'.')) clean.pop_back();
        if (_wcsicmp(clean.c_str(), L"Pegar") == 0 || _wcsicmp(clean.c_str(), L"Paste") == 0) return i;
    }
    return -1;
}

// Entrecomillado SEGÚN LAS REGLAS DE WINDOWS. Una carpeta que acaba en barra («E:\») se
// entregaba como «"E:\"»: esa barra final escapa la comilla de cierre, así que el programa
// recibía un único argumento con TODA la línea pegada dentro («E:" --lista C:\...tmp») y
// contestaba «Carpeta de destino no válida». Las barras que van justo antes de una comilla
// —incluida la de cierre— hay que doblarlas.
static std::wstring Quote(const std::wstring& value)
{
    std::wstring out = L"\"";
    size_t slashes = 0;
    for (wchar_t c : value)
    {
        if (c == L'\\') { slashes++; out += c; continue; }
        if (c == L'\"') { out.append(slashes + 1, L'\\'); out += c; }
        else out += c;
        slashes = 0;
    }
    out.append(slashes, L'\\');
    out += L'\"';
    return out;
}

// true si la carpeta es el Escritorio del usuario (y no otra carpeta virtual).
static bool IsDesktopFolder(PCIDLIST_ABSOLUTE folder)
{
    PIDLIST_ABSOLUTE desktop = nullptr;
    if (FAILED(SHGetSpecialFolderLocation(nullptr, CSIDL_DESKTOPDIRECTORY, &desktop)) || !desktop) return false;
    const bool same = ILIsEqual(folder, desktop) != FALSE;
    CoTaskMemFree(desktop);
    return same;
}

class XoPyPasteHandler final : public IShellExtInit, public IContextMenu
{
public:
    XoPyPasteHandler() { InterlockedIncrement(&g_objects); }
    ~XoPyPasteHandler() { InterlockedDecrement(&g_objects); }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IShellExtInit)) *out = static_cast<IShellExtInit*>(this);
        else if (IsEqualIID(iid, IID_IContextMenu)) *out = static_cast<IContextMenu*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&refs_)); }
    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG left = static_cast<ULONG>(InterlockedDecrement(&refs_));
        if (!left) delete this;
        return left;
    }

    HRESULT STDMETHODCALLTYPE Initialize(PCIDLIST_ABSOLUTE folder, IDataObject* selection, HKEY) override
    {
        // Nada de excepciones de C++ hacia Explorer.exe: cualquier fallo se devuelve como HRESULT.
        try { return InitializeImpl(folder, selection, nullptr); }
        catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
        catch (...) { return E_FAIL; }
    }

    HRESULT InitializeImpl(PCIDLIST_ABSOLUTE folder, IDataObject* selection, HKEY)
    {
        // Buffer de rutas largas (hasta 32 767 caracteres). Con MAX_PATH (260) una ruta más larga
        // se truncaba y XoPy copiaba a una carpeta que no era la elegida.
        std::vector<wchar_t> pathBuffer(32768, L'\0');
        wchar_t* path = pathBuffer.data();
        destination_.clear();
        // OJO con esta comprobación: antes decía «if (!folder || !path[0])» y path acababa
        // de inicializarse a ceros, así que SIEMPRE salía por aquí con E_INVALIDARG. Es
        // decir: la entrada «Pegar con XoPy» no llegaba a aparecer nunca y el usuario
        // acababa pulsando el «Pegar» de Windows. Ese era el fallo de «al tocar pegar lo
        // hace el copiador de Windows».
        //
        // Y NO se puede salir cuando «folder» viene vacío: al hacer clic derecho SOBRE una
        // carpeta (no dentro de ella) Windows no manda carpeta y la carpeta elegida llega
        // en el objeto de datos. Ese caso se resuelve más abajo.
        if (folder)
        {
            // El escritorio no es una ruta normal: su carpeta de sistema es la de escritorio
            // del usuario. Sin esto, pegar en el escritorio no mostraba «Pegar» y seguía
            // copiando Windows.
            // SOLO carpetas con ruta real. Antes, si la carpeta era VIRTUAL (Este equipo, Panel de control,
            // Papelera…) no tenía ruta y se pegaba en el Escritorio sin avisar. Ahora la carpeta virtual no
            // ofrece «Pegar con XoPy». El Escritorio sí se acepta, pero solo si es de verdad el Escritorio.
            if (SHGetPathFromIDListEx(folder, path, 32768, GPFIDL_DEFAULT) && path[0]) destination_ = path;
            else if (IsDesktopFolder(folder)
                     && SHGetSpecialFolderPathW(nullptr, path, CSIDL_DESKTOPDIRECTORY, FALSE) && path[0])
                destination_ = path;
        }
        // LO QUE VIENE EN EL OBJETO DE DATOS. Son dos situaciones distintas:
        //   · menú contextual sobre una carpeta → es la carpeta elegida (el destino)
        //   · ARRASTRAR Y SOLTAR               → son los archivos que se sueltan (el origen)
        // Esto último es lo que hace un copiador clásico: se registra como manejador de
        // arrastrar-soltar y ahí es donde se le quita el trabajo al copiador de Windows.
        sources_.clear();
        dragDrop_ = false;
        if (selection)
        {
            FORMATETC format = { CF_HDROP, nullptr, DVASPECT_CONTENT, -1, TYMED_HGLOBAL };
            STGMEDIUM medium = {};
            if (SUCCEEDED(selection->GetData(&format, &medium)))
            {
                auto drop = reinterpret_cast<HDROP>(medium.hGlobal);
                const UINT count = DragQueryFileW(drop, 0xFFFFFFFF, nullptr, 0);
                for (UINT i = 0; i < count; ++i)
                {
                    // 3.2.6: búfer del tamaño exacto de CADA ruta (antes 64 KB por archivo: arrastrar 10.000 archivos
                    // reservaba y limpiaba 640 MB dentro de explorer.exe).
                    const UINT length = DragQueryFileW(drop, i, nullptr, 0);
                    if (length == 0) continue;
                    std::vector<wchar_t> itemBuffer(static_cast<size_t>(length) + 1, L'\0');
                    if (DragQueryFileW(drop, i, itemBuffer.data(), length + 1) && itemBuffer[0]) sources_.push_back(itemBuffer.data());
                }
                ReleaseStgMedium(&medium);
            }
        }

        if (!destination_.empty() && !sources_.empty())
        {
            // Carpeta de destino + archivos: es un arrastre soltado encima.
            dragDrop_ = true;
        }
        else if (destination_.empty() && sources_.size() == 1)
        {
            // Clic derecho sobre una carpeta: esa carpeta es el destino del pegado.
            const DWORD attrs = GetFileAttributesW(sources_[0].c_str());
            if (attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
                destination_ = sources_[0];
            sources_.clear();
        }
        else if (destination_.empty())
        {
            sources_.clear();
        }
        return destination_.empty() ? E_INVALIDARG : S_OK;
    }

    /// Escribe la lista de archivos en un archivo temporal UTF-8 y devuelve su ruta: una
    /// carpeta con miles de archivos no cabe en una línea de comandos.
    /// AUDITORÍA 3.1.3 (P1 5): o se escribe TODO y se cierra bien, o devuelve cadena vacía y borra el temporal.
    /// La lógica está en ListaArchivos.h (probada en ShellExtension/tests).
    std::wstring WriteListFile() const
    {
        WinListaApi api;
        return XoPyLista::EscribirLista(api, sources_);
    }

    HRESULT Launch(const std::wstring& args) const
    {
        const std::wstring exe = ReadAppPath();
        // NUNCA un cuadro de diálogo desde aquí: este código se ejecuta DENTRO del
        // Explorador y un modal suyo puede dejar el escritorio bloqueado.
        if (exe.empty()) return HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND);
        SHELLEXECUTEINFOW launch = {};
        launch.cbSize = sizeof(launch);
        launch.fMask = SEE_MASK_FLAG_NO_UI;
        launch.lpVerb = L"open";
        launch.lpFile = exe.c_str();
        launch.lpParameters = args.c_str();
        launch.nShow = SW_SHOWNORMAL;
        if (!ShellExecuteExW(&launch)) return HRESULT_FROM_WIN32(GetLastError());
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE QueryContextMenu(HMENU menu, UINT index, UINT first, UINT last, UINT flags) override
    {
        // Nada de excepciones de C++ hacia Explorer.exe: cualquier fallo se devuelve como HRESULT.
        try { return QueryContextMenuImpl(menu, index, first, last, flags); }
        catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
        catch (...) { return E_FAIL; }
    }

    /// ¿Todos los orígenes están en el mismo volumen que la carpeta de destino? Si no se puede saber: NO.
    bool MismoVolumenTodos() const
    {
        wchar_t destino[MAX_PATH + 1] = {};
        if (!GetVolumePathNameW(destination_.c_str(), destino, MAX_PATH + 1)) return false;
        for (const auto& origen : sources_)
        {
            wchar_t volumen[MAX_PATH + 1] = {};
            if (!GetVolumePathNameW(origen.c_str(), volumen, MAX_PATH + 1)) return false;
            if (_wcsicmp(volumen, destino) != 0) return false;
        }
        return true;
    }

    HRESULT QueryContextMenuImpl(HMENU menu, UINT index, UINT first, UINT last, UINT flags)
    {
        if ((flags & CMF_DEFAULTONLY) || first > last || destination_.empty()) return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);

        // ---- ARRASTRAR Y SOLTAR ----------------------------
        // Windows construye este menú TAMBIÉN cuando se suelta con el botón izquierdo (y
        // al pegar en el Explorador): monta el menú, mira cuál es el elemento
        // predeterminado y lo ejecuta sin enseñarlo. Si el predeterminado es el nuestro,
        // la copia la hace XoPy en lugar del copiador de Windows. Eso es exactamente lo
        // que lleva usándose desde hace muchos años.
        if (dragDrop_)
        {
            // 3.2.2: soltar dentro del MISMO volumen lo hace Windows. Ninguna opción de XoPy (antes «Mover aquí con
            // XoPy» quedaba como predeterminada y el arrastre pasaba por XoPy, con su aviso).
            if (!sources_.empty() && MismoVolumenTodos())
                return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);
            // XoPy NO crea accesos directos: se quita «Crear accesos directos aquí» del menú de soltar
            // (antes, al soltar archivos o carpetas sobre una carpeta, Windows podía dejar un acceso dentro).
            RemoveShortcutDropItems(menu);
            InsertMenuW(menu, index, MF_BYPOSITION | MF_STRING, first + kCmdCopyHere, L"Copiar aquí con XoPy");
            InsertMenuW(menu, index + 1, MF_BYPOSITION | MF_STRING, first + kCmdMoveHere, L"Mover aquí con XoPy");
            if (IsDefaultCopier())
            {
                // Por defecto MOVER (es lo que se quiere al soltar sobre una carpeta). Solo se copia si
                // Windows había elegido copiar. Si el predeterminado era el acceso directo (ya quitado),
                // o no había ninguno, se mueve.
                const int previous = GetMenuDefaultItem(menu, FALSE, 0);
                wchar_t text[128] = {};
                bool copy = false;
                if (previous >= 0 && GetMenuStringW(menu, static_cast<UINT>(previous), text, 128, MF_BYCOMMAND) > 0)
                {
                    const std::wstring label = text;
                    copy = label.find(L"Copiar") != std::wstring::npos || label.find(L"Copy") != std::wstring::npos;
                }
                SetMenuDefaultItem(menu, first + (copy ? kCmdCopyHere : kCmdMoveHere), FALSE);
            }
            // Valor de retorno = desplazamiento del último comando añadido + 1 (aquí 2 elementos: 0 y 1).
            return MAKE_HRESULT(SEVERITY_SUCCESS, 0, kCmdMoveHere + 1);
        }
        // ------------------------------------------------------------------------------

        // Sin archivos en el portapapeles no hay nada que pegar. La entrada se llama
        // «Pegar» a secas y se reconoce POR EL ICONO de XoPy: el «(XoPy)» entre paréntesis
        // que llevaba antes sobraba y afeaba el menú del Explorador.
        if (!IsClipboardFormatAvailable(CF_HDROP)) return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);

        // SI XOPY ES EL GESTOR DE COPIAS PREDETERMINADO, el «Pegar» de Windows se quita del
        // menú y el de XoPy ocupa su sitio: pulsar «Pegar» copia con XoPy, que es lo que el
        // usuario espera al marcar esa casilla. Sin el ajuste puesto, el de Windows se
        // queda donde está y XoPy solo añade su entrada.
        const bool replaceNative = IsDefaultCopier();
        UINT insertAt = index;
        if (replaceNative)
        {
            const int nativePaste = FindNativePaste(menu);
            if (nativePaste >= 0)
            {
                insertAt = static_cast<UINT>(nativePaste);
                DeleteMenu(menu, static_cast<UINT>(nativePaste), MF_BYPOSITION);
            }
        }
        // El texto es «Pegar», sin paréntesis ni coletillas: lo que distingue a esta
        // entrada es el icono de XoPy que se le pone justo debajo. Cuando XoPy NO es el
        // copiador predeterminado, el «Pegar» de Windows sigue en el menú, así que la
        // entrada se llama «Pegar con XoPy» para que no haya dos «Pegar» iguales.
        if (!InsertMenuW(menu, insertAt, MF_BYPOSITION | MF_STRING, first + kCmdPaste,
                         replaceNative ? L"Pegar" : L"Pegar con XoPy"))
            return HRESULT_FROM_WIN32(GetLastError());
        // Icono de la aplicación junto al texto (si se puede cargar; si no, el texto basta).
        wchar_t iconPath[MAX_PATH] = {};
        const std::wstring exe = ReadAppPath();
        if (!exe.empty())
        {
            StringCchCopyW(iconPath, MAX_PATH, exe.c_str());
            MENUITEMINFOW item = {};
            item.cbSize = sizeof(item);
            item.fMask = MIIM_BITMAP;
            // El mapa de bits se cachea: QueryContextMenu se llama cada vez que se abre el
            // menú y crear uno nuevo por vez filtraba recursos GDI. Un .exe NUNCA se puede
            // cargar con LoadImage/IMAGE_BITMAP (eso devolvía siempre NULL y además el
            // ExtractIconEx «grande» podía venir vacío): se pide solo el icono pequeño.
            // 3.2.6: inicialización segura (static local, una sola vez, aunque haya dos hilos) y liberación en
            // DllMain (antes la comprobación «intentado» no era segura entre hilos y el HBITMAP no se destruía).
            const HBITMAP s_bitmap = MenuBitmap(iconPath);
            if (s_bitmap) { item.hbmpItem = s_bitmap; SetMenuItemInfoW(menu, first + kCmdPaste, FALSE, &item); }
        }
        return MAKE_HRESULT(SEVERITY_SUCCESS, 0, kCmdPaste + 1);
    }

    /// Quita del menú de soltar las entradas de «crear acceso directo» (en cualquier idioma: el texto
    /// trae «acceso directo», «accesos directos» o «shortcut»).
    static void RemoveShortcutDropItems(HMENU menu)
    {
        const int count = GetMenuItemCount(menu);
        for (int i = count - 1; i >= 0; --i)
        {
            wchar_t text[256] = {};
            if (GetMenuStringW(menu, static_cast<UINT>(i), text, 256, MF_BYPOSITION) <= 0) continue;
            const std::wstring label = text;
            if (label.find(L"acceso directo") != std::wstring::npos
                || label.find(L"accesos directos") != std::wstring::npos
                || label.find(L"shortcut") != std::wstring::npos
                || label.find(L"Shortcut") != std::wstring::npos)
                DeleteMenu(menu, static_cast<UINT>(i), MF_BYPOSITION);
        }
    }

    HRESULT STDMETHODCALLTYPE InvokeCommand(LPCMINVOKECOMMANDINFO info) override
    {
        // Nada de excepciones de C++ hacia Explorer.exe: cualquier fallo se devuelve como HRESULT.
        try { return InvokeCommandImpl(info); }
        catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
        catch (...) { return E_FAIL; }
    }

    HRESULT InvokeCommandImpl(LPCMINVOKECOMMANDINFO info)
    {
        if (!info) return E_INVALIDARG;
        if (HIWORD(info->lpVerb) != 0) return E_INVALIDARG;
        const UINT verb = LOWORD(info->lpVerb);

        if (verb == kCmdCopyHere || verb == kCmdMoveHere)
        {
            if (sources_.empty()) return E_FAIL;
            const std::wstring list = WriteListFile();
            if (list.empty()) return E_FAIL;
            std::wstring args = (verb == kCmdMoveHere ? L"--move" : L"--copy");
            args += L" --to " + Quote(destination_) + L" --lista " + Quote(list);
            const HRESULT hr = Launch(args);
            // 3.2.6: si XoPy no arranca, la lista temporal se borra (antes quedaba huérfana en %TEMP%).
            if (FAILED(hr)) DeleteFileW(list.c_str());
            return hr;
        }

        if (verb != kCmdPaste) return E_FAIL;
        // «--paste --replace»: el pegado sustituye al copiador de Windows también aquí.
        return Launch(L"--paste --replace --to " + Quote(destination_));
    }

    HRESULT STDMETHODCALLTYPE GetCommandString(UINT_PTR id, UINT type, UINT*, LPSTR buffer, UINT size) override
    {
        // Nada de excepciones de C++ hacia Explorer.exe: cualquier fallo se devuelve como HRESULT.
        try { return GetCommandStringImpl(id, type, nullptr, buffer, size); }
        catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
        catch (...) { return E_FAIL; }
    }

    HRESULT GetCommandStringImpl(UINT_PTR id, UINT type, UINT* reserved, LPSTR buffer, UINT size)
    {
        (void)reserved;
        // El Explorador pide el texto de la barra de estado; si no se contesta, algunos
        // contextos descartan el elemento entero.
        if (type != GCS_HELPTEXTW || !buffer) return E_NOTIMPL;
        const wchar_t* help = id == kCmdMoveHere ? L"Mover aquí los archivos con XoPy"
            : id == kCmdCopyHere ? L"Copiar aquí los archivos con XoPy"
            : L"Pegar con XoPy los archivos del portapapeles";
        return StringCchCopyW(reinterpret_cast<wchar_t*>(buffer), size, help);
    }

private:
    static const UINT kCmdCopyHere = 0;
    static const UINT kCmdMoveHere = 1;
    static const UINT kCmdPaste = 2;

    volatile long refs_ = 1;
    bool dragDrop_ = false;
    std::wstring destination_;
    std::vector<std::wstring> sources_;
};

class XoPyClassFactory final : public IClassFactory
{
public:
    XoPyClassFactory() { InterlockedIncrement(&g_objects); }
    ~XoPyClassFactory() { InterlockedDecrement(&g_objects); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IClassFactory)) *out = static_cast<IClassFactory*>(this);
        else return E_NOINTERFACE;
        AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&refs_)); }
    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG left = static_cast<ULONG>(InterlockedDecrement(&refs_));
        if (!left) delete this;
        return left;
    }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID iid, void** out) override
    {
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* handler = new (std::nothrow) XoPyPasteHandler();
        if (!handler) return E_OUTOFMEMORY;
        const HRESULT result = handler->QueryInterface(iid, out);
        handler->Release();
        return result;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override
    {
        if (lock) InterlockedIncrement(&g_objects); else InterlockedDecrement(&g_objects);
        return S_OK;
    }
private:
    volatile long refs_ = 1;
};

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, LPVOID* out)
{
    try
    {
        if (!IsEqualCLSID(clsid, CLSID_XoPyPaste)) return CLASS_E_CLASSNOTAVAILABLE;
        auto* factory = new (std::nothrow) XoPyClassFactory();
        if (!factory) return E_OUTOFMEMORY;
        const HRESULT result = factory->QueryInterface(iid, out);
        factory->Release();
        return result;
    }
    catch (...) { return E_UNEXPECTED; }
}

STDAPI DllCanUnloadNow()
{
    return InterlockedCompareExchange(&g_objects, 0, 0) == 0 ? S_OK : S_FALSE;
}

// Registro COM de la extensión. Sin estas dos exportaciones, ni «regsvr32» ni la marca
// «regserver» de Inno Setup podían registrar el CLSID: la integración se anunciaba pero
// Windows seguía usando su copiador. El instalador y XoPy llaman a estas funciones.
static const wchar_t* kClsidText = L"{3B1E92A7-7AD6-4E71-A218-75449CE13061}";

static std::wstring ModulePath()
{
    wchar_t path[MAX_PATH] = {};
    GetModuleFileNameW(g_module, path, MAX_PATH);
    return path;
}

// AUDITORÍA 3.1.3 (P1 6): los fallos se devuelven (antes se ignoraban) y el desregistro borra subclaves
// antes que el padre, quita el valor «Approved» y trata la ausencia como éxito. Lógica en RegistroCom.h.
static HRESULT RegisterServerImpl()
{
    return XoPyReg::Register(HKEY_CURRENT_USER, L"", kClsidText, ModulePath(), L"XoPy Shell Extension");
}

STDAPI DllRegisterServer()
{
    try { return RegisterServerImpl(); }
    catch (...) { return E_FAIL; }
}

STDAPI DllUnregisterServer()
{
    try { return XoPyReg::Unregister(HKEY_CURRENT_USER, L"", kClsidText); }
    catch (...) { return E_FAIL; }
}

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) { g_module = instance; DisableThreadLibraryCalls(instance); }
    if (reason == DLL_PROCESS_DETACH && g_menuBitmap) { DeleteObject(g_menuBitmap); g_menuBitmap = nullptr; }
    return TRUE;
}
