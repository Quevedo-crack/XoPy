#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Genera el icono de XoPy: XoPy/Assets/xopy-512.png y XoPy/Assets/xopy.ico.

EL DIBUJO LLEVA UNA SOLA HOJA, CENTRADA EN EL CÍRCULO. La versión anterior tenía
dos hojas (una detrás de otra, desplazadas) y el conjunto quedaba descentrado: el
usuario pidió quitar la hoja de atrás y centrar la de delante.

Se dibuja a 2048 px y se reduce con LANCZOS, que es lo que da los bordes limpios
del círculo. Después se escriben todos los tamaños del .ico (16…256) para que
Windows no tenga que improvisar ninguno (los improvisados se ven sucios en la
barra de tareas y en el Explorador).

Uso:  python3 herramientas/icono-xopy.py
"""

from __future__ import annotations

import math
import os

from PIL import Image, ImageDraw, ImageFilter

AQUI = os.path.dirname(os.path.abspath(__file__))
RAIZ = os.path.dirname(AQUI)
ASSETS = os.path.join(RAIZ, "XoPy", "Assets")

S = 2048                      # lienzo de trabajo
FINAL = 512                   # tamaño del PNG que se guarda
TAMANOS_ICO = [16, 20, 24, 32, 40, 48, 64, 72, 96, 128, 256]

# Paleta del icono (la misma familia de azules que la aplicación).
ANILLO_CLARO = (37, 86, 212)
ANILLO_OSCURO = (12, 30, 92)
FONDO_CENTRO = (10, 22, 58)
FONDO_BORDE = (5, 11, 32)
HOJA_RELLENO = (14, 29, 70)
HOJA_BORDE = (46, 124, 226)
RAYO = (41, 166, 255)
RAYO_BRILLO = (120, 206, 255)


def degradado_vertical(size, arriba, abajo):
    """Franja con degradado de arriba abajo, en diagonal suave."""
    base = Image.new("RGB", (size, size))
    pix = base.load()
    for y in range(size):
        for x in range(0, size, 8):
            t = (y * 0.78 + x * 0.22) / size
            t = min(1.0, max(0.0, t))
            color = (
                int(arriba[0] + (abajo[0] - arriba[0]) * t),
                int(arriba[1] + (abajo[1] - arriba[1]) * t),
                int(arriba[2] + (abajo[2] - arriba[2]) * t),
            )
            for dx in range(8):
                if x + dx < size:
                    pix[x + dx, y] = color
    return base


def degradado_radial(size, centro, borde):
    """Fondo del círculo: claro en el centro y más oscuro hacia el borde."""
    base = Image.new("RGB", (size, size))
    pix = base.load()
    mitad = size / 2.0
    radio = mitad
    for y in range(size):
        dy = (y - mitad) ** 2
        for x in range(0, size, 4):
            d = math.sqrt((x - mitad) ** 2 + dy) / radio
            t = min(1.0, d ** 1.35)
            color = (
                int(centro[0] + (borde[0] - centro[0]) * t),
                int(centro[1] + (borde[1] - centro[1]) * t),
                int(centro[2] + (borde[2] - centro[2]) * t),
            )
            for dx in range(4):
                if x + dx < size:
                    pix[x + dx, y] = color
    return base


def rect_redondeado(draw, caja, radio, relleno=None, borde=None, grosor=1):
    draw.rounded_rectangle(caja, radius=radio, fill=relleno, outline=borde, width=grosor)


def construir():
    lienzo = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    # ---- anillo exterior ---------------------------------------------------
    margen = int(S * 0.012)
    anillo_caja = (margen, margen, S - margen, S - margen)
    mascara_anillo = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mascara_anillo).ellipse(anillo_caja, fill=255)
    lienzo.paste(degradado_vertical(S, ANILLO_CLARO, ANILLO_OSCURO), (0, 0), mascara_anillo)

    # ---- disco interior ----------------------------------------------------
    grosor_anillo = int(S * 0.072)
    disco_caja = (
        margen + grosor_anillo,
        margen + grosor_anillo,
        S - margen - grosor_anillo,
        S - margen - grosor_anillo,
    )
    mascara_disco = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mascara_disco).ellipse(disco_caja, fill=255)
    lienzo.paste(degradado_radial(S, FONDO_CENTRO, FONDO_BORDE), (0, 0), mascara_disco)

    # ---- UNA SOLA HOJA, CENTRADA -------------------------------------------
    # El centro de la hoja coincide con el centro del círculo: ni desplazada a la
    # derecha ni hacia abajo, que es lo que pasaba con la pareja de hojas.
    ancho = int(S * 0.405)
    alto = int(S * 0.515)
    cx = cy = S // 2
    hoja = (cx - ancho // 2, cy - alto // 2, cx + ancho // 2, cy + alto // 2)
    radio = int(S * 0.045)

    capa = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(capa)
    rect_redondeado(d, hoja, radio, relleno=HOJA_RELLENO + (255,),
                    borde=HOJA_BORDE + (255,), grosor=int(S * 0.0075))
    lienzo = Image.alpha_composite(lienzo, capa)

    # ---- rayo --------------------------------------------------------------
    # Centrado en la hoja y recortado a ella: es el símbolo de «copia rápida».
    w = hoja[2] - hoja[0]
    h = hoja[3] - hoja[1]
    def p(fx, fy):
        return (hoja[0] + w * fx, hoja[1] + h * fy)

    # Trazo ANCHO a propósito: a 16 px (el tamaño del Explorador y de la barra de
    # tareas) un rayo fino desaparece y el icono se ve como una hoja vacía.
    rayo = [
        p(0.68, 0.08), p(0.17, 0.57), p(0.46, 0.57),
        p(0.32, 0.94), p(0.84, 0.43), p(0.54, 0.43),
    ]
    capa_rayo = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    dr = ImageDraw.Draw(capa_rayo)
    dr.polygon(rayo, fill=RAYO + (255,))
    # Brillo suave en el filo superior del rayo.
    brillo = capa_rayo.filter(ImageFilter.GaussianBlur(int(S * 0.012)))
    lienzo = Image.alpha_composite(lienzo, brillo)
    lienzo = Image.alpha_composite(lienzo, capa_rayo)

    return lienzo


def main():
    os.makedirs(ASSETS, exist_ok=True)
    grande = construir()
    png = grande.resize((FINAL, FINAL), Image.LANCZOS)
    ruta_png = os.path.join(ASSETS, "xopy-512.png")
    png.save(ruta_png, "PNG")

    imagenes = [grande.resize((n, n), Image.LANCZOS) for n in TAMANOS_ICO]
    ruta_ico = os.path.join(ASSETS, "xopy.ico")
    imagenes[-1].save(ruta_ico, format="ICO",
                      sizes=[(n, n) for n in TAMANOS_ICO])
    print("escrito", ruta_png)
    print("escrito", ruta_ico)


if __name__ == "__main__":
    main()
