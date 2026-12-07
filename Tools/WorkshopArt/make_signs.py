"""Signage atlas for the UPRAISE workshop: original wordmark, safety signs, procedure board,
helmet anatomy poster, bin labels and clock. Writes T_WS_Signs_Albedo.png, T_WS_Signs_Emission.png
and signs_atlas.json (pixel rects -> UV rects)."""
import json
import math
import os
import sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter

OUT = sys.argv[1] if len(sys.argv) > 1 else "Textures"
S = 2048
img = Image.new("RGB", (S, S), (40, 42, 44))
emi = Image.new("RGB", (S, S), (0, 0, 0))
d = ImageDraw.Draw(img)
de = ImageDraw.Draw(emi)
B = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
R = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
C = "/usr/share/fonts/truetype/dejavu/DejaVuSansCondensed-Bold.ttf"
M = "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf"


def F(path, size):
    return ImageFont.truetype(path, size)


GRAPHITE = (34, 37, 40)
ORANGE = (240, 92, 18)
YELLOW = (240, 178, 20)
WHITE = (238, 238, 232)
BLUE = (16, 82, 160)
GREEN = (18, 140, 70)
RED = (196, 32, 36)
rects = {}


def region(name, x, y, w, h):
    rects[name] = [x, y, w, h]
    return x, y, w, h


def text_center(draw, box, txt, font, fill):
    x, y, w, h = box
    while True:
        bb = draw.textbbox((0, 0), txt, font=font)
        if bb[2] - bb[0] <= w * 0.92 or font.size <= 10:
            break
        font = ImageFont.truetype(font.path, font.size - 2)
    bb = draw.textbbox((0, 0), txt, font=font)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    draw.text((x + (w - tw) / 2 - bb[0], y + (h - th) / 2 - bb[1]), txt, font=font, fill=fill)


# 1. Training-centre wordmark banner (1600x320)
x, y, w, h = region("banner", 0, 0, 1600, 320)
d.rectangle([x, y, x + w, y + h], fill=GRAPHITE)
d.rectangle([x, y + h - 26, x + w, y + h], fill=ORANGE)
d.rectangle([x + 70, y + 70, x + 92, y + 230], fill=ORANGE)  # vertical accent bar
d.text((x + 130, y + 52), "UPRAISE", font=F(B, 150), fill=WHITE)
d.text((x + 130 + 760, y + 70), "TRAINING CENTER", font=F(C, 70), fill=(200, 204, 206))
d.text((x + 132 + 760, y + 165), "VOCATIONAL QA  /  BAY 01", font=F(C, 46), fill=YELLOW)

# 2. Bay number plate (400x320)
x, y, w, h = region("bay", 1600, 0, 448, 320)
d.rectangle([x, y, x + w, y + h], fill=YELLOW)
d.rectangle([x + 14, y + 14, x + w - 14, y + h - 14], outline=(30, 30, 30), width=8)
text_center(d, (x, y + 20, w, 90), "BAY", F(B, 70), (30, 30, 30))
text_center(d, (x, y + 100, w, 200), "01", F(B, 190), (30, 30, 30))


def mandatory(name, x, y, w, h, line1, line2, icon):
    region(name, x, y, w, h)
    d.rectangle([x, y, x + w, y + h], fill=WHITE)
    d.rectangle([x, y + int(h * 0.62), x + w, y + h], fill=BLUE)
    cx, cy, r = x + w / 2, y + h * 0.31, h * 0.24
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=BLUE)
    icon(cx, cy, r)
    text_center(d, (x, y + int(h * 0.64), w, int(h * 0.17)), line1, F(B, int(h * 0.11)), WHITE)
    text_center(d, (x, y + int(h * 0.80), w, int(h * 0.17)), line2, F(B, int(h * 0.11)), WHITE)


def glasses(cx, cy, r):
    lw = int(r * 0.12)
    for sx in (-1, 1):
        ex = cx + sx * r * 0.36
        d.ellipse([ex - r * 0.30, cy - r * 0.22, ex + r * 0.30, cy + r * 0.26], outline=WHITE, width=lw)
    d.line([cx - r * 0.07, cy - r * 0.05, cx + r * 0.07, cy - r * 0.05], fill=WHITE, width=lw)
    d.line([cx - r * 0.66, cy - r * 0.05, cx - r * 0.85, cy - r * 0.15], fill=WHITE, width=lw)
    d.line([cx + r * 0.66, cy - r * 0.05, cx + r * 0.85, cy - r * 0.15], fill=WHITE, width=lw)


def glove(cx, cy, r):
    d.rounded_rectangle([cx - r * 0.38, cy - r * 0.05, cx + r * 0.30, cy + r * 0.62], radius=int(r * 0.18), fill=WHITE)
    for i in range(4):
        fx = cx - r * 0.33 + i * r * 0.17
        d.rounded_rectangle([fx, cy - r * 0.60 + abs(i - 1.5) * r * 0.07, fx + r * 0.13, cy + r * 0.05], radius=int(r * 0.07), fill=WHITE)
    d.rounded_rectangle([cx + r * 0.22, cy + r * 0.0, cx + r * 0.62, cy + r * 0.18], radius=int(r * 0.08), fill=WHITE)


# 3. Mandatory signs (each 400x560)
mandatory("sign_glasses", 0, 340, 400, 560, "EYE PROTECTION", "REQUIRED", glasses)
mandatory("sign_gloves", 420, 340, 400, 560, "WEAR GLOVES", "IN THIS BAY", glove)

# 4. Fire extinguisher sign (300x420)
x, y, w, h = region("sign_fire", 840, 340, 300, 420)
d.rectangle([x, y, x + w, y + h], fill=RED)
cx = x + w / 2
d.rounded_rectangle([cx - 45, y + 90, cx + 45, y + 300], radius=30, fill=WHITE)
d.rectangle([cx - 20, y + 55, cx + 20, y + 95], fill=WHITE)
d.line([cx + 15, y + 65, cx + 90, y + 110], fill=WHITE, width=14)
text_center(d, (x, y + 320, w, 90), "FIRE", F(B, 64), WHITE)

# 5. First aid (300x300)
x, y, w, h = region("sign_firstaid", 1160, 340, 300, 300)
d.rectangle([x, y, x + w, y + h], fill=GREEN)
d.rectangle([x + 115, y + 50, x + 185, y + 250], fill=WHITE)
d.rectangle([x + 50, y + 115, x + 250, y + 185], fill=WHITE)

# 6. EXIT sign (illuminated, 560x220)
x, y, w, h = region("sign_exit", 1480, 340, 560, 220)
d.rectangle([x, y, x + w, y + h], fill=GREEN)
de.rectangle([x, y, x + w, y + h], fill=(10, 120, 50))
d.polygon([(x + 60, y + 110), (x + 140, y + 50), (x + 140, y + 85), (x + 200, y + 85), (x + 200, y + 135),
           (x + 140, y + 135), (x + 140, y + 170)], fill=WHITE)
de.polygon([(x + 60, y + 110), (x + 140, y + 50), (x + 140, y + 85), (x + 200, y + 85), (x + 200, y + 135),
            (x + 140, y + 135), (x + 140, y + 170)], fill=(230, 255, 235))
text_center(d, (x + 210, y, w - 230, h), "EXIT", F(B, 130), WHITE)
text_center(de, (x + 210, y, w - 230, h), "EXIT", F(B, 130), (230, 255, 235))

# 7. Electrical danger sticker (300x220)
x, y, w, h = region("sign_electric", 1480, 580, 300, 220)
d.rectangle([x, y, x + w, y + h], fill=YELLOW)
d.polygon([(x + 70, y + 30), (x + 125, y + 30), (x + 95, y + 100), (x + 140, y + 100), (x + 60, y + 195),
           (x + 85, y + 120), (x + 45, y + 120)], fill=(20, 20, 20))
d.text((x + 150, y + 50), "HIGH", font=F(B, 40), fill=(20, 20, 20))
d.text((x + 150, y + 110), "VOLTAGE", font=F(C, 32), fill=(20, 20, 20))

# 8. Procedure whiteboard (1000x620)
x, y, w, h = region("board", 0, 920, 1000, 620)
d.rectangle([x, y, x + w, y + h], fill=(236, 238, 236))
d.rectangle([x, y, x + w, y + 90], fill=GRAPHITE)
d.text((x + 36, y + 18), "SHELL INSPECTION PROCEDURE", font=F(B, 44), fill=WHITE)
steps = ["1  Wear eye protection and gloves",
         "2  Compare the suspect shell (A2)",
         "    with the reference shell (A1)",
         "3  Scan each surface area slowly",
         "4  Log every hole, dent and bulge",
         "5  Quality hold: tag the shell and report"]
for i, s in enumerate(steps):
    d.text((x + 50, y + 120 + i * 78), s, font=F(R, 44), fill=(28, 52, 110) if i % 2 == 0 else (28, 52, 110))


# 9. Helmet anatomy poster (620x860)
x, y, w, h = region("poster", 1020, 820, 620, 860)
d.rectangle([x, y, x + w, y + h], fill=(22, 40, 58))
d.rectangle([x + 20, y + 20, x + w - 20, y + 120], fill=ORANGE)
text_center(d, (x + 20, y + 20, w - 40, 100), "HELMET SHELL ANATOMY", F(B, 44), WHITE)
cx, cy = x + w / 2 - 20, y + 470
d.pieslice([cx - 210, cy - 230, cx + 210, cy + 190], 180, 360, fill=(52, 82, 110), outline=WHITE, width=6)  # shell
d.pieslice([cx - 175, cy - 195, cx + 175, cy + 155], 180, 360, fill=(230, 214, 160))  # EPS liner
d.pieslice([cx - 150, cy - 170, cx + 150, cy + 130], 180, 360, fill=(22, 40, 58))
d.rectangle([cx - 212, cy - 22, cx + 212, cy + 8], fill=(52, 82, 110), outline=WHITE, width=4)  # rim
d.polygon([(cx + 120, cy - 120), (cx + 230, cy - 30), (cx + 225, cy + 40), (cx + 150, cy + 10)], fill=(120, 160, 190))  # visor
lab = F(B, 30)
for (tx, ty, ax, ay, t) in [(x + 40, y + 160, cx - 150, cy - 160, "OUTER SHELL"),
                            (x + 40, y + 640, cx - 120, cy - 60, "EPS LINER"),
                            (x + 380, y + 640, cx + 170, cy - 10, "VISOR"),
                            (x + 380, y + 160, cx + 60, cy - 205, "CROWN")]:
    d.text((tx, ty), t, font=lab, fill=YELLOW)
    d.line([tx + 60, ty + 38 if ty < cy else ty - 4, ax, ay], fill=YELLOW, width=3)
d.text((x + 40, y + 720), "Defects to find: holes, dents,", font=F(R, 32), fill=WHITE)
d.text((x + 40, y + 765), "bulges, missing geometry.", font=F(R, 32), fill=WHITE)

# 10. Bin labels (each 300x110)
for i, (t, col) in enumerate([("QA HOLD", RED), ("PASSED", GREEN), ("REWORK", ORANGE), ("INCOMING", BLUE)]):
    x, y, w, h = region("bin_" + t.lower(), 1660 + (i % 2) * 190, 820 + (i // 2) * 130, 180, 110)
    d.rectangle([x, y, x + w, y + h], fill=WHITE)
    d.rectangle([x, y, x + 24, y + h], fill=col)
    text_center(d, (x + 24, y, w - 24, h), t, F(C, 34 if len(t) < 8 else 28), (25, 25, 25))

# 11. Clock face (300x300)
x, y, w, h = region("clock", 1660, 1100, 300, 300)
d.rectangle([x, y, x + w, y + h], fill=(30, 30, 30))
cx, cy, r = x + 150, y + 150, 140
d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(245, 245, 240))
for k in range(60):
    a = k / 60 * 2 * math.pi
    l = 22 if k % 5 == 0 else 9
    d.line([cx + math.sin(a) * (r - 8), cy - math.cos(a) * (r - 8), cx + math.sin(a) * (r - 8 - l), cy - math.cos(a) * (r - 8 - l)],
           fill=(20, 20, 20), width=6 if k % 5 == 0 else 2)
for a, L, wdt, col in [(10 / 12 * 2 * math.pi + 0.05, 75, 10, (20, 20, 20)), (2 * math.pi * 0.18, 112, 7, (20, 20, 20)),
                       (2 * math.pi * 0.62, 118, 3, RED)]:
    d.line([cx, cy, cx + math.sin(a) * L, cy - math.cos(a) * L], fill=col, width=wdt)
d.ellipse([cx - 9, cy - 9, cx + 9, cy + 9], fill=(20, 20, 20))

# 12. Locker label "PPE" (360x160)
x, y, w, h = region("label_ppe", 0, 1560, 360, 160)
d.rectangle([x, y, x + w, y + h], fill=BLUE)
text_center(d, (x, y, w, h), "PPE STORE", F(B, 54), WHITE)

# 13. Tool chest label & small labels
x, y, w, h = region("label_tools", 380, 1560, 360, 160)
d.rectangle([x, y, x + w, y + h], fill=GRAPHITE)
text_center(d, (x, y, w, h), "TOOLS / T-04", F(B, 46), YELLOW)

# 14. Monitor screen: QA queue (800x450) - lit
x, y, w, h = region("screen_queue", 0, 1740, 760, 300)
d.rectangle([x, y, x + w, y + h], fill=(8, 18, 28))
d.text((x + 24, y + 16), "QA QUEUE  /  BAY 01", font=F(B, 36), fill=(120, 200, 255))
for i, (sid, st, col) in enumerate([("SH-2041", "PASSED", (60, 210, 120)), ("SH-2042", "IN INSPECTION", (250, 190, 40)),
                                    ("SH-2043", "QUEUED", (150, 170, 190)), ("SH-2044", "QUEUED", (150, 170, 190))]):
    d.text((x + 30, y + 80 + i * 52), sid, font=F(M, 34), fill=(210, 225, 235))
    d.text((x + 260, y + 80 + i * 52), st, font=F(B, 34), fill=col)
de.rectangle([x, y, x + w, y + h], fill=(0, 0, 0))
emi.paste(img.crop((x, y, x + w, y + h)).point(lambda v: int(v * 0.85)), (x, y))

# 15. Floor stencil "INSPECTION ZONE" (900x160), yellow paint on transparent-ish dark (used as decal on concrete)
x, y, w, h = region("stencil_zone", 780, 1740, 900, 150)
d.rectangle([x, y, x + w, y + h], fill=(118, 117, 112))
text_center(d, (x, y, w, h), "INSPECTION ZONE", F(B, 96), (226, 170, 24))

# 16. Rack label
x, y, w, h = region("label_rack", 780, 1900, 500, 130)
d.rectangle([x, y, x + w, y + h], fill=GRAPHITE)
text_center(d, (x, y, w, h), "SHELL STOCK - RACK B", F(B, 40), WHITE)

# 17. Plain white (whiteboard frame fill) and plain dark
region("white", 1300, 1900, 100, 100)
d.rectangle([1300, 1900, 1400, 2000], fill=(236, 238, 236))

img = img.filter(ImageFilter.GaussianBlur(0.4))
os.makedirs(OUT, exist_ok=True)
img.save(os.path.join(OUT, "T_WS_Signs_Albedo.png"), optimize=True)
emi.save(os.path.join(OUT, "T_WS_Signs_Emission.png"), optimize=True)
uv = {k: [x / S, 1 - (y + h) / S, (x + w) / S, 1 - y / S] for k, (x, y, w, h) in rects.items()}
size = {k: [w, h] for k, (x, y, w, h) in rects.items()}
json.dump({"uv": uv, "px": size}, open(os.path.join(os.path.dirname(OUT) or ".", "signs_atlas.json"), "w"), indent=1)
print(len(rects), "regions")
