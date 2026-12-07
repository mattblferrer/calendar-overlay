"""Draws the app icon: a calendar page whose face is a wedge of time left (25 minutes of the hour).

    python tools/make_icon.py            # writes src/CalendarOverlay/Assets/CalendarOverlay.ico
    python tools/make_icon.py --sheet X  # also writes a preview sheet (every size, on dark and light)

Needs Pillow. Each size is drawn 8x larger and scaled down; 16 and 24 px use simplified geometry
(thicker rim, bigger dial, no centre pin) so they stay crisp in title bars and Alt-Tab.
"""
import argparse
import os
from PIL import Image, ImageDraw

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
SS = 8  # supersampling factor

SLATE = (27, 38, 51)         # page
HEADER = (47, 64, 85)        # header band
RIM = (84, 108, 138)         # thin edge, so the page holds up on a dark taskbar
TABS = (214, 223, 232)       # binder tabs
TRACK = (55, 75, 98)         # elapsed part of the hour
PEACOCK = (3, 155, 229)      # Google Calendar "Peacock", #039BE5: the time left
HUB = (240, 244, 248)        # centre pin: makes the dial read as a timer, not a pie chart
MINUTES_LEFT = 25


def draw(size: int) -> Image.Image:
    small = size <= 24
    s = size * SS / 256.0  # geometry below is in a 256-unit box

    def box(x0, y0, x1, y1):
        return [round(x0 * s), round(y0 * s), round(x1 * s) - 1, round(y1 * s) - 1]

    img = Image.new("RGBA", (size * SS, size * SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    if small:
        page, radius, header_bottom, rim = (8, 30, 248, 248), 36, 84, 16  # rim is 1 px at 16
        tabs = [(60, 8, 92, 56), (164, 8, 196, 56)]
        center, dial_r = (128, 168), 70
    else:
        page, radius, header_bottom, rim = (20, 36, 236, 240), 30, 92, 5
        tabs = [(70, 16, 94, 66), (162, 16, 186, 66)]
        center, dial_r = (128, 166), 56

    # Page with a rim: draw the rim color, then the page inset by the rim width.
    if rim:
        d.rounded_rectangle(box(*page), radius=round(radius * s), fill=RIM)
    inner = (page[0] + rim, page[1] + rim, page[2] - rim, page[3] - rim)
    d.rounded_rectangle(box(*inner), radius=round((radius - rim) * s), fill=SLATE)

    # Header band: the top of the inner page, square at the bottom.
    band = Image.new("L", img.size, 0)
    ImageDraw.Draw(band).rounded_rectangle(box(*inner), radius=round((radius - rim) * s), fill=255)
    cut = Image.new("L", img.size, 0)
    ImageDraw.Draw(cut).rectangle(box(0, 0, 256, header_bottom), fill=255)
    band = Image.composite(band, Image.new("L", img.size, 0), cut)
    img.paste(Image.new("RGBA", img.size, HEADER + (255,)), (0, 0), band)

    # Binder tabs over the top edge.
    for t in tabs:
        d.rounded_rectangle(box(*t), radius=round((t[2] - t[0]) / 2 * s), fill=TABS)

    # Dial: the whole hour as a faint track, the time left as a Peacock wedge from 12 o'clock clockwise.
    cx, cy = center
    dial = box(cx - dial_r, cy - dial_r, cx + dial_r, cy + dial_r)
    d.ellipse(dial, fill=TRACK)
    d.pieslice(dial, start=-90, end=-90 + MINUTES_LEFT * 6, fill=PEACOCK)
    if not small:
        hub = 9
        d.ellipse(box(cx - hub, cy - hub, cx + hub, cy + hub), fill=HUB)

    return img.resize((size, size), Image.LANCZOS)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--sheet", help="write a preview PNG here")
    args = ap.parse_args()

    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = os.path.join(root, "src", "CalendarOverlay", "Assets", "CalendarOverlay.ico")
    os.makedirs(os.path.dirname(out), exist_ok=True)

    images = {n: draw(n) for n in SIZES}
    images[256].save(out, format="ICO", sizes=[(n, n) for n in SIZES], append_images=[images[n] for n in SIZES[:-1]])
    print(f"wrote {out}")

    if args.sheet:
        zoom = 4
        width = sum(n * zoom + 16 for n in SIZES) + 16
        height = (256 * zoom // 4 + 32) * 2
        sheet = Image.new("RGB", (max(width, 1200), 640), (32, 32, 32))
        x = 16
        for bg_i, bg in enumerate([(32, 32, 32), (243, 243, 243)]):
            y0 = bg_i * 320
            ImageDraw.Draw(sheet).rectangle([0, y0, sheet.width, y0 + 320], fill=bg)
            x = 16
            for n in SIZES[:-2]:  # actual size, then 4x nearest-neighbour to see the pixels
                sheet.paste(images[n], (x, y0 + 16), images[n])
                big = images[n].resize((n * 4, n * 4), Image.NEAREST)
                sheet.paste(big, (x, y0 + 60), big)
                x += n * 4 + 16
            img128 = images[256].resize((256, 256), Image.LANCZOS)
            sheet.paste(img128, (x, y0 + 40), img128)
        sheet.save(args.sheet)
        print(f"wrote {args.sheet}")


if __name__ == "__main__":
    main()
