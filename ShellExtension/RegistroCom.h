// Registro COM de XoPyShell.dll (AUDITORÍA 3.1.3, P1 6).
// Cada operación recibe la RAÍZ del registro (HKCU en producción) y un PREFIJO: en producción el prefijo es
// vacío; las pruebas usan una rama aislada (HKCU\Software\XoPyTest\...) para no tocar el registro real.
//
// Reglas:
//  - Registrar: cualquier fallo se devuelve como HRESULT (antes se ignoraban los manejadores de arrastrar y
//    soltar y la aprobación, y DllRegisterServer devolvía S_OK igualmente).
//  - Desregistrar: primero las SUBCLAVES y luego la clave padre (RegDeleteKey no borra claves con subclaves),
//    borra el valor «Approved» y trata la AUSENCIA de cualquier elemento como éxito.
#pragma once

#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstddef>
#include <string>

namespace XoPyReg {

inline HRESULT WriteKey(HKEY root, const std::wstring& subkey, const wchar_t* name, const std::wstring& value)
{
    HKEY key = nullptr;
    LONG r = RegCreateKeyExW(root, subkey.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &key, nullptr);
    if (r != ERROR_SUCCESS) return HRESULT_FROM_WIN32(r);
    const DWORD bytes = static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t));
    r = RegSetValueExW(key, name, 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()), bytes);
    RegCloseKey(key);
    return r == ERROR_SUCCESS ? S_OK : HRESULT_FROM_WIN32(r);
}

// Borra una clave. Que no exista es éxito.
inline HRESULT DeleteKeyTolerant(HKEY root, const std::wstring& subkey)
{
    const LONG r = RegDeleteKeyW(root, subkey.c_str());
    if (r == ERROR_SUCCESS || r == ERROR_FILE_NOT_FOUND || r == ERROR_PATH_NOT_FOUND) return S_OK;
    return HRESULT_FROM_WIN32(r);
}

// Borra un valor. Que no exista (ni su clave) es éxito.
inline HRESULT DeleteValueTolerant(HKEY root, const std::wstring& subkey, const wchar_t* name)
{
    HKEY key = nullptr;
    LONG r = RegOpenKeyExW(root, subkey.c_str(), 0, KEY_SET_VALUE, &key);
    if (r == ERROR_FILE_NOT_FOUND || r == ERROR_PATH_NOT_FOUND) return S_OK;
    if (r != ERROR_SUCCESS) return HRESULT_FROM_WIN32(r);
    r = RegDeleteValueW(key, name);
    RegCloseKey(key);
    if (r == ERROR_SUCCESS || r == ERROR_FILE_NOT_FOUND) return S_OK;
    return HRESULT_FROM_WIN32(r);
}

inline std::wstring ClsidKey(const std::wstring& base, const std::wstring& clsidText)
{
    return base + L"Software\\Classes\\CLSID\\" + clsidText;
}

inline std::wstring ApprovedKey(const std::wstring& base)
{
    return base + L"Software\\Microsoft\\Windows\\CurrentVersion\\Shell Extensions\\Approved";
}

inline std::wstring DragDropKey(const std::wstring& base, const wchar_t* target)
{
    return base + L"Software\\Classes\\" + target + L"\\shellex\\DragDropHandlers\\XoPyCopier";
}

inline std::wstring BackgroundMenuKey(const std::wstring& base)
{
    return base + L"Software\\Classes\\Directory\\Background\\shellex\\ContextMenuHandlers\\XoPyPaste";
}

// Carpetas donde se registra el manejador de arrastrar y soltar.
inline const wchar_t* const* DragDropTargets(std::size_t& cuantos)
{
    static const wchar_t* const targets[] = { L"Directory", L"Drive", L"Folder" };
    cuantos = sizeof(targets) / sizeof(targets[0]);
    return targets;
}

// Registra. Se detiene al primer fallo y lo devuelve.
inline HRESULT Register(HKEY root, const std::wstring& base, const std::wstring& clsidText,
                        const std::wstring& modulePath, const wchar_t* description)
{
    const std::wstring clsid = ClsidKey(base, clsidText);
    HRESULT hr = WriteKey(root, clsid, nullptr, description);
    if (FAILED(hr)) return hr;
    hr = WriteKey(root, clsid + L"\\InprocServer32", nullptr, modulePath);
    if (FAILED(hr)) return hr;
    hr = WriteKey(root, clsid + L"\\InprocServer32", L"ThreadingModel", L"Apartment");
    if (FAILED(hr)) return hr;
    hr = WriteKey(root, BackgroundMenuKey(base), nullptr, clsidText);
    if (FAILED(hr)) return hr;

    std::size_t n = 0;
    const wchar_t* const* targets = DragDropTargets(n);
    for (std::size_t i = 0; i < n; ++i)
    {
        hr = WriteKey(root, DragDropKey(base, targets[i]), nullptr, clsidText);
        if (FAILED(hr)) return hr;
    }
    return WriteKey(root, ApprovedKey(base), clsidText.c_str(), L"XoPy Pegar");
}

// Desregistra. Intenta TODO y devuelve el primer error real (la ausencia de cualquier clave o valor es éxito).
inline HRESULT Unregister(HKEY root, const std::wstring& base, const std::wstring& clsidText)
{
    HRESULT primero = S_OK;
    auto anotar = [&primero](HRESULT h) { if (FAILED(h) && SUCCEEDED(primero)) primero = h; };

    const std::wstring clsid = ClsidKey(base, clsidText);
    anotar(DeleteKeyTolerant(root, clsid + L"\\InprocServer32"));   // subclaves ANTES que el padre
    anotar(DeleteKeyTolerant(root, clsid));
    anotar(DeleteKeyTolerant(root, BackgroundMenuKey(base)));
    std::size_t n = 0;
    const wchar_t* const* targets = DragDropTargets(n);
    for (std::size_t i = 0; i < n; ++i) anotar(DeleteKeyTolerant(root, DragDropKey(base, targets[i])));
    anotar(DeleteValueTolerant(root, ApprovedKey(base), clsidText.c_str()));
    return primero;
}

}  // namespace XoPyReg
