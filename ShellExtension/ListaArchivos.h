// Escritura de la lista de archivos (UTF-8 con BOM, una ruta por línea) para XoPyShell.dll.
// AUDITORÍA 3.1.3 (P1 5). Cabecera SIN dependencias de Windows: la E/S real va en un adaptador (XoPyShell.cpp)
// y las pruebas (ShellExtension/tests) usan uno falso para forzar fallos concretos.
//
// Regla: o se escribe TODO y se cierra bien, o no se devuelve nada y el temporal se borra. Nunca una lista parcial.
#pragma once

#include <cstddef>
#include <string>
#include <vector>

namespace XoPyLista {

// Escribe TODOS los bytes. Un WriteFile puede escribir menos de lo pedido: se repite hasta completar.
// Falla si una llamada falla o si no avanza (0 bytes escritos).
template <typename RawWrite>
bool EscribirTodo(RawWrite escribir, const void* datos, std::size_t total)
{
    const unsigned char* p = static_cast<const unsigned char*>(datos);
    std::size_t hecho = 0;
    while (hecho < total)
    {
        const std::size_t falta = total - hecho;
        const unsigned long pedir = falta > 0x10000 ? 0x10000UL : static_cast<unsigned long>(falta);
        unsigned long escritos = 0;
        if (!escribir(p + hecho, pedir, &escritos)) return false;
        if (escritos == 0 || escritos > pedir) return false;
        hecho += escritos;
    }
    return true;
}

// Api: adaptador de E/S. Debe tener:
//   using Handle = ...;
//   bool CrearTemporal(std::wstring& ruta);         // crea el archivo temporal y devuelve su ruta
//   bool Abrir(const std::wstring& ruta, Handle& h);
//   bool Escribir(Handle h, const void* datos, std::size_t n); // escribe TODO (usar EscribirTodo)
//   bool Cerrar(Handle h);
//   void Borrar(const std::wstring& ruta);
//   bool Utf8(const std::wstring& ruta, std::string& salida);  // false si la conversión falla
//   void Registrar(const wchar_t* motivo);          // deja constancia del fallo
//
// Devuelve la ruta del temporal, o cadena vacía si algo falló (en ese caso el temporal ya está borrado).
template <typename Api>
std::wstring EscribirLista(Api& api, const std::vector<std::wstring>& rutas)
{
    std::wstring archivo;
    if (!api.CrearTemporal(archivo)) return std::wstring();

    typename Api::Handle h = typename Api::Handle();
    if (!api.Abrir(archivo, h))
    {
        api.Registrar(L"no se pudo abrir el temporal de la lista");
        api.Borrar(archivo);
        return std::wstring();
    }

    bool ok = true;
    const wchar_t* motivo = nullptr;

    // BOM UTF-8: lo que espera el lector de listas de XoPy.
    static const unsigned char bom[3] = { 0xEF, 0xBB, 0xBF };
    if (!api.Escribir(h, bom, sizeof(bom))) { ok = false; motivo = L"escritura del BOM"; }

    for (const auto& ruta : rutas)
    {
        if (!ok) break;
        if (ruta.empty()) continue;
        std::string utf8;
        if (!api.Utf8(ruta, utf8)) { ok = false; motivo = L"conversión a UTF-8"; break; }
        utf8 += "\r\n";
        if (!api.Escribir(h, utf8.data(), utf8.size())) { ok = false; motivo = L"escritura de una ruta"; }
    }

    // El cierre también cuenta: un fallo al cerrar puede significar que lo escrito no llegó al disco.
    const bool cerrado = api.Cerrar(h);
    if (!cerrado && ok) { ok = false; motivo = L"cierre del temporal"; }

    if (!ok)
    {
        api.Registrar(motivo == nullptr ? L"fallo al escribir la lista" : motivo);
        api.Borrar(archivo);
        return std::wstring();
    }
    return archivo;
}

}  // namespace XoPyLista
