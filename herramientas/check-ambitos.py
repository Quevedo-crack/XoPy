#!/usr/bin/env python3
# Avisa de los choques de nombres que el compilador de C# rechaza con CS0136:
# una variable declarada dentro de un bloque y otra con el mismo nombre en un
# ámbito que lo contiene. Sin compilador en el entorno, este repaso evita una
# vuelta entera de integración continua por un nombre repetido.
import re, sys, io

decl = re.compile(r'(?:^|[^\w.])(?:var|int|string|bool|long|double|float|byte)\s+([A-Za-z_]\w*)\s*(?:=|\bin\b)')
foreach = re.compile(r'foreach\s*\(\s*(?:var|[A-Za-z_][\w<>,\?\. \[\]]*)\s+([A-Za-z_]\w*)\s+in\b')
using_d = re.compile(r'using\s*\(\s*var\s+([A-Za-z_]\w*)\s*=')
catchv  = re.compile(r'catch\s*\([A-Za-z_][\w\.]*\s+([A-Za-z_]\w*)\s*\)')

def strip_strings(line):
    out, i, n = [], 0, len(line)
    while i < n:
        c = line[i]
        if c == '"':
            if line[i-1:i] == '@' or line[max(0,i-2):i] == '$@':
                i += 1
                while i < n and line[i] != '"': i += 1
                i += 1
                continue
            i += 1
            while i < n:
                if line[i] == '\\': i += 2; continue
                if line[i] == '"': break
                i += 1
            i += 1
            continue
        if c == "'":
            i += 1
            while i < n:
                if line[i] == '\\': i += 2; continue
                if line[i] == "'": break
                i += 1
            i += 1
            continue
        if line[i:i+2] == '//': break
        out.append(c); i += 1
    return ''.join(out)

for path in sys.argv[1:]:
    text = io.open(path, encoding='utf-8').read().split('\n')
    scope = [0]
    counter = 0
    decls = {}
    for num, raw in enumerate(text, 1):
        line = strip_strings(raw)
        names = set()
        cabecera = re.match(r'\s*(?:\}\s*)?(?:for|foreach|using|catch|while|if|else)\b', line)
        if not cabecera:
            for m in decl.finditer(line):
                names.add(m.group(1))
        opens = line.count('{')
        closes = line.count('}')
        # declaraciones de for/using/foreach sin llave: se cuentan en el ámbito actual
        for name in names:
            decls.setdefault(name, []).append((tuple(scope), num))
        for _ in range(opens):
            counter += 1
            scope.append(counter)
        for _ in range(closes):
            if len(scope) > 1: scope.pop()
    for name, places in decls.items():
        for i in range(len(places)):
            for j in range(i+1, len(places)):
                a, b = places[i][0], places[j][0]
                if a == b: continue
                if a == b[:len(a)] or b == a[:len(b)]:
                    print(f"{path}: posible CS0136 con «{name}» (líneas {places[i][1]} y {places[j][1]})")
