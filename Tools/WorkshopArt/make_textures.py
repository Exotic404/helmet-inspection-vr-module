"""Procedural, tileable PBR textures for the UPRAISE workshop art pass.

Every map is generated from periodic (FFT-filtered) noise, so it tiles without seams.
Outputs PNGs: *_Albedo (sRGB), *_Normal (linear, OpenGL/Unity +Y), *_Mask
(R = metallic, A = smoothness, linear).
"""
import os
import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

OUT = sys.argv[1] if len(sys.argv) > 1 else "Textures"
os.makedirs(OUT, exist_ok=True)
RNG = np.random.default_rng(20261206)


def fbm(h, w, beta=2.0, seed=None, aniso=(1.0, 1.0)):
    """Periodic fractal noise in 0..1. beta: spectral slope (higher = smoother)."""
    rng = np.random.default_rng(seed) if seed is not None else RNG
    white = rng.standard_normal((h, w))
    fy = np.fft.fftfreq(h)[:, None] * aniso[1]
    fx = np.fft.fftfreq(w)[None, :] * aniso[0]
    f = np.sqrt(fx * fx + fy * fy)
    f[0, 0] = 1.0
    spec = np.fft.fft2(white) / (f ** (beta / 2.0))
    spec[0, 0] = 0
    n = np.real(np.fft.ifft2(spec))
    n -= n.min()
    n /= max(n.max(), 1e-8)
    return n


def blur_wrap(a, radius):
    """Gaussian blur with wrap-around, via FFT."""
    h, w = a.shape
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.fftfreq(w)[None, :]
    g = np.exp(-2 * (np.pi ** 2) * (radius ** 2) * (fx * fx + fy * fy))
    return np.real(np.fft.ifft2(np.fft.fft2(a) * g))


def normal_from_height(height, strength):
    """Height (0..1, wraps) to tangent-space normal, OpenGL convention (+Y up, Unity)."""
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5
    nx = -dx * strength
    ny = dy * strength  # image rows go down; flip so +Y is up in UV space
    nz = np.ones_like(height)
    l = np.sqrt(nx * nx + ny * ny + nz * nz)
    n = np.stack([nx / l, ny / l, nz / l], axis=-1)
    return ((n * 0.5 + 0.5) * 255).clip(0, 255).astype(np.uint8)


def save_rgb(name, rgb):
    img = (np.clip(rgb, 0, 1) * 255).astype(np.uint8)
    Image.fromarray(img, "RGB").save(os.path.join(OUT, name + ".png"), optimize=True)


def save_normal(name, n):
    Image.fromarray(n, "RGB").save(os.path.join(OUT, name + ".png"), optimize=True)


def save_mask(name, metallic, smooth):
    h, w = smooth.shape
    m = np.zeros((h, w, 4), np.float32)
    m[..., 0] = metallic
    m[..., 1] = 1.0  # occlusion channel unused (lightmaps carry AO)
    m[..., 3] = smooth
    img = (np.clip(m, 0, 1) * 255).astype(np.uint8)
    Image.fromarray(img, "RGBA").save(os.path.join(OUT, name + ".png"), optimize=True)


def tint(gray, color):
    return gray[..., None] * np.array(color, np.float32)[None, None, :]


# ---------------------------------------------------------------- concrete floor (covers 2 m)
def concrete():
    S = 1024
    big = fbm(S, S, 3.2, 1)
    mid = fbm(S, S, 2.2, 2)
    fine = fbm(S, S, 0.6, 3)
    # aggregate speckles
    rng = np.random.default_rng(4)
    spk = np.zeros((S, S), np.float32)
    for _ in range(9000):
        y, x = rng.integers(0, S, 2)
        r = rng.integers(1, 3)
        spk[(y - r) % S:(y - r) % S + 2 * r, (x - r) % S:(x - r) % S + 2 * r] += rng.uniform(-1, 1)
    spk = blur_wrap(spk, 0.8)
    stains = np.clip((fbm(S, S, 3.6, 5) - 0.62) * 4.0, 0, 1)
    tone = 0.92 + (big - 0.5) * 0.16 + (mid - 0.5) * 0.08 + (fine - 0.5) * 0.06 + spk * 0.05 - stains * 0.10
    # saw-cut control joint on the tile border (2 m grid)
    joint = np.zeros((S, S), np.float32)
    jw = 3
    joint[:jw, :] = 1
    joint[:, :jw] = 1
    joint = blur_wrap(joint, 0.7)
    tone = tone * (1 - joint * 0.55)
    albedo = tint(tone, (0.47, 0.465, 0.445))
    height = mid * 0.25 + fine * 0.35 + spk * 0.6 - joint * 2.0
    save_rgb("T_WS_Concrete_Albedo", albedo)
    save_normal("T_WS_Concrete_Normal", normal_from_height(height, 1.6))
    smooth = 0.42 + (big - 0.5) * 0.22 - stains * 0.12 - joint * 0.3 + (fine - 0.5) * 0.05
    save_mask("T_WS_Concrete_Mask", np.zeros_like(smooth), smooth)


# ---------------------------------------------------------------- painted block wall (covers 1.6 m x 1.6 m)
def blockwall():
    S = 1024
    px_per_m = S / 1.6
    bw, bh, mortar = 0.40 * px_per_m, 0.20 * px_per_m, 0.010 * px_per_m
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    row = np.floor(yy / bh)
    xo = xx + (row % 2) * bw * 0.5
    col = np.floor(xo / bw)
    fx = xo - col * bw
    fy = yy - row * bh
    d = np.minimum(np.minimum(fx, bw - fx), np.minimum(fy, bh - fy))
    face = np.clip((d - mortar * 0.5) / 2.5, 0, 1)  # 0 in mortar, 1 on block face
    # per block variation
    rng = np.random.default_rng(7)
    ids = (row.astype(int) * 97 + col.astype(int) * 13) % 4096
    lut = rng.uniform(-1, 1, 4096).astype(np.float32)
    var = lut[ids]
    pits = fbm(S, S, 0.3, 8)
    pits = np.clip((pits - 0.72) * 6, 0, 1)
    soft = fbm(S, S, 2.8, 9)
    fine = fbm(S, S, 1.0, 10)
    tone = 0.95 + var * 0.018 + (soft - 0.5) * 0.06 - pits * 0.05 - (1 - face) * 0.10
    albedo = tint(tone, (0.80, 0.79, 0.76))
    height = face * 1.0 - pits * 0.25 + fine * 0.12
    height = blur_wrap(height, 0.6)
    save_rgb("T_WS_BlockWall_Albedo", albedo)
    save_normal("T_WS_BlockWall_Normal", normal_from_height(height, 3.0))
    smooth = 0.30 + face * 0.08 - pits * 0.1
    save_mask("T_WS_BlockWall_Mask", np.zeros_like(smooth), smooth)


# ---------------------------------------------------------------- powder-coat / paint detail (neutral, tinted by material colour; covers 1 m)
def paint():
    S = 512
    peel = fbm(S, S, 1.2, 11)
    soft = fbm(S, S, 3.0, 12)
    dust = np.clip((fbm(S, S, 3.4, 13) - 0.55) * 2.5, 0, 1)
    tone = 0.97 + (soft - 0.5) * 0.06 - dust * 0.05
    save_rgb("T_WS_Paint_Albedo", np.repeat(tone[..., None], 3, axis=2))
    save_normal("T_WS_Paint_Normal", normal_from_height(blur_wrap(peel, 1.2), 1.4))
    smooth = 0.62 + (soft - 0.5) * 0.10 - dust * 0.25
    save_mask("T_WS_Paint_Mask", np.zeros_like(smooth), smooth)


# ---------------------------------------------------------------- brushed / satin steel (covers 0.5 m)
def brushed():
    S = 512
    streak = fbm(S, S, 1.6, 14, aniso=(0.04, 1.0))
    soft = fbm(S, S, 3.0, 15)
    scratches = np.zeros((S, S), np.float32)
    rng = np.random.default_rng(16)
    img = Image.fromarray(np.zeros((S, S), np.uint8))
    dr = ImageDraw.Draw(img)
    for _ in range(140):
        x, y = rng.uniform(0, S, 2)
        a = rng.uniform(-0.35, 0.35)
        L = rng.uniform(15, 90)
        dr.line([(x, y), (x + np.cos(a) * L, y + np.sin(a) * L)], fill=int(rng.uniform(40, 120)), width=1)
    scratches = np.asarray(img, np.float32) / 255.0
    tone = 0.93 + (streak - 0.5) * 0.12 + (soft - 0.5) * 0.06 + scratches * 0.08
    save_rgb("T_WS_Brushed_Albedo", np.repeat(tone[..., None], 3, axis=2))
    save_normal("T_WS_Brushed_Normal", normal_from_height(streak * 0.6 + scratches * 0.3, 1.2))
    smooth = 0.58 + (streak - 0.5) * 0.15 - (soft - 0.5) * 0.1 - scratches * 0.15
    save_mask("T_WS_Brushed_Mask", np.ones_like(smooth), smooth)


# ---------------------------------------------------------------- rubber (anti-fatigue dimples, covers 0.5 m)
def rubber():
    S = 512
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    pitch = S / 20.0
    cx = (xx % pitch) - pitch / 2
    cy = (yy % pitch) - pitch / 2
    r = np.sqrt(cx * cx + cy * cy)
    dimple = np.clip(1 - r / (pitch * 0.33), 0, 1) ** 0.7
    fine = fbm(S, S, 0.8, 17)
    soft = fbm(S, S, 3.0, 18)
    wear = np.clip((fbm(S, S, 3.5, 19) - 0.6) * 3, 0, 1)
    tone = 0.95 + (soft - 0.5) * 0.12 + wear * 0.20 - dimple * 0.05
    albedo = tint(tone, (0.075, 0.075, 0.08))
    height = dimple * 1.0 + fine * 0.08
    save_rgb("T_WS_Rubber_Albedo", albedo)
    save_normal("T_WS_Rubber_Normal", normal_from_height(blur_wrap(height, 0.8), 4.0))
    smooth = 0.30 + dimple * 0.08 - wear * 0.1
    save_mask("T_WS_Rubber_Mask", np.zeros_like(smooth), smooth)


# ---------------------------------------------------------------- maple butcher block (covers 1 m along grain)
def wood():
    W, H = 1024, 1024
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    strip_px = H / 25.0  # 40 mm strips
    strip = np.floor(yy / strip_px)
    rng = np.random.default_rng(21)
    lut = rng.uniform(-1, 1, 512).astype(np.float32)
    sv = lut[strip.astype(int) % 512]
    phase = lut[(strip.astype(int) * 7 + 3) % 512] * 50
    warp = fbm(H, W, 2.4, 22, aniso=(0.25, 1.0)) * 30
    grain = 0.5 + 0.5 * np.sin((yy + warp + phase) * 0.55 + xx * 0.004)
    grain2 = fbm(H, W, 1.2, 23, aniso=(0.02, 1.0))
    fy = yy - strip * strip_px
    glue = np.clip(1 - np.minimum(fy, strip_px - fy) / 1.5, 0, 1)
    # end-butts every ~600 mm, offset per strip
    seg = (xx + lut[(strip.astype(int) * 11) % 512] * 300) % (W * 0.6)
    butt = np.clip(1 - np.minimum(seg, W * 0.6 - seg) / 1.5, 0, 1)
    tone = 0.92 + sv * 0.07 + (grain - 0.5) * 0.05 + (grain2 - 0.5) * 0.10 - glue * 0.25 - butt * 0.3
    albedo = tint(tone, (0.72, 0.56, 0.38))
    save_rgb("T_WS_Wood_Albedo", albedo)
    save_normal("T_WS_Wood_Normal", normal_from_height(grain2 * 0.4 - glue * 0.6 - butt * 0.6, 1.5))
    smooth = 0.52 + (grain2 - 0.5) * 0.08 - glue * 0.2
    save_mask("T_WS_Wood_Mask", np.zeros_like(smooth), smooth)


# ---------------------------------------------------------------- pegboard (covers 0.8 m)
def pegboard():
    S = 1024
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    pitch = S / 32.0
    cx = (xx % pitch) - pitch / 2
    cy = (yy % pitch) - pitch / 2
    r = np.sqrt(cx * cx + cy * cy)
    hole = np.clip((pitch * 0.15 - r) / 1.2 + 0.5, 0, 1)
    soft = fbm(S, S, 2.8, 24)
    fine = fbm(S, S, 0.7, 25)
    tone = (0.95 + (soft - 0.5) * 0.08 + (fine - 0.5) * 0.04) * (1 - hole * 0.92)
    albedo = tint(tone, (0.30, 0.33, 0.35))
    save_rgb("T_WS_Pegboard_Albedo", albedo)
    save_normal("T_WS_Pegboard_Normal", normal_from_height(blur_wrap(1 - hole, 0.8) + fine * 0.05, 3.0))
    smooth = 0.40 - hole * 0.3 + (soft - 0.5) * 0.05
    save_mask("T_WS_Pegboard_Mask", np.zeros_like(smooth), smooth)


# ---------------------------------------------------------------- hazard stripes (covers 0.5 m)
def hazard():
    S = 512
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    period = S / 4.0
    band = ((xx + yy) % period) < period / 2
    wear = np.clip((fbm(S, S, 1.8, 26) - 0.66) * 4, 0, 1)
    soft = fbm(S, S, 3.0, 27)
    yellow = np.array([0.93, 0.68, 0.06])
    black = np.array([0.05, 0.05, 0.055])
    under = np.array([0.42, 0.42, 0.40])
    col = np.where(band[..., None], yellow, black)
    col = col * (0.95 + (soft[..., None] - 0.5) * 0.1)
    col = col * (1 - wear[..., None]) + under * wear[..., None]
    save_rgb("T_WS_Hazard_Albedo", col)
    save_normal("T_WS_Hazard_Normal", normal_from_height(blur_wrap(1 - wear, 1.0), 1.5))
    smooth = 0.55 - wear * 0.3
    save_mask("T_WS_Hazard_Mask", np.zeros_like(smooth), smooth)


# ---------------------------------------------------------------- corrugated roller-door / deck detail (covers 1 m)
def corrugated():
    S = 512
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    rib = 0.5 + 0.5 * np.cos(yy / S * 2 * np.pi * 12)
    soft = fbm(S, S, 3.0, 28)
    tone = 0.92 + (soft - 0.5) * 0.08 - (1 - rib) * 0.06
    save_rgb("T_WS_Corrugated_Albedo", np.repeat(tone[..., None], 3, axis=2))
    save_normal("T_WS_Corrugated_Normal", normal_from_height(rib, 6.0))
    smooth = 0.55 + (soft - 0.5) * 0.1
    save_mask("T_WS_Corrugated_Mask", np.zeros_like(smooth), smooth)


for fn in (concrete, blockwall, paint, brushed, rubber, wood, pegboard, hazard, corrugated):
    fn()
    print("built", fn.__name__)
