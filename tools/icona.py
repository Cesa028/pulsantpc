"""Genera l'icona dell'host (quattro tasti, uno acceso). Uso: python tools/icona.py"""
from pathlib import Path
from PIL import Image, ImageDraw

SIZE = 1024
image = Image.new("RGBA", (SIZE, SIZE))
draw = ImageDraw.Draw(image)
draw.rounded_rectangle((32, 32, 992, 992), 220, fill="#121214")
for column in range(2):
    for row in range(2):
        x, y = 176 + column * 352, 176 + row * 352
        lit = column == 1 and row == 0
        draw.rounded_rectangle((x, y, x + 320, y + 320), 84, fill="#409CFF" if lit else "#48484A")
target = Path(__file__).parent.parent / "host/PulsantPC.App/Assets/app.ico"
image.save(target, sizes=[(s, s) for s in (16, 20, 24, 32, 48, 64, 128, 256)])
image.resize((128, 128), Image.LANCZOS).save(target.with_name("logo.png"))
