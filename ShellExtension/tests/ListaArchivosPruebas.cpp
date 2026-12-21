// AUDITORÍA 3.1.3, punto 5: pruebas de WriteListFile con E/S FALSA (no necesita Windows).
// Compilar y ejecutar: cl /nologo /utf-8 /EHsc /W4 ListaArchivosPruebas.cpp && ListaArchivosPruebas.exe
// Devuelve 0 si todas pasan. Cada prueba imprime su nombre.
#include <cstdio>
#include <cstring>
#include <functional>
#include <string>
#include <vector>
#include "../ListaArchivos.h"

namespace {

int g_fallos = 0;

#define CHECK(cond)                                                              \
    do {                                                                         \
        if (!(cond)) {                                                           \
            std::printf("   FALLO %s:%d: %s\n", __FILE__, __LINE__, #cond);     \
            ++g_fallos;                                                          \
        }                                                                        \
    } while (0)

// E/S falsa: guarda lo escrito, puede fallar o escribir de a trozos, y registra el ciclo de vida.
struct FakeApi
{
    using Handle = int;
    std::string disco;                 // lo que llegaría al archivo
    bool crearOk = true, abrirOk = true, cerrarOk = true, utf8Ok = true;
    int escrituraQueFalla = -1;        // número de llamada a Escribir que falla (0 = la primera)
    int escrituraCorta = 0;            // si > 0, cada Escribir escribe como mucho este número de bytes
    int llamadasEscribir = 0;
    bool borrado = false;
    bool registrado = false;
    std::wstring ruta;

    bool CrearTemporal(std::wstring& r) { if (!crearOk) return false; r = L"C:\\Temp\\xop1.tmp"; ruta = r; return true; }
    bool Abrir(const std::wstring&, Handle& h) { h = 7; return abrirOk; }
    bool Escribir(Handle, const void* datos, std::size_t n)
    {
        const int indice = llamadasEscribir++;
        if (indice == escrituraQueFalla) return false;
        return XoPyLista::EscribirTodo(
            [this](const void* p, unsigned long cuantos, unsigned long* escritos) {
                unsigned long k = cuantos;
                if (escrituraCorta > 0 && k > static_cast<unsigned long>(escrituraCorta)) k = static_cast<unsigned long>(escrituraCorta);
                disco.append(static_cast<const char*>(p), k);
                *escritos = k;
                return true;
            },
            datos, n);
    }
    bool Cerrar(Handle) { return cerrarOk; }
    void Borrar(const std::wstring&) { borrado = true; }
    bool Utf8(const std::wstring& texto, std::string& salida)
    {
        if (!utf8Ok) return false;
        salida.clear();
        for (wchar_t c : texto) salida.push_back(static_cast<char>(c));  // ASCII basta para estas pruebas
        return true;
    }
    void Registrar(const wchar_t*) { registrado = true; }
};

const std::string kBom = std::string("\xEF\xBB\xBF");

void Correcto()
{
    FakeApi api;
    const auto r = XoPyLista::EscribirLista(api, { L"C:\\a.txt", L"D:\\b.txt" });
    CHECK(r == L"C:\\Temp\\xop1.tmp");
    CHECK(api.disco == kBom + "C:\\a.txt\r\nD:\\b.txt\r\n");
    CHECK(!api.borrado);
    CHECK(!api.registrado);
}

void RutasVaciasSeOmiten()
{
    FakeApi api;
    XoPyLista::EscribirLista(api, { L"", L"C:\\x" });
    CHECK(api.disco == kBom + "C:\\x\r\n");
}

void EscrituraParcialSeCompleta()
{
    // Un WriteFile que escribe de a 3 bytes: el resultado debe ser idéntico al de una escritura completa.
    FakeApi completa;
    XoPyLista::EscribirLista(completa, { L"C:\\carpeta\\archivo-con-nombre-largo.txt", L"D:\\otro.bin" });
    FakeApi a_trozos;
    a_trozos.escrituraCorta = 3;
    const auto r = XoPyLista::EscribirLista(a_trozos, { L"C:\\carpeta\\archivo-con-nombre-largo.txt", L"D:\\otro.bin" });
    CHECK(!r.empty());
    CHECK(a_trozos.disco == completa.disco);
    CHECK(!a_trozos.borrado);
}

void EscrituraQueFallaABorraYNoDevuelve()
{
    // Falla la escritura de la segunda ruta: no hay lista parcial.
    FakeApi api;
    api.escrituraQueFalla = 2;   // 0 = BOM, 1 = primera ruta, 2 = segunda ruta
    const auto r = XoPyLista::EscribirLista(api, { L"C:\\a", L"D:\\b" });
    CHECK(r.empty());
    CHECK(api.borrado);
    CHECK(api.registrado);
}

void FalloEnElBomBorraYNoDevuelve()
{
    FakeApi api;
    api.escrituraQueFalla = 0;
    const auto r = XoPyLista::EscribirLista(api, { L"C:\\a" });
    CHECK(r.empty());
    CHECK(api.borrado);
}

void ConversionFallidaBorraYNoDevuelve()
{
    FakeApi api;
    api.utf8Ok = false;
    const auto r = XoPyLista::EscribirLista(api, { L"C:\\a", L"D:\\b" });
    CHECK(r.empty());
    CHECK(api.borrado);
    CHECK(api.registrado);
    // Antes de la conversión fallida, solo debe haberse escrito el BOM; la segunda ruta no se escribe.
    CHECK(api.disco == kBom);
}

void AccesoDenegadoAlAbrirBorra()
{
    FakeApi api;
    api.abrirOk = false;
    const auto r = XoPyLista::EscribirLista(api, { L"C:\\a" });
    CHECK(r.empty());
    CHECK(api.borrado);
    CHECK(api.registrado);
}

void FalloAlCrearTemporalNoDevuelveNada()
{
    FakeApi api;
    api.crearOk = false;
    const auto r = XoPyLista::EscribirLista(api, { L"C:\\a" });
    CHECK(r.empty());
    CHECK(!api.borrado);   // no hubo temporal que borrar
}

void ErrorDeCierreBorraYNoDevuelve()
{
    // Todo se escribió, pero el cierre falla: lo escrito puede no haber llegado al disco. No se usa.
    FakeApi api;
    api.cerrarOk = false;
    const auto r = XoPyLista::EscribirLista(api, { L"C:\\a" });
    CHECK(r.empty());
    CHECK(api.borrado);
    CHECK(api.registrado);
}

void EscribirTodoRechazaUnaLlamadaQueNoAvanza()
{
    // Un WriteFile que dice «éxito» pero escribe 0 bytes no puede dar por bueno el resultado.
    const char datos[] = "abc";
    const bool ok = XoPyLista::EscribirTodo(
        [](const void*, unsigned long, unsigned long* escritos) { *escritos = 0; return true; }, datos, 3);
    CHECK(!ok);
}

void EscribirTodoRechazaUnaLlamadaQueFalla()
{
    const char datos[] = "abc";
    const bool ok = XoPyLista::EscribirTodo(
        [](const void*, unsigned long, unsigned long*) { return false; }, datos, 3);
    CHECK(!ok);
}

}  // namespace

int main()
{
    struct Caso { const char* nombre; std::function<void()> fn; };
    const std::vector<Caso> casos = {
        { "Correcto", Correcto },
        { "RutasVaciasSeOmiten", RutasVaciasSeOmiten },
        { "EscrituraParcialSeCompleta", EscrituraParcialSeCompleta },
        { "EscrituraQueFallaABorraYNoDevuelve", EscrituraQueFallaABorraYNoDevuelve },
        { "FalloEnElBomBorraYNoDevuelve", FalloEnElBomBorraYNoDevuelve },
        { "ConversionFallidaBorraYNoDevuelve", ConversionFallidaBorraYNoDevuelve },
        { "AccesoDenegadoAlAbrirBorra", AccesoDenegadoAlAbrirBorra },
        { "FalloAlCrearTemporalNoDevuelveNada", FalloAlCrearTemporalNoDevuelveNada },
        { "ErrorDeCierreBorraYNoDevuelve", ErrorDeCierreBorraYNoDevuelve },
        { "EscribirTodoRechazaUnaLlamadaQueNoAvanza", EscribirTodoRechazaUnaLlamadaQueNoAvanza },
        { "EscribirTodoRechazaUnaLlamadaQueFalla", EscribirTodoRechazaUnaLlamadaQueFalla },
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
