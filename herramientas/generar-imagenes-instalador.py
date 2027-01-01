"""Genera las imágenes del asistente del instalador (Inno Setup exige BMP de 24 bits).

Uso: python herramientas/generar-imagenes-instalador.py   (requiere Pillow)
Salida: installer/asistente-grande.bmp (164x314), installer/asistente-pequena.bmp (55x58) y
installer/logo-instalador.bmp (96x96, logo de la bienvenida).
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

RAIZ = Path(__file__).resolve().parent.parent
ICONO = RAIZ / "XoPy" / "Assets" / "xopy-512.png"
FUENTE_NEGRITA = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
FUENTE = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
OSCURO_ARRIBA = (0x26, 0x26, 0x26)
OSCURO_ABAJO = (0x18, 0x18, 0x18)
ACENTO = (0x00, 0x78, 0xD4)
TEXTO = (0xFF, 0xFF, 0xFF)
TENUE = (0xA8, 0xA8, 0xA8)


def degradado(ancho, alto):
    lienzo = Image.new("RGB", (ancho, alto), OSCURO_ARRIBA)
    dibujo = ImageDraw.Draw(lienzo)
    for y in range(alto):
        t = y / max(1, alto - 1)
        color = tuple(round(OSCURO_ARRIBA[i] + (OSCURO_ABAJO[i] - OSCURO_ARRIBA[i]) * t) for i in range(3))
        dibujo.line([(0, y), (ancho, y)], fill=color)
    return lienzo


def pegar_icono(lienzo, tamano, x, y):
    icono = Image.open(ICONO).convert("RGBA").resize((tamano, tamano), Image.LANCZOS)
    lienzo.paste(icono, (x, y), icono)


def grande():
    ancho, alto = 164, 314
    lienzo = degradado(ancho, alto)
    dibujo = ImageDraw.Draw(lienzo)
    dibujo.rectangle([0, 0, ancho, 5], fill=ACENTO)
    pegar_icono(lienzo, 92, (ancho - 92) // 2, 44)
    titulo = ImageFont.truetype(FUENTE_NEGRITA, 30)
    dibujo.text((ancho / 2, 170), "XoPy", font=titulo, fill=TEXTO, anchor="mm")
    sub = ImageFont.truetype(FUENTE, 12)
    dibujo.text((ancho / 2, 200), "Copia de archivos", font=sub, fill=TENUE, anchor="mm")
    dibujo.text((ancho / 2, 216), "rápida y segura", font=sub, fill=TENUE, anchor="mm")
    dibujo.rectangle([ancho // 2 - 18, 236, ancho // 2 + 18, 237], fill=ACENTO)
    pie = ImageFont.truetype(FUENTE, 10)
    dibujo.text((ancho / 2, 290), "The Unlicense", font=pie, fill=TENUE, anchor="mm")
    lienzo.save(RAIZ / "installer" / "asistente-grande.bmp", format="BMP")


def pequena():
    # 3.2.2: fondo OSCURO como la cabecera del asistente (antes blanco: se veía un cuadro blanco junto al icono).
    # 3.2.5: mismo fondo que el formulario (FONDO_FORMULARIO), para que no quede ningún cuadro de otro color.
    lienzo = Image.new("RGB", (55, 58), FONDO_FORMULARIO)
    pegar_icono(lienzo, 40, 7, 9)
    lienzo.save(RAIZ / "installer" / "asistente-pequena.bmp", format="BMP")


# Mismo color que FondoOscuro ($1E1E1E) de XoPy.iss: si no coincide, el logo se ve como un cuadro.
FONDO_FORMULARIO = (0x1E, 0x1E, 0x1E)


def logo():
    # 3.2.5: el fondo del logo es EXACTAMENTE el del formulario (antes #262626 y se veía un cuadro de otro color).
    lienzo = Image.new("RGB", (96, 96), FONDO_FORMULARIO)
    pegar_icono(lienzo, 96, 0, 0)
    lienzo.save(RAIZ / "installer" / "logo-instalador.bmp", format="BMP")


if __name__ == "__main__":
    grande()
    pequena()
    logo()
    print("OK")
