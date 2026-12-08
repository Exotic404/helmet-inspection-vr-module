"""Display and header atlas for the UPRAISE workshop back wall and the INS-01 scanner.

Same visual language as the training-centre banner (make_signs.py): graphite plates, an orange
accent bar and an orange base strip, DejaVu Condensed Bold lettering. Live text stays in the
TextMeshPro canvases; this atlas only provides the printed / screen surfaces behind it.

Writes T_WS_Panels_Albedo.png, T_WS_Panels_Emission.png (into the folder given as argv[1]) and
panels_atlas.json next to this script (UV rects, v measured from the bottom like signs_atlas.json).
"""
import json
import os
import random
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont

OUT = sys.argv[1] if len(sys.argv) > 1 else "Textures"
HERE = os.path.dirname(os.path.abspath(__file__))
S = 2048
img = Image.new("RGB", (S, S), (34, 37, 40))
emi = Image.new("RGB", (S, S), (0, 0, 0))
d = ImageDraw.Draw(img)
de = ImageDraw.Draw(emi)
B = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
C = "/usr/share/fonts/truetype/dejavu/DejaVuSansCondensed-Bold.ttf"
M = "/usr/share/fonts/truetype/dejavu/DejaVuSansMono-Bold.ttf"


def F(path, size):
    return ImageFont.truetype(path, size)


GRAPHITE = (34, 37, 40)
ORANGE = (240, 92, 18)
YELLOW = (240, 178, 20)
WHITE = (238, 238, 232)
GREY = (200, 204, 206)
LASER = (70, 150, 255)
rects = {}
rng = random.Random(7)


def region(name, x, y, w, h):
    rects[name] = [x, y, w, h]
    return x, y, w, h


def grain(box, amount, seed):
    """Fine print / powder-coat grain so flat plates do not look like UI colour fills."""
    x, y, w, h = box
    r = random.Random(seed)
    noise = Image.effect_noise((w, h), 64).filter(ImageFilter.GaussianBlur(0.6))
    base = img.crop((x, y, x + w, y + h))
    px, nx = base.load(), noise.load()
    for j in range(h):
        for i in range(w):
            n = (nx[i, j] - 128) / 128.0 * amount
            c = px[i, j]
            px[i, j] = tuple(max(0, min(255, int(v + n))) for v in c)
    img.paste(base, (x, y))


# 1. Module header plate (1.90 m x 0.22 m on the wall) - the banner without its wordmark.
x, y, w, h = region("header", 0, 0, 2048, 238)
d.rectangle([x, y, x + w, y + h], fill=GRAPHITE)
d.rectangle([x, y + h - 27, x + w, y + h], fill=ORANGE)          # base strip, 2.5 cm like the banner
d.rectangle([x + 50, y + 38, x + 73, y + 178], fill=ORANGE)       # vertical accent bar
d.rectangle([x, y, x + w, y + 3], fill=(48, 52, 56))              # top edge highlight
grain((x, y, w, h - 27), 7, 1)

# 2. Instruction display face (canvas 1020 x 900 px, 1.02 m x 0.90 m).
x, y, w, h = region("screen", 0, 256, 1024, 904)
sx = w / 1020.0
sy = h / 900.0
top_band = int(150 * sy)
foot = int(128 * sy)
for j in range(h):
    t = j / h
    c = (int(22 - 5 * t), int(26 - 5 * t), int(31 - 5 * t))
    d.line([x, y + j, x + w, y + j], fill=c)
# body grid (measurement-screen feel, very faint)
for gx in range(x + 32, x + w, 48):
    d.line([gx, y + top_band + 8, gx, y + h - foot - 8], fill=(27, 32, 38))
for gy in range(y + top_band + 24, y + h - foot, 48):
    d.line([x + 8, gy, x + w - 8, gy], fill=(27, 32, 38))
# header band with the banner's orange accent bar and an orange underline
d.rectangle([x, y, x + w, y + top_band], fill=(30, 34, 39))
d.rectangle([x, y + top_band - 6, x + w, y + top_band], fill=ORANGE)
d.rectangle([x + int(52 * sx), y + int(52 * sy), x + int(62 * sx), y + int(112 * sy)], fill=ORANGE)
# footer band
d.rectangle([x, y + h - foot, x + w, y + h], fill=(27, 31, 36))
d.rectangle([x, y + h - foot, x + w, y + h - foot + 2], fill=(64, 70, 76))
# corner registration marks in the body
for cx, cy, dx, dy in ((x + 20, y + top_band + 14, 1, 1), (x + w - 20, y + top_band + 14, -1, 1),
                       (x + 20, y + h - foot - 14, 1, -1), (x + w - 20, y + h - foot - 14, -1, -1)):
    d.line([cx, cy, cx + 34 * dx, cy], fill=(86, 94, 102), width=3)
    d.line([cx, cy, cx, cy + 34 * dy], fill=(86, 94, 102), width=3)
# tiny status LED, top right of the header band
d.ellipse([x + w - 46, y + 62, x + w - 30, y + 78], fill=(60, 200, 110))
grain((x, y, w, h), 4, 2)
# emission: the panel glows like a dim display, its accents a little stronger
screen = img.crop((x, y, x + w, y + h)).point(lambda v: int(v * 0.55))
emi.paste(screen, (x, y))
de.rectangle([x, y + top_band - 6, x + w, y + top_band], fill=(200, 76, 14))
de.rectangle([x + int(52 * sx), y + int(52 * sy), x + int(62 * sx), y + int(112 * sy)], fill=(200, 76, 14))
de.ellipse([x + w - 46, y + 62, x + w - 30, y + 78], fill=(50, 220, 110))


def plate_label(name, bx, by, text):
    x, y, w, h = region(name, bx, by, 512, 72)
    d.rectangle([x, y, x + w, y + h], fill=(52, 56, 60))
    d.rectangle([x + 3, y + 3, x + w - 3, y + h - 3], outline=(96, 102, 108), width=2)
    d.rectangle([x + 16, y + 18, x + 24, y + h - 18], fill=ORANGE)
    f = F(C, 34)
    bb = d.textbbox((0, 0), text, font=f)
    d.text((x + 42, y + (h - (bb[3] - bb[1])) / 2 - bb[1]), text, font=f, fill=(222, 224, 222))
    grain((x, y, w, h), 6, hash(name) & 255)


# 3. Engraved plates on the display housings
plate_label("label_brief", 1040, 256, "STATION BRIEFING")
plate_label("label_qa", 1040, 344, "QA FINDINGS LOG")

# 4. INS-01 status display (rear of the scanner, 0.048 x 0.024 m)
x, y, w, h = region("scanner_display", 1040, 440, 512, 256)
d.rectangle([x, y, x + w, y + h], fill=(6, 10, 16))
d.text((x + 26, y + 18), "INS-01", font=F(C, 62), fill=(225, 235, 245))
d.text((x + 26, y + 100), "LASER  READY", font=F(C, 44), fill=LASER)
# battery
d.rectangle([x + 380, y + 30, x + 470, y + 70], outline=(170, 180, 190), width=5)
d.rectangle([x + 470, y + 42, x + 478, y + 58], fill=(170, 180, 190))
for k in range(3):
    d.rectangle([x + 390 + k * 26, y + 39, x + 410 + k * 26, y + 61], fill=(60, 200, 110))
# laser cross icon
cx, cy = x + 425, y + 165
d.line([cx - 42, cy, cx + 42, cy], fill=LASER, width=6)
d.line([cx, cy - 42, cx, cy + 42], fill=LASER, width=6)
d.ellipse([cx - 14, cy - 14, cx + 14, cy + 14], outline=LASER, width=4)
# scan progress bar
d.rectangle([x + 26, y + 196, x + 330, y + 222], outline=(60, 80, 100), width=3)
d.rectangle([x + 32, y + 202, x + 230, y + 216], fill=LASER)
disp = img.crop((x, y, x + w, y + h))
emi.paste(disp, (x, y))

# 5. Side badge (printed on the scanner head, 0.06 x 0.015 m)
x, y, w, h = region("scanner_badge", 1040, 712, 512, 128)
d.rectangle([x, y, x + w, y + h], fill=(26, 28, 31))
d.rectangle([x, y + h - 14, x + w, y + h], fill=ORANGE)
d.text((x + 24, y + 14), "INS-01", font=F(B, 64), fill=WHITE)
d.text((x + 272, y + 22), "UPRAISE", font=F(C, 30), fill=GREY)
d.text((x + 272, y + 58), "3D METROLOGY", font=F(C, 30), fill=YELLOW)
grain((x, y, w, h - 14), 5, 9)

os.makedirs(OUT, exist_ok=True)
img.save(os.path.join(OUT, "T_WS_Panels_Albedo.png"))
emi.save(os.path.join(OUT, "T_WS_Panels_Emission.png"))
uv = {k: [x / S, 1 - (y + h) / S, (x + w) / S, 1 - y / S] for k, (x, y, w, h) in rects.items()}
json.dump({"size": S, "pixels": rects, "uv": uv}, open(os.path.join(HERE, "panels_atlas.json"), "w"), indent=1)
print("panels atlas:", ", ".join(rects))
