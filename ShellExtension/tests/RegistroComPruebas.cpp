// AUDITORÍA 3.1.3, punto 6: pruebas del registro COM en una RAMA AISLADA (HKCU\Software\XoPyTest\<guid>).
// Nunca toca las claves reales de XoPy. Solo Windows.
// Compilar y ejecutar: cl /nologo /utf-8 /EHsc /W4 RegistroComPruebas.cpp advapi32.lib && RegistroComPruebas.exe
#include <cstdio>
#include <functional>
#include <string>
#include <vector>
#include <windows.h>
#include "../RegistroCom.h"

namespace {

int g_fallos = 0;

#define CHECK(cond)                                                              \
    do {                                                                         \
        if (!(cond)) {                                                           \
            std::printf("   FALLO %s:%d: %s\n", __FILE__, __LINE__, #cond);     \
            ++g_fallos;                                                          \
        }                                                                        \
    } while (0)

const wchar_t* kClsid = L"{3B1E92A7-7AD6-4E71-A218-75449CE13061}";
const wchar_t* kRutaDll = L"C:\\Prueba\\XoPyShell.dll";

// Rama aislada única por ejecución.
std::wstring NuevaBase()
{
    GUID g{};
    CoCreateGuid(&g);
    wchar_t texto[64] = {};
    StringFromGUID2(g, texto, 64);
    return std::wstring(L"Software\\XoPyTest\\") + texto + L"\\";
}

bool Existe(const std::wstring& sub)
{
    HKEY k = nullptr;
    const LONG r = RegOpenKeyExW(HKEY_CURRENT_USER, sub.c_str(), 0, KEY_READ, &k);
    if (r == ERROR_SUCCESS) RegCloseKey(k);
    return r == ERROR_SUCCESS;
}

bool LeerTexto(const std::wstring& sub, const wchar_t* nombre, std::wstring& salida)
{
    HKEY k = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, sub.c_str(), 0, KEY_READ, &k) != ERROR_SUCCESS) return false;
    wchar_t buf[512] = {};
    DWORD bytes = sizeof(buf);
    DWORD tipo = 0;
    const LONG r = RegQueryValueExW(k, nombre, nullptr, &tipo, reinterpret_cast<LPBYTE>(buf), &bytes);
    RegCloseKey(k);
    if (r != ERROR_SUCCESS) return false;
    salida = buf;
    return true;
}

bool ExisteValor(const std::wstring& sub, const wchar_t* nombre)
{
    std::wstring tmp;
    return LeerTexto(sub, nombre, tmp);
}

void LimpiarRama(const std::wstring& base)
{
    // Borra la rama de prueba entera (subclaves primero).
    std::function<void(const std::wstring&)> borrar = [&](const std::wstring& ruta) {
        HKEY k = nullptr;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, ruta.c_str(), 0, KEY_READ | KEY_ENUMERATE_SUB_KEYS, &k) != ERROR_SUCCESS) return;
        std::vector<std::wstring> hijos;
        wchar_t nombre[256];
        for (DWORD i = 0;; ++i) {
            DWORD len = 256;
            if (RegEnumKeyExW(k, i, nombre, &len, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS) break;
            hijos.emplace_back(nombre, len);
        }
        RegCloseKey(k);
        for (const auto& h : hijos) borrar(ruta + L"\\" + h);
        RegDeleteKeyW(HKEY_CURRENT_USER, ruta.c_str());
    };
    if (!base.empty()) borrar(base.substr(0, base.size() - 1));
}

struct Rama { std::wstring base; Rama() : base(NuevaBase()) {} ~Rama() { LimpiarRama(base); } };

void RegistraTodo()
{
    Rama r;
    CHECK(SUCCEEDED(XoPyReg::Register(HKEY_CURRENT_USER, r.base, kClsid, kRutaDll, L"XoPy Shell Extension")));
    const auto clsid = XoPyReg::ClsidKey(r.base, kClsid);
    std::wstring valor;
    CHECK(LeerTexto(clsid + L"\\InprocServer32", nullptr, valor) && valor == kRutaDll);
    CHECK(LeerTexto(clsid + L"\\InprocServer32", L"ThreadingModel", valor) && valor == L"Apartment");
    CHECK(ExisteValor(XoPyReg::ApprovedKey(r.base), kClsid));
    CHECK(Existe(XoPyReg::BackgroundMenuKey(r.base)));
    std::size_t n = 0;
    const wchar_t* const* t = XoPyReg::DragDropTargets(n);
    for (std::size_t i = 0; i < n; ++i) CHECK(Existe(XoPyReg::DragDropKey(r.base, t[i])));
}

void DesregistraBorraSubclavesYValorApproved()
{
    Rama r;
    XoPyReg::Register(HKEY_CURRENT_USER, r.base, kClsid, kRutaDll, L"XoPy Shell Extension");
    CHECK(SUCCEEDED(XoPyReg::Unregister(HKEY_CURRENT_USER, r.base, kClsid)));
    // La clave padre y la subclave ya no están.
    CHECK(!Existe(XoPyReg::ClsidKey(r.base, kClsid)));
    CHECK(!Existe(XoPyReg::ClsidKey(r.base, kClsid) + L"\\InprocServer32"));
    // El valor «Approved» se borra (no solo la clave de handlers).
    CHECK(!ExisteValor(XoPyReg::ApprovedKey(r.base), kClsid));
    CHECK(!Existe(XoPyReg::BackgroundMenuKey(r.base)));
    std::size_t n = 0;
    const wchar_t* const* t = XoPyReg::DragDropTargets(n);
    for (std::size_t i = 0; i < n; ++i) CHECK(!Existe(XoPyReg::DragDropKey(r.base, t[i])));
}

void DesregistrarSinRegistroEsExito()
{
    // Ausencia = éxito: desregistrar dos veces, o sin haber registrado nunca, no es un error.
    Rama r;
    CHECK(SUCCEEDED(XoPyReg::Unregister(HKEY_CURRENT_USER, r.base, kClsid)));
    CHECK(SUCCEEDED(XoPyReg::Unregister(HKEY_CURRENT_USER, r.base, kClsid)));
    XoPyReg::Register(HKEY_CURRENT_USER, r.base, kClsid, kRutaDll, L"XoPy Shell Extension");
    CHECK(SUCCEEDED(XoPyReg::Unregister(HKEY_CURRENT_USER, r.base, kClsid)));
    CHECK(SUCCEEDED(XoPyReg::Unregister(HKEY_CURRENT_USER, r.base, kClsid)));
}

void RegistroConRaizSinPermisoPropagaElError()
{
    // Un HKEY inválido simula un fallo real de escritura: el HRESULT debe llegar al llamador (no S_OK).
    Rama r;
    const HRESULT hr = XoPyReg::Register(reinterpret_cast<HKEY>(static_cast<ULONG_PTR>(0x12345)), r.base, kClsid,
                                         kRutaDll, L"XoPy Shell Extension");
    CHECK(FAILED(hr));
}

}  // namespace

int main()
{
    struct Caso { const char* nombre; std::function<void()> fn; };
    const std::vector<Caso> casos = {
        { "RegistraTodo", RegistraTodo },
        { "DesregistraBorraSubclavesYValorApproved", DesregistraBorraSubclavesYValorApproved },
        { "DesregistrarSinRegistroEsExito", DesregistrarSinRegistroEsExito },
        { "RegistroConRaizSinPermisoPropagaElError", RegistroConRaizSinPermisoPropagaElError },
    };
    for (const auto& c : casos)
    {
        const int antes = g_fallos;
        c.fn();
        std::printf("%s %s\n", g_fallos == antes ? "OK   " : "FALLO", c.nombre);
    }
    std::printf("%d fallos de %d pruebas\n", g_fallos, static_cast<int>(casos.size()));
    return g_fallos == 0 ? 0 : 1;
}
