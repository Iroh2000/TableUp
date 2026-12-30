"""Ikony TableUp z dwóch PNG 512x512 (wyrenderowanych z SVG):
   - app.ico: małe rozmiary (16-32 px) z ikona_mala.svg (mniej komórek, czytelna), duże (40-256 px) z ikona.svg
   - icon_3x3.png / icon_2x2.png: do okien programu (WPF)
Użycie: python make_icons.py <ikona_512.png> <ikona_mala_512.png> <folder wyjściowy>
"""
import io
import struct
import sys
from pathlib import Path

from PIL import Image

big_src, small_src, out = Image.open(sys.argv[1]).convert("RGBA"), Image.open(sys.argv[2]).convert("RGBA"), Path(sys.argv[3])
out.mkdir(parents=True, exist_ok=True)

SMALL = [16, 20, 24, 32]          # pasek zadań, tytuł okna, lista plików -> 2x2
BIG = [40, 48, 64, 128, 256]      # duże ikony w Eksploratorze, Aplikacje -> 3x3


def png_bytes(src, size):
    im = src.resize((size, size), Image.LANCZOS)
    b = io.BytesIO()
    im.save(b, "PNG")
    return b.getvalue()


entries = [(s, png_bytes(small_src, s)) for s in SMALL] + [(s, png_bytes(big_src, s)) for s in BIG]

# ICO z wpisami PNG (Windows Vista+): nagłówek, katalog, dane
ico = io.BytesIO()
ico.write(struct.pack("<HHH", 0, 1, len(entries)))
offset = 6 + 16 * len(entries)
for size, data in entries:
    dim = 0 if size >= 256 else size
    ico.write(struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset))
    offset += len(data)
for _, data in entries:
    ico.write(data)
(out / "app.ico").write_bytes(ico.getvalue())

big_src.resize((256, 256), Image.LANCZOS).save(out / "icon_3x3.png")
small_src.resize((128, 128), Image.LANCZOS).save(out / "icon_2x2.png")
print("ok:", ", ".join(f"{s}px" for s, _ in entries))
