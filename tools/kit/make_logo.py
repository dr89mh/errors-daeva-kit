"""Draws the guild logo of Error (a red X) for the Daeva Kit.

Writes src/App/assets/errorx.png (512 px, with a soft glow, for the window and the quick bar) and
src/App/assets/daevakit.ico (16..256 px, without glow so it stays crisp in the notification area).
Run: python -I tools/kit/make_logo.py   (needs Pillow)
"""
import math
import os

from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
OUT = os.path.join(ROOT, "src", "App", "assets")

S = 1024  # drawn large, scaled down at the end


def x_mask(size, margin, width):
    """The X: two bars at 45 degrees, cut flat at the top and bottom like a bold letter."""
    m = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(m)
    w = width * math.sqrt(2)  # horizontal width of a 45-degree bar
    top, bottom = margin, size - margin
    left, right = margin, size - margin
    d.polygon([(left, top), (left + w, top), (right, bottom), (right - w, bottom)], fill=255)
    d.polygon([(right, top), (right - w, top), (left, bottom), (left + w, bottom)], fill=255)
    return m


def vertical_gradient(size, top_rgb, bottom_rgb):
    g = Image.new("RGB", (size, size))
    px = g.load()
    for y in range(size):
        t = y / (size - 1)
        c = tuple(int(a + (b - a) * t) for a, b in zip(top_rgb, bottom_rgb))
        for x in range(size):
            px[x, y] = c
    return g


def logo(glow):
    margin = int(S * (0.16 if glow else 0.05))  # room for the glow; the icon fills its square
    bar = int(S * 0.17)
    mask = x_mask(S, margin, bar)

    canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    if glow:
        halo = mask.filter(ImageFilter.MaxFilter(41)).filter(ImageFilter.GaussianBlur(S * 0.045))
        glow_layer = Image.new("RGBA", (S, S), (235, 20, 30, 0))
        glow_layer.putalpha(halo.point(lambda v: int(v * 0.55)))
        canvas = Image.alpha_composite(canvas, glow_layer)

    # dark outline around the X
    outline = mask.filter(ImageFilter.MaxFilter(int(S * 0.035) | 1))
    dark = Image.new("RGBA", (S, S), (22, 4, 6, 255))
    dark.putalpha(outline)
    canvas = Image.alpha_composite(canvas, dark)

    # body: bright red at the top to deep red at the bottom
    body = vertical_gradient(S, (255, 70, 66), (150, 8, 18)).convert("RGBA")
    body.putalpha(mask)
    canvas = Image.alpha_composite(canvas, body)

    # bevel: a light edge at the top left, a dark edge at the bottom right
    shift = int(S * 0.012)
    inner = mask.filter(ImageFilter.MinFilter(int(S * 0.02) | 1))
    light = ImageChops.subtract(mask, ImageChops.offset(inner, shift, shift))
    shade = ImageChops.subtract(mask, ImageChops.offset(inner, -shift, -shift))
    hi = Image.new("RGBA", (S, S), (255, 170, 160, 0))
    hi.putalpha(light.point(lambda v: int(v * 0.55)))
    lo = Image.new("RGBA", (S, S), (70, 0, 8, 0))
    lo.putalpha(shade.point(lambda v: int(v * 0.6)))
    canvas = Image.alpha_composite(canvas, hi)
    canvas = Image.alpha_composite(canvas, lo)
    return canvas


def main():
    os.makedirs(OUT, exist_ok=True)
    logo(glow=True).resize((512, 512), Image.LANCZOS).save(os.path.join(OUT, "errorx.png"))
    plain = logo(glow=False)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [plain.resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(os.path.join(OUT, "daevakit.ico"), sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    print("written:", os.path.join(OUT, "errorx.png"), os.path.join(OUT, "daevakit.ico"))


if __name__ == "__main__":
    main()
