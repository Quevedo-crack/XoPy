#!/usr/bin/env python3
"""Comprobación estática de installer/XoPy.iss (se ejecuta en Linux y en CI, sin Inno Setup).

Detecta los fallos que ya costaron una versión:
  · un nombre de tarea que no existe en [Tasks] (p. ej. 'autostar' frente a 'autostart'): la casilla
    nunca se lee y la opción queda desactivada en silencio;
  · una línea que usa «Tasks:» con una tarea inexistente;
  · un «Check:» o «{code:...}» que apunta a una función que no está definida en [Code];
  · una llamada de --install-hooks con skipifsilent (no se ejecutaría en la instalación silenciosa).
Salida 0 si todo cuadra; 1 si hay errores (cada uno en una línea «ERROR ...»).
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ISS = ROOT / "installer" / "XoPy.iss"

# Funciones que Inno Setup trae integradas (no se definen en [Code]).
BUILTINS = {
    "IsTaskSelected", "WizardIsTaskSelected", "ExpandConstant", "RegKeyExists", "FileExists",
    "RegQueryStringValue", "WizardSilent", "CheckForMutexes", "Exec",
}


def secciones(texto: str) -> dict[str, list[str]]:
    actual = "_"
    resultado: dict[str, list[str]] = {actual: []}
    for linea in texto.splitlines():
        m = re.match(r"^\[(\w+)\]\s*$", linea)
        if m:
            actual = m.group(1)
            resultado.setdefault(actual, [])
            continue
        resultado.setdefault(actual, []).append(linea)
    return resultado


def main(argumentos: list[str] | None = None) -> int:
    origen = Path(argumentos[0]) if argumentos else ISS
    texto = origen.read_text(encoding="utf-8-sig")
    sec = secciones(texto)
    errores: list[str] = []

    tareas = set()
    for linea in sec.get("Tasks", []):
        m = re.match(r'\s*Name:\s*"([^"]+)"', linea)
        if m:
            tareas.add(m.group(1))
    if not tareas:
        errores.append("ERROR no se encontró ninguna tarea en [Tasks]")

    funciones = set(re.findall(r"^\s*(?:function|procedure)\s+(\w+)", "\n".join(sec.get("Code", [])), re.M))

    # Nombres de tarea usados en código Pascal y en Check/Tasks.
    codigo = "\n".join(sec.get("Code", []))
    for nombre in re.findall(r"(?:WizardIsTaskSelected|IsTaskSelected)\(\s*'([^']+)'\s*\)", codigo):
        if nombre not in tareas:
            errores.append(f"ERROR [Code] usa la tarea '{nombre}' que no existe en [Tasks] "
                           f"(tareas: {', '.join(sorted(tareas))})")

    for nombre_seccion, lineas in sec.items():
        for n, linea in enumerate(lineas, 1):
            if nombre_seccion in ("Tasks", "Code", "_"):
                continue
            for m in re.finditer(r"Tasks:\s*([^;\n]+)", linea):
                for t in m.group(1).split():
                    if t not in tareas:
                        errores.append(f"ERROR [{nombre_seccion}] línea {n}: Tasks '{t}' no existe")
            for m in re.finditer(r"Check:\s*(?:not\s+)?(\w+)", linea):
                if m.group(1) not in funciones and m.group(1) not in BUILTINS:
                    errores.append(f"ERROR [{nombre_seccion}] línea {n}: Check '{m.group(1)}' no está definida")
            for m in re.finditer(r"\{code:(\w+)", linea):
                if m.group(1) not in funciones:
                    errores.append(f"ERROR [{nombre_seccion}] línea {n}: {{code:{m.group(1)}}} no está definida")
            if "--install-hooks" in linea and "skipifsilent" in linea:
                errores.append(f"ERROR [{nombre_seccion}] línea {n}: --install-hooks no debe usar skipifsilent")

    for e in errores:
        print(e)
    if not errores:
        print(f"OK installer/XoPy.iss: {len(tareas)} tareas, {len(funciones)} funciones en [Code], referencias coherentes")
    return 1 if errores else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
