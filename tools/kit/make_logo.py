"""Makes the kit's logo files from the guild's animated logo (Error's red X, the GIF of the Discord server).

Writes to src/App/assets:
  errorx.png        512 px, the last frame: the X with its own glow, the black background made transparent
                    (window header when idle, quick bar)
  errorx-intro.png  the frames from the first flash on, in rows of 10 cells of 128 px (the intro in the window header)
  daevakit.ico      16..256 px, the X alone without glow, cropped to fill its square (exe, taskbar, tray)

Run: python -I tools/kit/make_logo.py <logo.gif> [--out <folder>]   (needs Pillow)
"""
import argparse
import os

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageSequence, ImageStat

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
ASSETS = os.path.join(ROOT, "src", "App", "assets")

SIZE = 512  # the GIF is 512 x 512
CELL = 128  # one frame in the sheet
COLS = 10

# The X in the GIF: two bars, cut flat at the top (y 92) and the bottom (y 421), measured on its neon edges.
TOP, BOTTOM = 92, 421
BAR_DOWN = [(65, TOP), (172, TOP), (444.5, BOTTOM), (336, BOTTOM)]  # from top left to bottom right
BAR_UP = [(337, TOP), (446, TOP), (173, BOTTOM), (64, BOTTOM)]  # from bottom left to top right

FLOOR = 22  # brightness of the faint haze around the glow that becomes fully transparent
EDGE = 48  # px at the border of the square over which the glow fades out (the GIF cuts it off there)


def frames(path):
    gif = Image.open(path)
    out = [f.convert("RGB") for f in ImageSequence.Iterator(gif)]
    if out[0].size != (SIZE, SIZE):
        out = [f.resize((SIZE, SIZE), Image.LANCZOS) for f in out]
    return out, gif.info.get("duration", 40)


def x_mask(size, grow=0.0):
    """The X as a soft mask (drawn 4x larger), optionally grown by some pixels of the 512 px logo."""
    k = 4
    m = Image.new("L", (size * k, size * k), 0)
    d = ImageDraw.Draw(m)
    f = size * k / SIZE
    for bar in (BAR_DOWN, BAR_UP):
        d.polygon([(x * f, y * f) for x, y in bar], fill=255)
    if grow > 0:
        m = m.filter(ImageFilter.MaxFilter(int(grow * f) * 2 + 1))
    return m.resize((size, size), Image.LANCZOS)


def key(img):
    """Light on black -> colour with transparency (the black becomes see-through, the glow stays a glow).

    The frames are light added to black, so each pixel already is colour x alpha: alpha follows the brightest channel,
    the colour is that pixel brightened to full strength. The faint haze below FLOOR and the glow near the border go."""
    size = img.width
    edge = EDGE * size / SIZE
    out = []
    pixels = img.get_flattened_data() if hasattr(img, "get_flattened_data") else img.getdata()
    for i, (r, g, b) in enumerate(pixels):
        m = max(r, g, b)
        if m <= FLOOR:
            out.append((0, 0, 0, 0))
            continue
        a = (m - FLOOR) / (255 - FLOOR)
        x, y = i % size, i // size
        d = min(x, y, size - 1 - x, size - 1 - y)
        if d < edge:
            t = d / edge
            a *= t * t * (3 - 2 * t)
        out.append((r * 255 // m, g * 255 // m, b * 255 // m, int(a * 255 + 0.5)))
    res = Image.new("RGBA", img.size)
    res.putdata(out)
    return res


def logo(last):
    """The last frame: the X itself opaque, its glow and neon edges keyed."""
    glow = key(last)
    body = last.convert("RGBA")
    body.putalpha(x_mask(SIZE))
    return Image.alpha_composite(glow, body)


def sheet(all_frames):
    """The frames from the first flash on (before it the GIF shows the X dimmed, the end of its loop).

    Keyed alone, the dark shading in the middle of the X would turn see-through and the last frame would differ from
    the still logo. So once the X stands (close to the last frame), its body is opaque, as in logo(); while it forms,
    it fades in."""
    # scaling the frames on black first is right: on black the pixels are already colour x alpha
    small = [f.resize((CELL, CELL), Image.LANCZOS) for f in all_frames]
    mask = x_mask(CELL)
    rest = small[-1]
    rest_light = ImageStat.Stat(rest.convert("L"), mask).mean[0]

    def light(f):
        return ImageStat.Stat(f.convert("L"), mask).mean[0] / rest_light

    start = next((i for i, f in enumerate(small) if light(f) >= 2), 0)
    small = small[start:]
    rows = (len(small) + COLS - 1) // COLS
    s = Image.new("RGBA", (COLS * CELL, rows * CELL), (0, 0, 0, 0))
    stands = False
    for i, f in enumerate(small):
        ratio = light(f)
        same = f.point(lambda v: min(255, int(v / max(ratio, 0.05))))  # brightness evened out
        diff = ImageStat.Stat(ImageChops.difference(same, rest).convert("L"), mask).mean[0]
        weight = max(0.0, min(1.0, (24 - diff) / 10)) * min(1.0, ratio)
        stands = stands or weight >= 0.9  # once it stands it stays (the second flash runs over the X)
        body = f.convert("RGBA")
        body.putalpha(mask.point(lambda v: int(v * (1.0 if stands else weight))))
        s.paste(Image.alpha_composite(key(f), body), ((i % COLS) * CELL, (i // COLS) * CELL))
    return s, len(small)


def icon(last):
    """The X alone (with its neon edges), cropped to a square; the small sizes a bit brighter."""
    body = last.convert("RGBA")
    body.putalpha(x_mask(SIZE, grow=2))
    left, right = min(x for x, _ in BAR_UP + BAR_DOWN), max(x for x, _ in BAR_UP + BAR_DOWN)
    side = int(right - left) + 12
    cx, cy = (left + right) / 2, (TOP + BOTTOM) / 2
    box = (int(cx - side / 2), int(cy - side / 2), int(cx - side / 2) + side, int(cy - side / 2) + side)
    sq = body.crop(box)
    images = {}
    for n in (256, 128, 64, 48, 40, 32, 24, 20, 16):
        im = sq.resize((n, n), Image.LANCZOS)
        if n < 64:
            # the middle of the X is nearly black in the GIF; small icons would lose the X on a dark taskbar
            t = (64 - n) / 48  # 0 at 64 px, 1 at 16 px
            lift, add = 1.0 + 0.85 * t, 36 * t
            r, g, b, a = im.split()
            r = r.point(lambda v: min(255, int(v * lift + add)))
            g = g.point(lambda v: min(255, int(v * lift)))
            b = b.point(lambda v: min(255, int(v * lift + add / 5)))
            im = Image.merge("RGBA", (r, g, b, a))
        images[n] = im
    return images


def main():
    p = argparse.ArgumentParser()
    p.add_argument("gif")
    p.add_argument("--out", default=ASSETS)
    args = p.parse_args()

    all_frames, duration = frames(args.gif)
    os.makedirs(args.out, exist_ok=True)
    logo(all_frames[-1]).save(os.path.join(args.out, "errorx.png"), optimize=True)
    intro, count = sheet(all_frames)
    intro.save(os.path.join(args.out, "errorx-intro.png"), optimize=True)
    images = icon(all_frames[-1])
    sizes = sorted(images)
    images[256].save(os.path.join(args.out, "daevakit.ico"), format="ICO", sizes=[(n, n) for n in sizes],
                     append_images=[images[n] for n in sizes if n != 256])
    print(f"intro: {count} of {len(all_frames)} frames, {duration} ms each, {COLS} columns of {CELL} px"
          " (KitStyle.IntroFrames and IntroFrameMs must match)")


if __name__ == "__main__":
    main()
