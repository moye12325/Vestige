"""Rebuild Vestige's Windows icon with Python and Pillow. Coordinates use a 256-unit artboard."""
from pathlib import Path
from PIL import Image, ImageDraw

assets = Path(__file__).resolve().parents[1] / 'src' / 'Vestige' / 'Assets'
assets.mkdir(exist_ok=True)
scale = 4
size = 256 * scale
icon = Image.new('RGBA', (size, size))
mask = Image.new('L', icon.size)
ImageDraw.Draw(mask).rounded_rectangle((12, 12, size - 13, size - 13), radius=54 * scale, fill=255)
draw = ImageDraw.Draw(icon)
for y in range(size):
    t = y / size
    draw.line((0, y, size, y), fill=(int(30 - 18*t), int(85 - 44*t), int(81 - 40*t)))
icon.putalpha(mask)


def polygon(points, color):
    draw.polygon([(x*scale, y*scale) for x, y in points], color)


# Asymmetric aperture, folded foreground ridge and late sun.
draw.ellipse(tuple(v*scale for v in (102, 48, 150, 96)), '#FFC97A')
polygon([(32, 79), (83, 91), (138, 174), (119, 211)], '#8AC9BB')
polygon([(32, 79), (119, 211), (90, 144)], '#4C9288')
polygon([(119, 211), (98, 180), (170, 79), (225, 64)], '#FFFAEA')
polygon([(119, 211), (225, 64), (173, 153)], '#CFEBDD')
icon = icon.resize((256, 256), Image.Resampling.LANCZOS)
icon.save(assets / 'Vestige.png')
icon.save(assets / 'Vestige.ico', sizes=[(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)])
