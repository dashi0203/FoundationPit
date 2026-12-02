"""生成全部贴图（系统 Python：PIL + numpy）。

用法：python3 -I make_textures.py <Poly Haven 缓存目录> <输出 Textures 目录> [只生成这些名字...]

Poly Haven 的 1k diffuse 下载到缓存目录（只当数据读），这里做：
3x3 环绕缩放（保持无缝）-> 调色（降饱和、偏冷、压暗）-> 15 位色 + Bayer 抖动（PS1 味）。
文字、表盘、铭牌、图集全部用 PIL 画。
"""
import math
import os
import zlib
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from texdefs import ATLAS, TEX  # noqa: E402
import ph_fetch  # noqa: E402

CACHE = None
FONT_RU = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
FONT_RU_B = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
FONT_COND = "/usr/share/fonts/truetype/dejavu/DejaVuSansCondensed-Bold.ttf"
FONT_MONO_B = "/usr/share/fonts/truetype/dejavu/DejaVuSansMono-Bold.ttf"
FONT_SERIF_B = "/usr/share/fonts/truetype/dejavu/DejaVuSerif-Bold.ttf"
if not os.path.exists(FONT_COND):
    FONT_COND = FONT_RU_B


def font(path, size):
    return ImageFont.truetype(path, size)


# ---------------------------------------------------------------- 基础工具
def src(aid):
    return Image.open(ph_fetch.fetch(CACHE, aid)).convert("RGB")


def tile_img(im, reps):
    w, h = im.size
    out = Image.new("RGB", (w * reps, h * reps))
    for i in range(reps):
        for j in range(reps):
            out.paste(im, (i * w, j * h))
    return out


def seamless_resize(im, w, h=None, reps=1):
    """环绕缩放：先拼 3x3 再缩，取中间一块，边缘保持无缝。"""
    h = h or w
    if reps > 1:
        im = tile_img(im, reps)
    big = tile_img(im, 3)
    big = big.resize((w * 3, h * 3), Image.LANCZOS)
    return big.crop((w, h, 2 * w, 2 * h))


def A(im):
    return np.asarray(im.convert("RGB"), dtype=np.float32) / 255.0


def I(a):
    return Image.fromarray(np.clip(a * 255.0 + 0.5, 0, 255).astype(np.uint8))


def grade(a, sat=1.0, tint=(1, 1, 1), bright=1.0, contrast=1.0, gamma=1.0, lift=0.0):
    lum = (a * np.array([0.299, 0.587, 0.114], np.float32)).sum(-1, keepdims=True)
    a = lum + (a - lum) * sat
    m = a.mean()
    a = (a - m) * contrast + m
    a = np.clip(a, 0, 1) ** gamma
    a = a * np.array(tint, np.float32) * bright + lift
    return np.clip(a, 0, 1)


BAYER = np.array([[0, 8, 2, 10], [12, 4, 14, 6], [3, 11, 1, 9], [15, 7, 13, 5]], np.float32) / 16.0 - 0.5


def psx(a, bits=5, dither=0.8):
    """量化到 15 位色 + 4x4 Bayer 抖动。"""
    h, w = a.shape[:2]
    lv = (1 << bits) - 1
    d = np.tile(BAYER, (h // 4 + 1, w // 4 + 1))[:h, :w][..., None] * dither
    return np.clip(np.floor(a * lv + 0.5 + d) / lv, 0, 1)


def wrap_noise(size, cells, seed, h=None):
    """无缝值噪声：低分辨率随机网格 + 环绕双三次放大。"""
    h = h or size
    rng = np.random.default_rng(seed)
    g = rng.random((max(1, int(cells * h / size)), cells)).astype(np.float32)
    im = Image.fromarray((g * 255).astype(np.uint8), "L").convert("RGB")
    im = tile_img(im, 3).resize((size * 3, h * 3), Image.BICUBIC).crop((size, h, 2 * size, 2 * h))
    return np.asarray(im, np.float32)[..., 0] / 255.0


def fbm(size, seed, octaves=(4, 8, 16, 32), h=None):
    acc = 0
    amp = 1.0
    tot = 0
    for i, c in enumerate(octaves):
        acc = acc + wrap_noise(size, c, seed + i * 17, h) * amp
        tot += amp
        amp *= 0.55
    return acc / tot


def save(name, a_or_im, quant=True, bits=5, dither=0.8):
    W, H, _ = TEX[name]
    if isinstance(a_or_im, Image.Image):
        a = A(a_or_im)
    else:
        a = a_or_im
    assert a.shape[1] == W and a.shape[0] == H, (name, a.shape, W, H)
    if quant:
        a = psx(a, bits, dither)
    I(a).save(os.path.join(OUT, name + ".png"))
    print("  ", name, W, "x", H)


def ss_canvas(w, h, k, color):
    im = Image.new("RGB", (w * k, h * k), color)
    return im, ImageDraw.Draw(im)


def down(im, w, h):
    return im.resize((w, h), Image.LANCZOS)


def text_center(d, xy, s, f, fill, anchor="mm"):
    d.text(xy, s, font=f, fill=fill, anchor=anchor)


def fit_font(path, s, max_w, max_h, start=200):
    size = start
    while size > 4:
        f = font(path, size)
        b = f.getbbox(s)
        if b[2] - b[0] <= max_w and b[3] - b[1] <= max_h:
            return f
        size -= 1
    return font(path, 4)


def grime(a, seed, amount=0.25, cells=(3, 6, 12)):
    n = fbm(a.shape[1], seed, cells, h=a.shape[0])
    return a * (1 - amount * (n[..., None] - 0.3).clip(0, 1) * 1.6)


def tex_from(aid, w, reps=1, **g):
    return grade(A(seamless_resize(src(aid), w, reps=reps)), **g)


# ---------------------------------------------------------------- 平铺贴图
def make_tileables():
    # 坑壁岩石（层状，偏冷灰褐）
    a = tex_from("cliff_side", 128, sat=0.35, tint=(0.95, 0.95, 1.0), bright=0.85, contrast=1.15, gamma=1.1)
    save("tex_rock", a)
    a = tex_from("dark_rock", 128, sat=0.3, tint=(0.92, 0.95, 1.0), bright=1.25, contrast=1.0, gamma=0.75)
    save("tex_rock_dark", a)
    a = tex_from("concrete_slab_wall", 128, sat=0.25, tint=(0.95, 0.96, 1.0), bright=0.72, contrast=1.2)
    b = tex_from("dirty_concrete", 128, sat=0.25, bright=0.8)
    a = a * 0.6 + b * 0.4
    a = grime(a, 11, 0.35)
    save("tex_concrete_wall", a)
    # 雪（2026-12-02 改成自己生成：snow_02 里有一道道棕色的小树枝 / 泥印，铺满一地像写满了字）
    # 白里带一点冷蓝的大块明暗 + 风吹出来的细雪纹（斜向、被噪声扭一下）+ 细颗粒
    W = TEX["tex_snow"][0]
    big = fbm(W, 61, (2, 4, 8))
    yy, xx = np.mgrid[0:W, 0:W].astype(np.float32) / W
    warp = fbm(W, 62, (3, 6)) - 0.5
    ripple = np.sin((xx * 9 + yy * 4 + warp * 1.6) * 2 * math.pi) * 0.5 + 0.5          # 环绕无缝：整数个周期
    ripple2 = np.sin((xx * 17 - yy * 7 + warp * 2.2) * 2 * math.pi) * 0.5 + 0.5
    grain = fbm(W, 63, (64, 128))
    v = 0.5 + 0.55 * (big - 0.5) + 0.06 * (ripple - 0.5) * (0.4 + big) + 0.03 * (ripple2 - 0.5) + 0.1 * (grain - 0.5)
    v = np.clip(v, 0, 1)[..., None]
    shade = np.array([0.74, 0.79, 0.86], np.float32)   # 背阴处偏冷蓝
    lit = np.array([0.93, 0.95, 0.97], np.float32)
    a = shade + (lit - shade) * v
    save("tex_snow", a, dither=0.5)
    # 坑口漏斗的冻土砂砾（2026-12-02 改成偏灰、霜更多：以前的棕色在冰下面露出一圈很突兀）
    soil = tex_from("brown_mud_02", 128, sat=0.25, tint=(0.95, 0.95, 0.97), bright=0.85, contrast=1.15)
    frost = tex_from("snow_03", 128, sat=0.2)
    m = np.clip((frost.mean(-1, keepdims=True) - 0.62) * 3.0, 0, 1) * 0.75
    a = soil * (1 - m) + np.array([0.80, 0.83, 0.87], np.float32) * m
    save("tex_frozen_soil", a)

    # 锤纹漆（灰绿）：底色 + 环绕噪声做出"锤点"
    def hammer(base, seed, w=128, var=0.10):
        """锤纹：随机小凹坑，左上来光，环绕无缝。"""
        rng = np.random.default_rng(seed)
        sh = np.zeros((w, w), np.float32)
        yy, xx = np.mgrid[0:w, 0:w].astype(np.float32)
        for _ in range(260):
            cx, cy = rng.random(2) * w
            r = 2.0 + rng.random() * 3.5
            dx = (xx - cx + w / 2) % w - w / 2
            dy = (yy - cy + w / 2) % w - w / 2
            dd = np.sqrt(dx * dx + dy * dy)
            m = np.clip(1 - dd / r, 0, 1)
            sh += m * (dx + dy) / (r * 1.4)
        sh = np.clip(sh, -1, 1)
        n = fbm(w, seed + 2, (4, 8))
        a = np.ones((w, w, 3), np.float32) * np.array(base, np.float32)
        return a * (1 + var * sh + 0.06 * (n - 0.5))[..., None]
    base = hammer((0.42, 0.48, 0.42), 5, var=0.16)
    wear = tex_from("green_metal_rust", 128, sat=0.25)
    wl = wear.mean(-1, keepdims=True)
    a = base * (0.75 + 0.5 * wl)
    save("tex_console_paint", a)
    base = hammer((0.34, 0.47, 0.40), 8, var=0.16)
    wear = tex_from("green_metal_rust", 128, sat=0.5)
    rustm = np.clip((wear[..., 0:1] - wear[..., 1:2]) * 4, 0, 1)
    a = base * (0.8 + 0.4 * wear.mean(-1, keepdims=True))
    a = a * (1 - rustm) + np.array([0.35, 0.22, 0.14], np.float32) * rustm
    save("tex_paint_green", a)

    a = tex_from("rusty_metal_05", 128, sat=0.32, tint=(0.93, 0.94, 0.97), bright=0.72, contrast=1.15, gamma=1.05)
    save("tex_steel_dark", a)
    a = tex_from("rust_coarse_01", 128, sat=0.7, bright=0.8, contrast=1.1)
    save("tex_steel_rust", a)
    a = tex_from("rusty_metal_03", 128, sat=0.85, tint=(1.0, 0.95, 0.85), bright=0.85, contrast=1.1)
    save("tex_paint_yellow", a)
    plate = tex_from("metal_plate", 128, reps=2, sat=0.2, tint=(0.96, 0.97, 1.0), bright=1.25, contrast=1.25)
    save("tex_checker_plate", plate)
    # 平台甲板：花纹板 3 m（0.5 m 一块 -> 6x6），黄漆 0.5 m 网格线
    deck = tex_from("metal_plate", 256, reps=6, sat=0.2, tint=(0.96, 0.97, 1.0), bright=1.45, contrast=1.2)
    deck = grime(deck, 21, 0.15, cells=(6, 12))
    im = I(deck)
    yl = A(seamless_resize(src("rusty_metal_03"), 256, reps=3))
    ylm = np.zeros((256, 256), np.float32)
    for i in range(7):
        p = int(round(i * 256 / 6))
        for k in range(-2, 2):
            q = (p + k) % 256
            ylm[q, :] = 1
            ylm[:, q] = 1
    wearn = fbm(256, 31, (16, 32, 64))
    ylm = ylm * np.clip((wearn - 0.33) * 6, 0, 1)
    yellow = np.array([0.80, 0.62, 0.12], np.float32) * (0.75 + 0.35 * yl.mean(-1, keepdims=True))
    a = deck * (1 - ylm[..., None]) + yellow * ylm[..., None]
    save("tex_platform_deck", a)

    a = tex_from("dirty_concrete", 128, sat=0.3, tint=(0.95, 0.96, 1.0), bright=0.82, contrast=1.15)
    save("tex_concrete_old", a)
    a = tex_from("factory_brick", 128, sat=0.75, tint=(1.0, 0.95, 0.92), bright=0.8, contrast=1.1)
    a = grime(a, 41, 0.25)
    save("tex_brick", a)
    a = tex_from("rusty_corrugated_iron", 128, sat=0.55, tint=(0.95, 0.95, 0.95), bright=0.8, contrast=1.1)
    g = tex_from("corrugated_iron_02", 128, sat=0.2, bright=0.75)
    mask = np.clip((fbm(128, 201, (4, 8, 16)) - 0.42) * 3, 0, 1)[..., None]   # 一块锈一块灰
    a = a * mask + g * (1 - mask)
    x = np.arange(128)
    wave = 0.82 + 0.18 * np.sin(x / 128 * 2 * np.pi * 20)   # 波纹：每 10 cm 一道
    a = a * wave[None, :, None]
    save("tex_corrugated_rust", a)
    a = tex_from("corrugated_iron_02", 128, sat=0.3, tint=(0.95, 0.97, 1.0), bright=0.85, contrast=1.3)
    a = grime(a, 43, 0.3)
    save("tex_roof_tin", a)
    a = tex_from("weathered_planks", 128, sat=0.45, tint=(1.0, 0.97, 0.95), bright=1.0, contrast=1.1)
    save("tex_wood_planks", a)
    a = tex_from("old_planks_02", 128, sat=0.5, bright=1.05, contrast=1.05)
    save("tex_wood_old", a)
    a = tex_from("grey_plaster", 128, reps=2, sat=0.3, tint=(0.95, 0.96, 0.98), bright=0.8, contrast=1.3)
    a = grime(a, 45, 0.35)
    save("tex_plaster", a)
    a = tex_from("rusty_metal_04", 128, sat=0.5, bright=0.5, contrast=1.2, gamma=1.1)
    save("tex_iron_dark", a)
    a = tex_from("rusty_metal_02", 128, sat=0.35, tint=(1.0, 0.99, 0.96), bright=1.0, contrast=0.9, lift=0.04)
    save("tex_paint_white", a)
    a = tex_from("blue_metal_plate", 128, sat=0.4, tint=(0.95, 1.0, 1.05), bright=1.25, contrast=1.1)
    save("tex_paint_blue", a)

    # 条纹床垫布（蓝灰条纹，脏）
    w = 128
    x = np.arange(w)
    stripe = ((x // 6) % 2 == 0).astype(np.float32)
    a = np.ones((w, w, 3), np.float32) * np.array([0.72, 0.72, 0.68], np.float32)
    a = a * (1 - 0.35 * stripe[None, :, None] * np.array([1.0, 0.7, 0.3], np.float32))
    a = a * (0.85 + 0.25 * fbm(w, 51, (4, 8, 16)))[..., None]
    a = grime(a, 52, 0.4)
    save("tex_fabric", a)

    # 冰：蓝白、竖向条纹、气泡
    n = fbm(128, 61, (4, 8, 32))
    streak = wrap_noise(128, 32, 62, 128)
    streak = np.asarray(Image.fromarray((streak * 255).astype(np.uint8)).resize((128, 128)), np.float32) / 255
    v = np.clip(0.55 + 0.35 * n + 0.15 * streak, 0, 1)
    a = np.stack([v * 0.78, v * 0.88, v * 0.97], -1) + 0.05
    save("tex_ice", a)


# ---------------------------------------------------------------- 控制台贴图
def make_console():
    """控制台贴图。数字和布局按代码约定（见 Docs/ArtPreview/README.md 的"控制台贴图约定"）。"""
    K = 4
    INK = (26, 28, 30)

    # ---- 表盘 128x128：圆心在正中，表面圆直径 = 92 %，外圈黑胶木边。
    # 刻度：7:30 方向（相对正上方 -135°）顺时针扫 270° 到 4:30 方向（+135°），读数 0 -> 1.5。
    # 白 0-0.85、黄 0.85-1.30、红 1.30-1.50；大刻度每 0.25（7 个），小刻度每 0.05。没有指针。
    S = 128 * K
    im, d = ss_canvas(128, 128, K, (14, 13, 12))
    c = S / 2
    d.ellipse((0, 0, S - 1, S - 1), fill=(22, 21, 20))                      # 胶木边
    d.ellipse((S * 0.02, S * 0.02, S * 0.98, S * 0.98), outline=(48, 46, 44), width=K)
    R2 = S * 0.46                                                          # 表面 92 %
    d.ellipse((c - R2, c - R2, c + R2, c + R2), fill=(234, 228, 208))

    def pil_ang(v):  # 读数 -> PIL 角度（0 = 3 点钟方向，顺时针为正）
        cw_from_top = -135 + 270 * (v / 1.5)
        return cw_from_top - 90

    Ra = S * 0.40
    w = int(S * 0.05)
    for v0, v1, col in ((0.0, 0.85, (252, 252, 248)), (0.85, 1.30, (232, 176, 28)), (1.30, 1.50, (196, 38, 30))):
        d.arc((c - Ra, c - Ra, c + Ra, c + Ra), pil_ang(v0), pil_ang(v1), fill=col, width=w)
    d.arc((c - Ra - K, c - Ra - K, c + Ra + K, c + Ra + K), pil_ang(0) - 0.5, pil_ang(1.5) + 0.5, fill=(40, 40, 38), width=int(1.5 * K))
    d.arc((c - Ra + w, c - Ra + w, c + Ra - w, c + Ra - w), pil_ang(0), pil_ang(1.5), fill=(40, 40, 38), width=int(1.5 * K))
    for i in range(31):
        v = i * 0.05
        a = math.radians(pil_ang(v))
        major = i % 5 == 0
        r0 = Ra - w - (S * 0.075 if major else S * 0.035)
        r1 = Ra + K
        d.line((c + math.cos(a) * r0, c + math.sin(a) * r0, c + math.cos(a) * r1, c + math.sin(a) * r1),
               fill=INK, width=int(K * (2.4 if major else 1.2)))
    fnum = font(FONT_RU_B, int(S * 0.085))
    for v, s in ((0, "0"), (0.5, "0,5"), (1.0, "1"), (1.5, "1,5")):
        a = math.radians(pil_ang(v))
        rr = Ra - w - S * 0.15
        text_center(d, (c + math.cos(a) * rr, c + math.sin(a) * rr), s, fnum, INK)
    text_center(d, (c, c + S * 0.30), "НАГРУЗКА", font(FONT_RU_B, int(S * 0.062)), (70, 68, 62))
    a = A(down(im, 128, 128))
    save("tex_gauge_face", a, bits=6, dither=0.35)

    # ---- 计数器数字条 40x528：11 格等高（每格 40x48，宽:高 = 1:1.2），从上到下 0 1 … 9 0
    W, H, _ = TEX["tex_digits"]
    cell = H // 11
    for name, ink in (("tex_digits", (16, 16, 16)), ("tex_digits_red", (198, 22, 18))):
        im, d = ss_canvas(W, H, K, (240, 238, 230))
        f = fit_font(FONT_MONO_B, "0", W * 0.8 * K, cell * 0.78 * K, start=int(cell * K))
        for i, ch in enumerate("01234567890"):
            text_center(d, (W * K / 2, (i * cell + cell / 2) * K), ch, f, ink)
        a = A(down(im, W, H))
        save(name, a, bits=6, dither=0.25)

    # ---- 立柱刻度 64x512：上端 = 0 m，下端 = 坑底 256 m（线性，y_px = depth / 256 * 512）。2026-12-02 坑从 150 m 加深到 256 m。
    # 刻度和数字都在左半边（x < 32），右半边是浅米色底，留给代码画限位夹和指针。
    W, H = 64, 512
    im, d = ss_canvas(W, H, K, (228, 222, 202))
    d.rectangle((0, 0, 32 * K, H * K), fill=(214, 206, 182))
    fs = font(FONT_COND, int(9.5 * K))
    DEPTH = 256
    for mtr in list(range(0, DEPTH + 1, 10)) + [DEPTH]:
        y = mtr / DEPTH * H * K
        y = min(max(y, K), H * K - K)
        big = mtr % 50 == 0 or mtr == DEPTH
        L = 13 if big else 6
        d.line((0, y, L * K, y), fill=INK, width=int(K * (2.0 if big else 1.2)))
        if big and not (mtr == 250 and DEPTH - mtr < 10):
            anchor = "lt" if mtr == 0 else ("lb" if mtr == DEPTH else "lm")
            d.text((14 * K, y + (K if mtr == 0 else -K if mtr == DEPTH else 0)), str(mtr), font=fs, fill=INK, anchor=anchor)
    d.line((32 * K, 0, 32 * K, H * K), fill=(150, 144, 126), width=K)
    a = A(down(im, W, H))
    a = grime(a, 71, 0.12)
    save("tex_column_scale", a, bits=6, dither=0.35)

    # ---- 铝铭牌
    def alu(w, h, seed):
        n = np.random.default_rng(seed).random((h, 1)).astype(np.float32)
        streak = np.repeat(n, w, 1)
        streak = np.asarray(Image.fromarray((streak * 255).astype(np.uint8)).filter(ImageFilter.BoxBlur(1)), np.float32) / 255
        m_ = max(w, h)
        noise = fbm(m_, seed + 3, (4, 8))
        noise = np.asarray(Image.fromarray((noise * 255).astype(np.uint8)).resize((w, h)), np.float32) / 255
        v = 0.70 + 0.08 * streak + 0.12 * noise
        return np.stack([v * 0.98, v * 1.0, v * 1.02], -1)

    def plate(name, lines, extra=None):
        W, H, _ = TEX[name]
        im = I(alu(W * K, H * K, zlib.crc32(name.encode()) % 1000))
        d = ImageDraw.Draw(im)
        bw = max(2, int(1.2 * K))
        d.rectangle((bw, bw, W * K - bw - 1, H * K - bw - 1), outline=(72, 74, 76), width=bw)
        r = 2.0 * K
        for sx, sy in ((4.5, 4.5), (W - 4.5, 4.5), (4.5, H - 4.5), (W - 4.5, H - 4.5)):  # 四角铆钉
            d.ellipse((sx * K - r, sy * K - r, sx * K + r, sy * K + r), fill=(150, 152, 154), outline=(60, 60, 62), width=K // 2 + 1)
            d.ellipse((sx * K - r * 0.6, sy * K - r * 0.7, sx * K, sy * K - r * 0.1), fill=(205, 207, 210))
        if extra:
            extra(d, W * K, H * K)
        for (s, cx, cy, fw, fh) in lines:
            f = fit_font(FONT_RU_B, s, fw * K, fh * K, start=int(fh * K * 1.3))
            text_center(d, (cx * K, cy * K), s, f, INK)
        a = A(down(im, W, H))
        a = grime(a, zlib.crc32(name.encode()) % 777, 0.10)
        save(name, a, bits=6, dither=0.35)

    plate("tex_plate_title", [("ПУЛЬТ УПРАВЛЕНИЯ ПОДЪЁМОМ · ПУ-4", 256, 32, 480, 26)])
    for nm, s in (("tex_plate_vkl", "ВКЛ"), ("tex_plate_tochno", "ТОЧНО"), ("tex_plate_stop", "СТОП"),
                  ("tex_plate_pitanie", "ПИТАНИЕ"), ("tex_plate_glubina", "ГЛУБИНА, М")):
        plate(nm, [(s, 64, 16, 104, 17)])

    # ХОД 64x320（1:5）：7 格等高，从上到下 3 2 1 0 1 2 3，第 i 格中心 y = (i + 0.5) / 7 * 320。
    # 0 那格加框突出；右边一列：上 ↑、中间竖刻 ХОД、下 ↓。
    def khod(d, W_, H_):
        cellh = H_ / 7
        f = font(FONT_RU_B, int(22 * K))
        for i, s in enumerate("3210123"):
            cy = (i + 0.5) * cellh
            if s == "0":
                d.rectangle((6 * K, cy - 17 * K, 40 * K, cy + 17 * K), fill=INK)
                text_center(d, (23 * K, cy), "0", font(FONT_RU_B, int(26 * K)), (215, 218, 220))
            else:
                text_center(d, (23 * K, cy), s, f, INK)
            if 0 < i < 7:
                d.line((8 * K, i * cellh, 38 * K, i * cellh), fill=(120, 122, 124), width=K // 2 + 1)
        ax = 53 * K
        for cy, up in ((0.5 * cellh, True), (6.5 * cellh, False)):
            s_ = 1 if up else -1
            d.polygon([(ax - 6 * K, cy + 4 * K * s_), (ax, cy - 6 * K * s_), (ax + 6 * K, cy + 4 * K * s_)], fill=INK)
            d.line((ax, cy + 2 * K * s_, ax, cy + 12 * K * s_), fill=INK, width=int(2.5 * K))
        t = Image.new("RGB", (int(cellh * 3), 16 * K), (255, 255, 255))
        td = ImageDraw.Draw(t)
        text_center(td, (t.size[0] / 2, t.size[1] / 2), "ХОД", font(FONT_RU_B, int(14 * K)), (0, 0, 0))
        t = t.rotate(90, expand=True)
        mask = Image.fromarray((255 - np.asarray(t.convert("L"))).astype(np.uint8))
        d._image.paste(Image.new("RGB", t.size, INK), (int(ax - t.size[0] / 2), int(H_ / 2 - t.size[1] / 2)), mask)
    plate("tex_plate_khod", [], extra=khod)

    # 平面铭牌 256x227（372:330）。代码在上面画四个表盘：圆心 (26.9 %, 29.7 %) (73.1 %, 29.7 %)
    # (26.9 %, 69.1 %) (73.1 %, 69.1 %)，直径 = 宽度的 25.8 %；表盘右下方留小灯位置。
    # 一张小地图：站在控制台前看过去（控制台在平台 −X 边，玩家朝 −X，护栏门在右手边）。
    # 轮廓矩形 8 %-92% x 7 %-93 %；上边中间小框 ПУЛЬТ（控制台这一边），右边中间门洞 + ДВЕРЬ（竖排）；
    # 编号刻在每个表盘外侧（左列在左边、右列在右边），上排 3 2、下排 4 1（2026-12-01 控制台转到 −X 边）。
    def plan(d, W_, H_):
        lw = int(2.2 * K)
        x0, x1 = 0.08 * W_, 0.92 * W_
        y0, y1 = 0.07 * H_, 0.93 * H_
        gy0, gy1 = 0.38 * H_, 0.62 * H_   # 门洞在右边中间（1 m / 3 m）
        d.line((x0, y0, x1, y0), fill=INK, width=lw)
        d.line((x0, y0, x0, y1), fill=INK, width=lw)
        d.line((x0, y1, x1, y1), fill=INK, width=lw)
        d.line((x1, y0, x1, gy0), fill=INK, width=lw)
        d.line((x1, gy1, x1, y1), fill=INK, width=lw)
        for gy in (gy0, gy1):  # 门洞两侧短横线
            d.line((x1 - 5 * K, gy, x1 + 3 * K, gy), fill=INK, width=lw)
        # ПУЛЬТ 小框（压在上边线中间）
        bx0, bx1 = 0.385 * W_, 0.615 * W_
        by0, by1 = y0 - 1 * K, y0 + 15 * K
        d.rectangle((bx0, by0, bx1, by1), fill=(185, 188, 190), outline=INK, width=int(1.6 * K))
        f = fit_font(FONT_RU_B, "ПУЛЬТ", (bx1 - bx0) - 8 * K, (by1 - by0) - 5 * K)
        text_center(d, ((bx0 + bx1) / 2, (by0 + by1) / 2 + K * 0.5), "ПУЛЬТ", f, INK)
        # ДВЕРЬ：竖排贴在右边门洞上
        f = fit_font(FONT_RU_B, "ДВЕРЬ", (gy1 - gy0) + 6 * K, 11 * K)
        t = Image.new("RGB", (int(gy1 - gy0 + 8 * K), 14 * K), (255, 255, 255))
        td = ImageDraw.Draw(t)
        text_center(td, (t.size[0] / 2, t.size[1] / 2), "ДВЕРЬ", f, (0, 0, 0))
        t = t.rotate(-90, expand=True)
        mask = Image.fromarray((255 - np.asarray(t.convert("L"))).astype(np.uint8))
        d._image.paste(Image.new("RGB", t.size, INK), (int(x1 + 1.5 * K - t.size[0] / 2), int(H_ / 2 - t.size[1] / 2)), mask)
        # 编号：表盘外侧，偏上
        R = 0.129 * W_
        fnum = font(FONT_RU_B, int(13 * K))
        rr = 8 * K
        for s, (cx, cy, side) in (("3", (0.269, 0.297, -1)), ("2", (0.731, 0.297, 1)),
                                  ("4", (0.269, 0.691, -1)), ("1", (0.731, 0.691, 1))):
            px = cx * W_ + side * (R + 0.6 * K) * 0.86
            py = cy * H_ - R * 0.78
            px = px + side * rr * 0.4
            d.ellipse((px - rr, py - rr, px + rr, py + rr), fill=INK)
            text_center(d, (px, py + K * 0.5), s, fnum, (215, 218, 220))
    plate("tex_plate_plan", [], extra=plan)


# ---------------------------------------------------------------- 建筑图集
def make_building_atlas():
    K = 4
    W, H, _ = TEX["tex_atlas_building"]
    wall = I(tex_from("grey_plaster", W * K, reps=2, sat=0.3, bright=0.75))
    im = wall.copy()
    d = ImageDraw.Draw(im)
    R = ATLAS["tex_atlas_building"]
    wood = seamless_resize(src("weathered_planks"), 256 * K)
    wood_a = grade(A(wood), sat=0.4, bright=0.8)
    paint = I(grade(A(seamless_resize(src("rusty_metal_04"), 128 * K)), sat=0.5, bright=0.7))
    planks = I(grade(A(seamless_resize(src("old_planks_02"), 128 * K)), sat=0.5, bright=0.9))

    def box(key):
        x, y, w, h = R[key]
        return x * K, y * K, (x + w) * K, (y + h) * K

    def window(key, glass, lit=False, frost=False, boarded=False):
        x0, y0, x1, y1 = box(key)
        frame = (205, 200, 185) if not boarded else (120, 110, 95)
        d.rectangle((x0, y0, x1, y1), fill=(70, 66, 60))  # 窗洞阴影
        fw = 5 * K
        d.rectangle((x0 + 2 * K, y0 + 2 * K, x1 - 2 * K, y1 - 6 * K), fill=frame)
        gx0, gy0, gx1, gy1 = x0 + fw, y0 + fw, x1 - fw, y1 - 6 * K - fw
        mx = (gx0 + gx1) / 2
        ty = gy0 + (gy1 - gy0) * 0.3
        for (a0, b0, a1, b1) in ((gx0, ty + 2 * K, mx - 1.5 * K, gy1), (mx + 1.5 * K, ty + 2 * K, gx1, gy1), (gx0, gy0, gx1, ty - 2 * K)):
            if lit:
                g = Image.new("RGB", (int(a1 - a0), int(b1 - b0)), (250, 200, 110))
                gd = ImageDraw.Draw(g)
                gd.rectangle((0, 0, g.size[0], g.size[1] * 0.25), fill=(255, 220, 150))
                gd.rectangle((0, g.size[1] * 0.55, g.size[0] * 0.4, g.size[1]), fill=(200, 140, 70))  # 窗帘
                im.paste(g, (int(a0), int(b0)))
            else:
                d.rectangle((a0, b0, a1, b1), fill=glass)
                d.line((a0, b1, a1, b0), fill=tuple(min(255, c + 25) for c in glass), width=2 * K)
            if frost:
                d.rectangle((a0, b1 - (b1 - b0) * 0.35, a1, b1), fill=(215, 225, 232))
                for k in range(6):
                    xx = a0 + (a1 - a0) * (k + 0.5) / 6
                    d.ellipse((xx - 3 * K, b1 - (b1 - b0) * 0.45, xx + 3 * K, b1 - (b1 - b0) * 0.3), fill=(210, 220, 228))
        # 窗台（白铁皮）+ 窗台上的雪
        d.rectangle((x0, y1 - 6 * K, x1, y1 - 2 * K), fill=(150, 150, 148))
        d.rectangle((x0, y1 - 8 * K, x1, y1 - 5 * K), fill=(236, 240, 244))
        if boarded:
            for k, ang in enumerate((-8, 6, -3)):
                yy = y0 + (y1 - y0) * (0.25 + 0.25 * k)
                b = planks.crop((0, k * 40 * K, x1 - x0, k * 40 * K + 9 * K)).rotate(ang, expand=True, fillcolor=(255, 0, 255))
                mask = Image.fromarray(((np.asarray(b)[..., 1] > 0) | (np.asarray(b)[..., 0] < 250)).astype(np.uint8) * 255)
                im.paste(b, (int(x0), int(yy)), mask)

    window("win_dark", (40, 48, 58))
    window("win_lit", (40, 48, 58), lit=True)
    window("win_frost", (70, 82, 92), frost=True)
    window("win_boarded", (30, 32, 34), boarded=True)

    # 铁门：铁皮 + 加强筋 + 门把手 + 底部锈
    x0, y0, x1, y1 = box("door_metal")
    im.paste(paint.crop((0, 0, x1 - x0, y1 - y0)), (x0, y0))
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(35, 35, 33), width=3 * K)
    for fy in (0.33, 0.66):
        d.rectangle((x0 + 6 * K, y0 + (y1 - y0) * fy - K, x1 - 6 * K, y0 + (y1 - y0) * fy + 2 * K), fill=(55, 58, 56))
    d.rectangle((x1 - 14 * K, y0 + 64 * K, x1 - 8 * K, y0 + 70 * K), fill=(25, 25, 25))
    d.rectangle((x0 + 4 * K, y1 - 20 * K, x1 - 4 * K, y1 - 4 * K), fill=(95, 60, 38))
    # 木门：竖板 + 横档 + 斜撑
    x0, y0, x1, y1 = box("door_wood")
    im.paste(planks.crop((0, 0, x1 - x0, y1 - y0)), (x0, y0))
    for k in range(1, 5):
        xx = x0 + (x1 - x0) * k / 5
        d.line((xx, y0, xx, y1), fill=(40, 30, 22), width=K)
    for fy in (0.12, 0.85):
        d.rectangle((x0 + 3 * K, y0 + (y1 - y0) * fy, x1 - 3 * K, y0 + (y1 - y0) * fy + 9 * K), fill=(85, 66, 48))
    d.line((x0 + 6 * K, y0 + (y1 - y0) * 0.83, x1 - 6 * K, y0 + (y1 - y0) * 0.2), fill=(85, 66, 48), width=7 * K)
    d.rectangle((x1 - 12 * K, y0 + 62 * K, x1 - 6 * K, y0 + 72 * K), fill=(30, 30, 30))
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(35, 30, 25), width=2 * K)

    # 出货窗口：暖光里面有货架、罐头、秤
    x0, y0, x1, y1 = box("hatch_lit")
    d.rectangle((x0, y0, x1, y1), fill=(210, 150, 70))
    gw = x1 - x0; gh = y1 - y0
    g = np.zeros((gh, gw, 3), np.float32)
    yy, xx = np.mgrid[0:gh, 0:gw]
    fall = 1 - 0.6 * (((xx - gw / 2) / (gw / 2)) ** 2 + ((yy - gh * 0.25) / gh) ** 2)
    g[:] = np.array([1.0, 0.74, 0.38])
    g *= np.clip(fall, 0.35, 1)[..., None]
    im.paste(I(g), (x0, y0))
    for fy in (0.22, 0.5):
        yy0 = y0 + gh * fy
        d.rectangle((x0, yy0, x1, yy0 + 2 * K), fill=(90, 55, 25))
        for k in range(9):
            cx = x0 + gw * (0.08 + 0.1 * k)
            col = [(170, 60, 40), (190, 170, 120), (120, 120, 110), (200, 190, 160)][k % 4]
            d.rectangle((cx, yy0 - 9 * K, cx + 6 * K, yy0), fill=col)
    d.rectangle((x0 + gw * 0.55, y0 + gh * 0.68, x0 + gw * 0.8, y1), fill=(70, 70, 66))  # 秤
    d.ellipse((x0 + gw * 0.6, y0 + gh * 0.55, x0 + gw * 0.75, y0 + gh * 0.75), fill=(230, 230, 220), outline=(40, 40, 40), width=K)
    d.rectangle((x0 + gw * 0.05, y0 + gh * 0.6, x0 + gw * 0.25, y1), fill=(120, 80, 45))  # 人影 / 箱子
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(60, 50, 40), width=3 * K)

    # 百叶
    x0, y0, x1, y1 = box("vent")
    d.rectangle((x0, y0, x1, y1), fill=(80, 80, 78))
    for k in range(7):
        yy = y0 + (y1 - y0) * (k + 0.5) / 7
        d.rectangle((x0 + 2 * K, yy - 1.5 * K, x1 - 2 * K, yy + 1.5 * K), fill=(30, 30, 30))
        d.line((x0 + 2 * K, yy - 1.5 * K, x1 - 2 * K, yy - 1.5 * K), fill=(140, 140, 136), width=K)
    # 门牌（蓝底白字 7）
    x0, y0, x1, y1 = box("plaque")
    d.rectangle((x0, y0, x1, y1), fill=(40, 60, 110), outline=(230, 230, 230), width=2 * K)
    text_center(d, ((x0 + x1) / 2, (y0 + y1) / 2), "7", font(FONT_RU_B, 20 * K), (235, 235, 235))
    # ПУНКТ ВЫДАЧИ：褪色的红底白字铁皮牌
    x0, y0, x1, y1 = box("sign_punkt")
    sign = grade(A(seamless_resize(src("rusty_metal_04"), 128 * K, reps=1))[: (y1 - y0), : (x1 - x0)], sat=0.2)
    red = np.array([0.55, 0.12, 0.10], np.float32) * (0.8 + 0.4 * sign.mean(-1, keepdims=True))
    red = red * 0.75 + sign * 0.25
    im.paste(I(red), (x0, y0))
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(200, 196, 180), width=2 * K)
    f = fit_font(FONT_RU_B, "ПУНКТ ВЫДАЧИ", (x1 - x0) - 12 * K, (y1 - y0) - 12 * K)
    text_center(d, ((x0 + x1) / 2, (y0 + y1) / 2), "ПУНКТ ВЫДАЧИ", f, (226, 220, 200))
    # 大铁门（两扇，带小门）
    x0, y0, x1, y1 = box("door_big")
    im.paste(paint.crop((0, 0, x1 - x0, y1 - y0)), (x0, y0))
    d.line(((x0 + x1) / 2, y0, (x0 + x1) / 2, y1), fill=(25, 25, 25), width=2 * K)
    for fy in (0.2, 0.5, 0.8):
        d.rectangle((x0 + 3 * K, y0 + (y1 - y0) * fy, x1 - 3 * K, y0 + (y1 - y0) * fy + 3 * K), fill=(55, 55, 52))
    d.rectangle((x0 + 10 * K, y0 + 30 * K, x0 + 32 * K, y1 - 2 * K), outline=(30, 30, 30), width=K)
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(30, 30, 30), width=3 * K)
    # 小方窗
    x0, y0, x1, y1 = box("win_small")
    d.rectangle((x0, y0, x1, y1), fill=(190, 186, 172))
    d.rectangle((x0 + 4 * K, y0 + 4 * K, x1 - 4 * K, y1 - 4 * K), fill=(45, 52, 60))
    d.line(((x0 + x1) / 2, y0 + 4 * K, (x0 + x1) / 2, y1 - 4 * K), fill=(190, 186, 172), width=3 * K)
    d.line((x0 + 4 * K, (y0 + y1) / 2, x1 - 4 * K, (y0 + y1) / 2), fill=(190, 186, 172), width=3 * K)
    # 高压危险牌
    x0, y0, x1, y1 = box("sign_danger")
    d.rectangle((x0, y0, x1, y1), fill=(228, 224, 210), outline=(180, 30, 25), width=3 * K)
    cx = (x0 + x1) / 2
    d.polygon([(cx - 3 * K, y0 + 6 * K), (cx + 6 * K, y0 + 6 * K), (cx, y0 + 20 * K), (cx + 7 * K, y0 + 20 * K),
               (cx - 5 * K, y0 + 34 * K), (cx - 1 * K, y0 + 22 * K), (cx - 7 * K, y0 + 22 * K)], fill=(180, 30, 25))
    text_center(d, (cx, y1 - 7 * K), "НЕ ВЛЕЗАЙ", font(FONT_RU_B, 8 * K), (30, 30, 30))
    # 公交站牌
    x0, y0, x1, y1 = box("sign_bus")
    d.rectangle((x0, y0, x1, y1), fill=(235, 232, 220), outline=(40, 40, 40), width=2 * K)
    d.rectangle((x0 + 3 * K, y0 + 3 * K, x1 - 3 * K, y0 + 24 * K), fill=(220, 190, 40))
    text_center(d, ((x0 + x1) / 2, y0 + 14 * K), "А", font(FONT_RU_B, 18 * K), (30, 30, 30))
    text_center(d, ((x0 + x1) / 2, y0 + 36 * K), "ОСТАНОВКА", font(FONT_RU_B, 8 * K), (30, 30, 30))
    a = A(down(im, W, H))
    save("tex_atlas_building", a)

    # 赫鲁晓夫楼立面：4 个开间（每个 3.33 m）x 4 层（每层 2.8 m）= 13.33 x 11.2 m，256 x 256。
    # 楼体 UV：u = x / 13.333，v = (y - 1.0) / 11.2，循环使用。窗户每间一扇，有亮有暗。
    S = 256 * K
    base = grade(A(seamless_resize(src("concrete_panels"), S, reps=1)), sat=0.2, bright=0.9, contrast=0.9)
    dirt = grade(A(seamless_resize(src("dirty_concrete"), S)), sat=0.2)
    pan = base * 0.55 + dirt * 0.45
    pan = pan * np.array([0.98, 0.97, 0.95], np.float32) * 0.95
    im = I(pan)
    d = ImageDraw.Draw(im)
    bw = S / 4; fh = S / 4
    rng = np.random.default_rng(7)
    for row in range(4):
        for col in range(4):
            x0 = col * bw; y0 = row * fh
            # 板缝
            d.line((x0, y0, x0 + bw, y0), fill=(70, 70, 68), width=2 * K)
            d.line((x0, y0, x0, y0 + fh), fill=(70, 70, 68), width=2 * K)
            kind = rng.choice(["dark", "dark", "lit", "frost", "curtain", "balcony"], p=[0.3, 0.1, 0.2, 0.15, 0.15, 0.1])
            wx0 = x0 + bw * 0.22; wx1 = x0 + bw * 0.78
            wy0 = y0 + fh * 0.22; wy1 = y0 + fh * 0.72
            d.rectangle((wx0 - 2 * K, wy0 - 2 * K, wx1 + 2 * K, wy1 + 4 * K), fill=(60, 58, 55))
            d.rectangle((wx0, wy0, wx1, wy1), fill=(200, 196, 184))
            gc = {"dark": (38, 44, 54), "lit": (245, 190, 105), "frost": (150, 165, 178),
                  "curtain": (150, 110, 80), "balcony": (38, 44, 54)}[kind]
            mx = (wx0 + wx1) / 2
            for (a0, a1) in ((wx0 + 3 * K, mx - 1.5 * K), (mx + 1.5 * K, wx1 - 3 * K)):
                d.rectangle((a0, wy0 + 3 * K, a1, wy1 - 3 * K), fill=gc)
            d.line((wx0 + 3 * K, wy0 + (wy1 - wy0) * 0.3, wx1 - 3 * K, wy0 + (wy1 - wy0) * 0.3), fill=(200, 196, 184), width=2 * K)
            d.rectangle((wx0 - 4 * K, wy1 + 1 * K, wx1 + 4 * K, wy1 + 4 * K), fill=(235, 238, 242))  # 窗台雪
            if kind == "balcony":
                d.rectangle((x0 + bw * 0.12, y0 + fh * 0.6, x0 + bw * 0.88, y0 + fh * 0.98), fill=(110, 108, 100))
                for k in range(9):
                    xx = x0 + bw * (0.14 + 0.09 * k)
                    d.line((xx, y0 + fh * 0.6, xx, y0 + fh * 0.98), fill=(70, 68, 62), width=K)
                d.rectangle((x0 + bw * 0.12, y0 + fh * 0.57, x0 + bw * 0.88, y0 + fh * 0.62), fill=(232, 236, 240))
            # 窗下锈水 / 脏水痕
            sx = wx0 + rng.random() * (wx1 - wx0)
            d.line((sx, wy1 + 4 * K, sx, wy1 + fh * 0.25), fill=(95, 88, 78), width=2 * K)
    a = A(down(im, 256, 256))
    a = grime(a, 81, 0.2)
    save("tex_facade_panel", a)


# ---------------------------------------------------------------- 道具图集
def make_props_atlas():
    K = 4
    W, H, _ = TEX["tex_atlas_props"]
    im = Image.new("RGB", (W * K, H * K), (128, 128, 128))
    d = ImageDraw.Draw(im)
    R = ATLAS["tex_atlas_props"]
    rust = I(grade(A(seamless_resize(src("rust_coarse_01"), 128 * K)), sat=0.6, bright=0.8))

    def box(key):
        x, y, w, h = R[key]
        return x * K, y * K, (x + w) * K, (y + h) * K

    def stencil(key, s, bg, ink, font_path=FONT_RU_B):
        x0, y0, x1, y1 = box(key)
        d.rectangle((x0, y0, x1, y1), fill=bg)
        lines = s.split("\n")
        f = fit_font(font_path, max(lines, key=len), (x1 - x0) - 6 * K, ((y1 - y0) - 6 * K) / len(lines))
        for i, ln in enumerate(lines):
            cy = y0 + (y1 - y0) * (i + 0.5) / len(lines)
            text_center(d, ((x0 + x1) / 2, cy), ln, f, ink)

    # 红十字
    x0, y0, x1, y1 = box("red_cross")
    d.rectangle((x0, y0, x1, y1), fill=(226, 224, 214))
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    a = 22 * K; b = 7 * K
    d.rectangle((cx - b, cy - a, cx + b, cy + a), fill=(185, 30, 28))
    d.rectangle((cx - a, cy - b, cx + a, cy + b), fill=(185, 30, 28))
    stencil("label_parts", "ДЕТАЛИ\nЦЕХ №3", (150, 140, 110), (35, 30, 25))
    stencil("label_ration", "ПАЁК\nСУХОЙ", (160, 130, 85), (40, 28, 18))
    x0, y0, x1, y1 = box("label_fragile")
    d.rectangle((x0, y0, x1, y1), fill=(215, 200, 120))
    d.rectangle((x0 + K, y0 + K, x1 - K, y1 - K), outline=(30, 30, 30), width=K)
    d.polygon([(x0 + 5 * K, y0 + 6 * K), (x0 + 17 * K, y0 + 6 * K), (x0 + 11 * K, y0 + 16 * K)], fill=(30, 30, 30))  # 酒杯
    d.rectangle((x0 + 10 * K, y0 + 16 * K, x0 + 12 * K, y0 + 24 * K), fill=(30, 30, 30))
    d.rectangle((x0 + 6 * K, y0 + 24 * K, x0 + 16 * K, y0 + 26 * K), fill=(30, 30, 30))
    f = fit_font(FONT_RU_B, "ОСТОРОЖНО", 40 * K, 10 * K)
    text_center(d, (x0 + 41 * K, y0 + 11 * K), "ОСТОРОЖНО", f, (30, 30, 30))
    text_center(d, (x0 + 41 * K, y0 + 23 * K), "СТЕКЛО", f, (30, 30, 30))
    stencil("label_cable", "КАБЕЛЬ\nМЕДЬ 50", (175, 155, 110), (40, 30, 20))

    # 仪器箱正面：示波管屏 + 玻璃表 + 旋钮
    x0, y0, x1, y1 = box("scope_front")
    d.rectangle((x0, y0, x1, y1), fill=(150, 150, 140))
    d.rectangle((x0 + 2 * K, y0 + 2 * K, x1 - 2 * K, y1 - 2 * K), outline=(80, 80, 75), width=K)
    d.rounded_rectangle((x0 + 5 * K, y0 + 6 * K, x0 + 33 * K, y0 + 34 * K), radius=4 * K, fill=(20, 40, 30), outline=(40, 40, 38), width=2 * K)
    for k in range(1, 4):
        d.line((x0 + 5 * K + 7 * K * k, y0 + 7 * K, x0 + 5 * K + 7 * K * k, y0 + 33 * K), fill=(40, 80, 55), width=K // 2)
        d.line((x0 + 6 * K, y0 + 6 * K + 7 * K * k, x0 + 32 * K, y0 + 6 * K + 7 * K * k), fill=(40, 80, 55), width=K // 2)
    pts = [(x0 + 6 * K + i * K, y0 + 20 * K - 7 * K * math.sin(i * 0.45)) for i in range(27)]
    d.line(pts, fill=(140, 255, 170), width=K)
    d.ellipse((x0 + 38 * K, y0 + 6 * K, x0 + 60 * K, y0 + 28 * K), fill=(235, 230, 210), outline=(30, 30, 30), width=2 * K)
    d.arc((x0 + 41 * K, y0 + 9 * K, x0 + 57 * K, y0 + 25 * K), 200, 340, fill=(30, 30, 30), width=K)
    d.line((x0 + 49 * K, y0 + 17 * K, x0 + 54 * K, y0 + 11 * K), fill=(180, 30, 25), width=K)
    d.line((x0 + 41 * K, y0 + 9 * K, x0 + 46 * K, y0 + 14 * K), fill=(255, 255, 255), width=K)  # 玻璃反光
    for k, kx in enumerate((10, 24, 40, 54)):
        d.ellipse((x0 + (kx - 4) * K, y0 + 42 * K, x0 + (kx + 4) * K, y0 + 50 * K), fill=(30, 30, 30))
        d.line((x0 + kx * K, y0 + 42 * K, x0 + kx * K, y0 + 46 * K), fill=(220, 220, 220), width=K)
    text_center(d, ((x0 + x1) / 2, y0 + 57 * K), "С1-68", font(FONT_RU_B, 7 * K), (30, 30, 30))

    # 门缝暖光：中间亮、两边暗
    x0, y0, x1, y1 = box("door_glow")
    gw = x1 - x0
    for i in range(gw):
        t = abs(i - gw / 2) / (gw / 2)
        v = max(0, 1 - t) ** 1.5
        col = (int(60 + 195 * v), int(40 + 170 * v), int(15 + 80 * v))
        d.line((x0 + i, y0, x0 + i, y1), fill=col)
    # 黄黑警示条
    x0, y0, x1, y1 = box("hazard")
    d.rectangle((x0, y0, x1, y1), fill=(210, 160, 20))
    for k in range(-4, 20):
        xx = x0 + k * 12 * K
        d.polygon([(xx, y1), (xx + 6 * K, y1), (xx + 6 * K + (y1 - y0), y0), (xx + (y1 - y0), y0)], fill=(25, 25, 22))
    im.paste(Image.blend(im.crop((x0, y0, x1, y1)), rust.crop((0, 0, x1 - x0, y1 - y0)), 0.25), (x0, y0))
    d.rectangle((x0 + 128 * K, y0, x1, y1), fill=(128, 128, 128))  # 只占左半
    d.rectangle((box("hazard")[0] + 128 * K, y0, box("hazard")[2], y1), fill=(128, 128, 128))
    # 苏式机床铭牌（铝 + 红字）
    x0, y0, x1, y1 = box("nameplate")
    d.rectangle((x0, y0, x1, y1), fill=(190, 192, 190), outline=(60, 60, 60), width=K)
    text_center(d, ((x0 + x1) / 2, y0 + 10 * K), "СТАНКОЗАВОД", font(FONT_RU_B, 6 * K), (150, 30, 25))
    text_center(d, ((x0 + x1) / 2, y0 + 22 * K), "1А616", font(FONT_RU_B, 10 * K), (30, 30, 30))
    # 灯罩玻璃（暖白，发光感）
    x0, y0, x1, y1 = box("lamp_glass")
    for r in range(16 * K, 0, -K):
        v = 1 - r / (16 * K)
        col = (int(200 + 55 * v), int(170 + 80 * v), int(110 + 120 * v))
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        d.ellipse((cx - r * 1.1, cy - r * 1.1, cx + r * 1.1, cy + r * 1.1), fill=col)
    # 卡盘端面
    x0, y0, x1, y1 = box("chuck")
    d.rectangle((x0, y0, x1, y1), fill=(60, 60, 58))
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    d.ellipse((x0 + K, y0 + K, x1 - K, y1 - K), fill=(150, 150, 145), outline=(40, 40, 40), width=K)
    d.ellipse((cx - 4 * K, cy - 4 * K, cx + 4 * K, cy + 4 * K), fill=(30, 30, 30))
    for k in range(3):
        a = math.radians(90 + 120 * k)
        d.line((cx + math.cos(a) * 5 * K, cy - math.sin(a) * 5 * K, cx + math.cos(a) * 14 * K, cy - math.sin(a) * 14 * K), fill=(70, 70, 66), width=4 * K)
    # 铜缆绕组
    x0, y0, x1, y1 = box("copper")
    for row in range(16):
        for col in range(16):
            cx = x0 + (col + 0.5 + (row % 2) * 0.5) * 4 * K
            cy = y0 + (row + 0.5) * 4 * K
            d.ellipse((cx - 2.2 * K, cy - 2.1 * K, cx + 2.2 * K, cy + 2.1 * K), fill=(150, 80, 40))
            d.ellipse((cx - 1.2 * K, cy - 1.6 * K, cx + 0.6 * K, cy - 0.2 * K), fill=(220, 140, 80))
    d.rectangle((x0, y0, x1, y1), outline=None)
    # 药柜玻璃门（玻璃后面的格板、药瓶）
    x0, y0, x1, y1 = box("med_glass")
    d.rectangle((x0, y0, x1, y1), fill=(150, 165, 168))
    for k in range(1, 5):
        yy = y0 + (y1 - y0) * k / 5
        d.rectangle((x0, yy - 1 * K, x1, yy + 1 * K), fill=(205, 210, 206))
        rng = np.random.default_rng(k)
        xx = x0 + 3 * K
        while xx < x1 - 8 * K:
            bw = int(rng.integers(4, 9)) * K
            bh = int(rng.integers(8, 18)) * K
            col = [(120, 70, 40), (200, 205, 200), (90, 120, 150), (170, 50, 40), (230, 225, 210)][int(rng.integers(0, 5))]
            d.rectangle((xx, yy - 1 * K - bh, xx + bw, yy - 1 * K), fill=col)
            xx += bw + int(rng.integers(1, 4)) * K
    d.line((x0 + 8 * K, y0 + 10 * K, x0 + 30 * K, y0 + 60 * K), fill=(220, 230, 232), width=3 * K)  # 反光
    d.line((x0 + 30 * K, y0 + 70 * K, x0 + 50 * K, y0 + 115 * K), fill=(210, 222, 225), width=2 * K)
    # 更衣柜门：百叶 + 号码牌 + 锁扣
    x0, y0, x1, y1 = box("locker_door")
    blue = I(grade(A(seamless_resize(src("blue_metal_plate"), 128 * K)), sat=0.4, bright=1.25))
    im.paste(blue.crop((0, 0, x1 - x0, y1 - y0)), (x0, y0))
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(40, 46, 52), width=K)
    for k in range(6):
        yy = y0 + (8 + 4 * k) * K
        d.rectangle((x0 + 7 * K, yy, x1 - 7 * K, yy + 2 * K), fill=(25, 28, 32))
    for k in range(6):
        yy = y0 + (100 + 4 * k) * K
        d.rectangle((x0 + 7 * K, yy, x1 - 7 * K, yy + 2 * K), fill=(25, 28, 32))
    d.rectangle((x0 + 9 * K, y0 + 38 * K, x1 - 9 * K, y0 + 46 * K), fill=(220, 215, 195))
    text_center(d, ((x0 + x1) / 2, y0 + 42 * K), "17", font(FONT_RU_B, 7 * K), (30, 30, 30))
    d.rectangle((x1 - 8 * K, y0 + 60 * K, x1 - 4 * K, y0 + 72 * K), fill=(25, 25, 25))
    d.rectangle((x0 + 3 * K, y1 - 14 * K, x1 - 3 * K, y1 - 3 * K), fill=(100, 70, 50))  # 底部锈
    # 手轮（铸铁、红漆）
    x0, y0, x1, y1 = box("handwheel")
    d.rectangle((x0, y0, x1, y1), fill=(150, 35, 28))
    # 小表盘
    x0, y0, x1, y1 = box("gauge_small")
    d.rectangle((x0, y0, x1, y1), fill=(30, 30, 30))
    d.ellipse((x0 + 2 * K, y0 + 2 * K, x1 - 2 * K, y1 - 2 * K), fill=(230, 226, 206))
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    for k in range(11):
        a = math.radians(135 + 27 * k)
        d.line((cx + math.cos(a) * 9 * K, cy + math.sin(a) * 9 * K, cx + math.cos(a) * 12 * K, cy + math.sin(a) * 12 * K), fill=(20, 20, 20), width=K)
    d.line((cx, cy, cx + 8 * K, cy - 5 * K), fill=(180, 30, 25), width=K)
    # 枕头、床单
    x0, y0, x1, y1 = box("pillow")
    d.rectangle((x0, y0, x1, y1), fill=(205, 202, 190))
    d.rectangle((x0 + 2 * K, y0 + 2 * K, x1 - 2 * K, y1 - 2 * K), outline=(170, 166, 150), width=K)
    x0, y0, x1, y1 = box("sheet")
    n = fbm(64 * K, 91, (4, 8))
    sh = np.stack([0.78 + 0.08 * n, 0.78 + 0.08 * n, 0.74 + 0.08 * n], -1)
    im.paste(I(sh), (x0, y0))
    for k in range(5):
        xx = x0 + (6 + 12 * k) * K
        d.line((xx, y0, xx + 4 * K, y1), fill=(175, 172, 160), width=K)
    # 台虎钳钳口（滚花）
    x0, y0, x1, y1 = box("vise_jaw")
    d.rectangle((x0, y0, x1, y1), fill=(110, 110, 105))
    for k in range(0, 32, 3):
        d.line((x0 + k * K, y0, x0 + (k + 8) * K, y1), fill=(70, 70, 66), width=K)
        d.line((x0 + (k + 8) * K, y0, x0 + k * K, y1), fill=(70, 70, 66), width=K)
    # 线盘侧板（木板 + 中心孔 + 喷字）
    x0, y0, x1, y1 = box("spool_face")
    wood = I(grade(A(seamless_resize(src("weathered_planks"), 128 * K)), sat=0.5, bright=0.95))
    im.paste(wood.crop((0, 0, x1 - x0, y1 - y0)), (x0, y0))
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    d.ellipse((cx - 5 * K, cy - 5 * K, cx + 5 * K, cy + 5 * K), fill=(20, 18, 15))
    d.ellipse((cx - 9 * K, cy - 9 * K, cx + 9 * K, cy + 9 * K), outline=(70, 70, 70), width=2 * K)
    for k in range(6):
        a = math.radians(60 * k + 15)
        d.ellipse((cx + math.cos(a) * 24 * K - 1.5 * K, cy + math.sin(a) * 24 * K - 1.5 * K,
                   cx + math.cos(a) * 24 * K + 1.5 * K, cy + math.sin(a) * 24 * K + 1.5 * K), fill=(50, 50, 50))
    text_center(d, (cx, cy - 16 * K), "МГ-50", font(FONT_RU_B, 7 * K), (40, 30, 25))
    # 螺栓头 / 铆钉
    x0, y0, x1, y1 = box("bolt_head")
    d.rectangle((x0, y0, x1, y1), fill=(70, 68, 64))
    d.ellipse((x0 + 4 * K, y0 + 4 * K, x1 - 4 * K, y1 - 4 * K), fill=(120, 116, 108))
    # 锈水痕
    x0, y0, x1, y1 = box("rust_streak")
    im.paste(rust.crop((0, 0, x1 - x0, y1 - y0)), (x0, y0))
    x0, y0, x1, y1 = box("dirt_black")
    d.rectangle((x0, y0, x1, y1), fill=(28, 27, 25))
    a = A(down(im, W, H))
    save("tex_atlas_props", a)


# ---------------------------------------------------------------- 收购车
def make_truck():
    K = 4
    W, H, _ = TEX["tex_truck"]
    im = Image.new("RGB", (W * K, H * K), (240, 240, 236))
    d = ImageDraw.Draw(im)
    R = ATLAS["tex_truck"]

    def box(key):
        x, y, w, h = R[key]
        return x * K, y * K, (x + w) * K, (y + h) * K

    WHITE = (238, 238, 232); BLUE = (20, 80, 190); ORANGE = (245, 120, 20)
    # 车厢侧面：白底、蓝橙两道斜条、虚构标志（圆 + 箭头）+ СКУПКА · ДОРОГО
    x0, y0, x1, y1 = box("box_side")
    d.rectangle((x0, y0, x1, y1), fill=WHITE)
    hgt = y1 - y0; wid = x1 - x0
    d.polygon([(x0, y0 + hgt * 0.62), (x1, y0 + hgt * 0.40), (x1, y0 + hgt * 0.55), (x0, y0 + hgt * 0.77)], fill=BLUE)
    d.polygon([(x0, y0 + hgt * 0.80), (x1, y0 + hgt * 0.58), (x1, y0 + hgt * 0.64), (x0, y0 + hgt * 0.86)], fill=ORANGE)
    cx, cy, r = x0 + wid * 0.16, y0 + hgt * 0.30, hgt * 0.2
    d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=ORANGE)
    d.ellipse((cx - r * 0.62, cy - r * 0.62, cx + r * 0.62, cy + r * 0.62), fill=WHITE)
    d.polygon([(cx - r * 0.3, cy - r * 0.9), (cx + r * 0.5, cy - r * 0.6), (cx - r * 0.3, cy - r * 0.3)], fill=WHITE)
    f = fit_font(FONT_RU_B, "СКУПКА · ДОРОГО", wid * 0.62, hgt * 0.22)
    text_center(d, (x0 + wid * 0.62, y0 + hgt * 0.24), "СКУПКА · ДОРОГО", f, BLUE)
    f2 = fit_font(FONT_RU, "МЕТАЛЛ  ТЕХНИКА  ВСЁ", wid * 0.55, hgt * 0.1)
    text_center(d, (x0 + wid * 0.62, y0 + hgt * 0.40), "МЕТАЛЛ  ТЕХНИКА  ВСЁ", f2, (60, 60, 70))
    for k in range(1, 6):  # 厢板接缝
        xx = x0 + wid * k / 6
        d.line((xx, y0, xx, y1), fill=(205, 205, 200), width=K)
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(150, 150, 150), width=2 * K)
    # 车厢内壁（胶合板）
    x0, y0, x1, y1 = box("box_back_in")
    d.rectangle((x0, y0, x1, y1), fill=(176, 146, 100))
    for k in range(1, 4):
        d.line((x0, y0 + (y1 - y0) * k / 4, x1, y0 + (y1 - y0) * k / 4), fill=(140, 112, 75), width=2 * K)
    # 车头正面：蓝漆 + 黑格栅 + 两个大灯 + 保险杠
    x0, y0, x1, y1 = box("cab_front")
    w_, h_ = x1 - x0, y1 - y0
    d.rectangle((x0, y0, x1, y1), fill=BLUE)
    d.rectangle((x0 + w_ * 0.25, y0 + h_ * 0.35, x0 + w_ * 0.75, y0 + h_ * 0.72), fill=(25, 25, 28))
    for k in range(6):
        yy = y0 + h_ * (0.38 + 0.055 * k)
        d.line((x0 + w_ * 0.26, yy, x0 + w_ * 0.74, yy), fill=(150, 150, 155), width=K)
    for sx in (0.12, 0.88):
        d.rectangle((x0 + w_ * (sx - 0.09), y0 + h_ * 0.42, x0 + w_ * (sx + 0.09), y0 + h_ * 0.6), fill=(230, 235, 240), outline=(40, 40, 40), width=K)
        d.rectangle((x0 + w_ * (sx - 0.09), y0 + h_ * 0.62, x0 + w_ * (sx + 0.09), y0 + h_ * 0.67), fill=ORANGE)
    d.rectangle((x0, y0 + h_ * 0.78, x1, y1), fill=(40, 40, 44))
    d.rectangle((x0 + w_ * 0.38, y0 + h_ * 0.82, x0 + w_ * 0.62, y0 + h_ * 0.94), fill=(235, 235, 230), outline=(20, 20, 20), width=K)
    d.rectangle((x0, y0, x1, y0 + h_ * 0.08), fill=(235, 238, 240))
    # 车门侧面：上窗 + 门缝 + 把手 + 橙条
    x0, y0, x1, y1 = box("cab_side")
    w_, h_ = x1 - x0, y1 - y0
    d.rectangle((x0, y0, x1, y1), fill=BLUE)
    d.polygon([(x0 + w_ * 0.1, y0 + h_ * 0.05), (x1 - w_ * 0.08, y0 + h_ * 0.05), (x1 - w_ * 0.08, y0 + h_ * 0.42), (x0 + w_ * 0.1, y0 + h_ * 0.42)], fill=(60, 80, 100))
    d.line((x0 + w_ * 0.2, y0 + h_ * 0.08, x0 + w_ * 0.5, y0 + h_ * 0.38), fill=(150, 170, 190), width=2 * K)
    d.rectangle((x0 + w_ * 0.06, y0 + h_ * 0.02, x1 - w_ * 0.04, y1 - h_ * 0.12), outline=(10, 40, 110), width=K)
    d.rectangle((x1 - w_ * 0.3, y0 + h_ * 0.5, x1 - w_ * 0.12, y0 + h_ * 0.55), fill=(30, 30, 30))
    d.rectangle((x0, y0 + h_ * 0.7, x1, y0 + h_ * 0.76), fill=ORANGE)
    d.rectangle((x0, y1 - h_ * 0.12, x1, y1), fill=(40, 40, 44))
    # 挡风玻璃
    x0, y0, x1, y1 = box("windshield")
    for i in range(y1 - y0):
        t = i / (y1 - y0)
        d.line((x0, y0 + i, x1, y0 + i), fill=(int(110 - 50 * t), int(135 - 55 * t), int(160 - 60 * t)))
    d.line((x0 + 10 * K, y1 - 4 * K, x0 + 30 * K, y0 + 4 * K), fill=(190, 205, 220), width=3 * K)
    d.rectangle((x0, y0, x1 - 1, y1 - 1), outline=(20, 20, 20), width=3 * K)
    # 轮胎侧面、轮毂
    for key, fill in (("tire", (30, 30, 30)), ("hub", (30, 30, 30))):
        x0, y0, x1, y1 = box(key)
        d.rectangle((x0, y0, x1, y1), fill=(34, 34, 34))
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        if key == "tire":
            for k in range(24):
                a = 2 * math.pi * k / 24
                d.line((cx + math.cos(a) * 18 * K, cy + math.sin(a) * 18 * K, cx + math.cos(a) * 23 * K, cy + math.sin(a) * 23 * K), fill=(55, 55, 55), width=2 * K)
        else:
            d.ellipse((cx - 22 * K, cy - 22 * K, cx + 22 * K, cy + 22 * K), fill=(28, 28, 28))
            d.ellipse((cx - 15 * K, cy - 15 * K, cx + 15 * K, cy + 15 * K), fill=(200, 200, 205))
            d.ellipse((cx - 6 * K, cy - 6 * K, cx + 6 * K, cy + 6 * K), fill=(120, 120, 125))
            for k in range(6):
                a = 2 * math.pi * k / 6
                d.ellipse((cx + math.cos(a) * 10 * K - 1.5 * K, cy + math.sin(a) * 10 * K - 1.5 * K,
                           cx + math.cos(a) * 10 * K + 1.5 * K, cy + math.sin(a) * 10 * K + 1.5 * K), fill=(60, 60, 60))
    # 车厢正面（对着驾驶室）
    x0, y0, x1, y1 = box("box_front")
    d.rectangle((x0, y0, x1, y1), fill=WHITE)
    d.rectangle((x0, y0 + (y1 - y0) * 0.6, x1, y0 + (y1 - y0) * 0.68), fill=BLUE)
    for key, col in (("paint", BLUE), ("chrome", (190, 192, 196)), ("black", (30, 30, 32))):
        x0, y0, x1, y1 = box(key)
        d.rectangle((x0, y0, x1, y1), fill=col)
    x0, y0, x1, y1 = box("taillight")
    d.rectangle((x0, y0, x1, y1), fill=(200, 30, 25))
    d.rectangle((x0 + (x1 - x0) * 0.66, y0, x1, y1), fill=(245, 150, 30))
    x0, y0, x1, y1 = box("plate")
    d.rectangle((x0, y0, x1, y1), fill=(235, 235, 230), outline=(20, 20, 20), width=K)
    text_center(d, ((x0 + x1) / 2, (y0 + y1) / 2), "К 000 АП", font(FONT_RU_B, 8 * K), (20, 20, 20))
    x0, y0, x1, y1 = box("floor")
    alu = seamless_resize(src("metal_plate"), 96 * K, reps=2).crop((0, 0, x1 - x0, y1 - y0))
    im.paste(I(grade(A(alu), sat=0.1, bright=1.4)), (x0, y0))
    a = A(down(im, W, H))
    save("tex_truck", a, bits=6, dither=0.5)


# ---------------------------------------------------------------- 标语
def make_slogans():
    K = 4
    # 大标语牌：铁皮底（褪色红）+ 白字两行，下沿积雪留给模型做
    W, H, _ = TEX["tex_slogan_board"]
    base = grade(A(seamless_resize(src("rusty_metal_04"), W * K, H * K)), sat=0.3)
    red = np.array([0.55, 0.14, 0.11], np.float32) * (0.7 + 0.5 * base.mean(-1, keepdims=True))
    m = np.clip((fbm(W * K, 101, (4, 8, 16), h=H * K) - 0.62) * 4, 0, 1)[..., None]  # 掉漆露铁
    a = red * (1 - m) + base * 0.7 * m
    im = I(a)
    d = ImageDraw.Draw(im)
    lines = ["КОТЛОВАН ОБЩЕГО", "ПРОЛЕТАРСКОГО ДОМА"]
    f = fit_font(FONT_RU_B, lines[1], (W - 16) * K, (H * 0.36) * K, start=60 * K)
    for i, ln in enumerate(lines):
        text_center(d, (W * K / 2, (H * (0.3 + 0.4 * i)) * K), ln, f, (228, 222, 205))
    d.rectangle((0, 0, W * K - 1, H * K - 1), outline=(200, 190, 170), width=3 * K)
    a = A(down(im, W, H))
    # 褪色：上面被雪洗得发白，下面锈水
    yy = np.linspace(0, 1, H)[:, None, None]
    a = a * (0.85 + 0.15 * yy) + 0.08 * (1 - yy)
    rust = A(seamless_resize(src("rust_coarse_01"), W, H))
    sm = np.clip((fbm(W, 103, (8, 16), h=H) - 0.55) * 3, 0, 1)[..., None] * (yy * 0.8)
    a = a * (1 - sm) + rust * sm
    save("tex_slogan_board", a)
    # 隧道墙标语：红布白字
    W, H, _ = TEX["tex_slogan_banner"]
    n = fbm(W * K, 111, (4, 8, 16), h=H * K)
    a = np.stack([0.58 + 0.15 * n, 0.10 + 0.05 * n, 0.08 + 0.04 * n], -1).astype(np.float32)
    im = I(a)
    d = ImageDraw.Draw(im)
    lines = ["ЗА ОБЩИЙ ДОМ", "ПРОЛЕТАРИАТА"]
    f = fit_font(FONT_RU_B, lines[1], (W - 24) * K, (H * 0.38) * K, start=40 * K)
    for i, ln in enumerate(lines):
        text_center(d, (W * K / 2, (H * (0.29 + 0.42 * i)) * K), ln, f, (232, 220, 190))
    a = A(down(im, W, H))
    for k in range(6):  # 布的褶皱
        x = int(W * (k + 0.5) / 6)
        a[:, max(0, x - 3):x + 3] *= 0.85
    a = grime(a, 113, 0.35)
    save("tex_slogan_banner", a)


def make_recycler():
    p = os.path.join(HERE, "..", "..", "Art", "Characters", "Recycler", "Recycler_Albedo.png")
    im = Image.open(p).convert("RGB").resize((256, 256), Image.LANCZOS)
    save("tex_recycler", A(im), bits=6, dither=0.3)


def make_pit():
    """大坑：花岗岩、暗岩、带霜岩面、冰壁（2026-12-02）。参考的是灰色花岗岩上盖着蓝白冰瀑的质感。"""
    W = 256
    g = tex_from("marble_cliff_04", W, sat=0.0, tint=(0.93, 0.96, 1.03), bright=0.78, contrast=1.15, gamma=1.1)
    g = grime(g, 31, 0.18)
    save("tex_granite", g)
    d = tex_from("marble_cliff_05", W, sat=0.0, tint=(0.90, 0.94, 1.0), bright=0.64, contrast=1.05, gamma=1.1)
    d = grime(d, 33, 0.3)
    save("tex_granite_dark", d)
    # 带霜：雪卡在岩面亮的（凸起）地方和噪声斑块里
    lum = g.mean(-1)
    n = fbm(W, 35, (6, 12, 24))
    m = np.clip((lum - lum.mean()) * 3.0 + (n - 0.45) * 2.2, 0, 1) ** 0.8
    frost = np.array([0.86, 0.89, 0.93], np.float32) * (0.92 + 0.08 * fbm(W, 36, (16, 32)))[..., None]
    a = g * (1 - m[..., None]) + frost * m[..., None]
    save("tex_rock_frost", a)
    # 冰壁：竖向流痕（横向格子多、竖向格子少的噪声）+ 大块明暗 + 气泡 + 细裂纹 + 画上去的反光条
    st = np.zeros((W, W), np.float32)
    for k, (cx, cy, amp) in enumerate([(24, 2, 0.5), (56, 3, 0.3), (110, 4, 0.2)]):
        rng = np.random.default_rng(41 + k)
        grid = rng.random((cy, cx)).astype(np.float32)
        im = Image.fromarray((grid * 255).astype(np.uint8), "L").convert("RGB")
        im = tile_img(im, 3).resize((W * 3, W * 3), Image.BICUBIC).crop((W, W, 2 * W, 2 * W))
        st += np.asarray(im, np.float32)[..., 0] / 255.0 * amp
    big = fbm(W, 44, (2, 4, 8))
    v = np.clip(st * 0.75 + big * 0.45 - 0.1, 0, 1)
    deep = np.array([0.40, 0.55, 0.65], np.float32)
    mid = np.array([0.68, 0.78, 0.85], np.float32)
    hi = np.array([0.90, 0.94, 0.97], np.float32)
    # 乳白的冰（气泡多）一片片的
    milk = np.clip((fbm(W, 45, (3, 6, 12)) - 0.5) * 3.0, 0, 1)[..., None]
    t = v[..., None]
    a = np.where(t < 0.5, deep + (mid - deep) * (t / 0.5), mid + (hi - mid) * ((t - 0.5) / 0.5))
    a = a * (1 - milk * 0.6) + hi * milk * 0.6
    im = I(a)
    over = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    dr = ImageDraw.Draw(over)
    rng = np.random.default_rng(47)
    def wrapped(fn):
        for ox in (-W, 0, W):
            for oy in (-W, 0, W):
                fn(ox, oy)
    for _ in range(60):   # 气泡（半透明、竖着拉长一点）
        x, y, r = rng.random() * W, rng.random() * W, 0.5 + rng.random() * 1.0
        c = (225, 238, 246, 110)
        wrapped(lambda ox, oy: dr.ellipse((x + ox - r, y + oy - r * 1.6, x + ox + r, y + oy + r * 1.6), fill=c))
    for _ in range(3):    # 细裂纹（淡）
        pts = [(rng.random() * W, rng.random() * W)]
        ang = rng.random() * math.pi
        for _ in range(6):
            ang += (rng.random() - 0.5) * 0.9
            L = 6 + rng.random() * 14
            pts.append((pts[-1][0] + math.cos(ang) * L, pts[-1][1] + math.sin(ang) * L))
        wrapped(lambda ox, oy: dr.line([(p[0] + ox, p[1] + oy) for p in pts], fill=(120, 150, 172, 120), width=1))
    for _ in range(9):    # 反光条：细长、竖的、很亮（贴图里画的，不是高光）
        x, y, L = rng.random() * W, rng.random() * W, 30 + rng.random() * 70
        wd = 1 + int(rng.random() * 2)
        wrapped(lambda ox, oy: dr.line([(x + ox, y + oy), (x + ox + (rng.random() - 0.5) * 3, y + oy + L)], fill=(232, 242, 248, 150), width=wd))
    im = Image.alpha_composite(im.convert("RGBA"), over).convert("RGB")
    a = A(im.filter(ImageFilter.GaussianBlur(0.7)))
    save("tex_ice_wall", a)


GROUPS = {
    "pit": make_pit,
    "tileables": make_tileables,
    "console": make_console,
    "building": make_building_atlas,
    "props": make_props_atlas,
    "truck": make_truck,
    "slogans": make_slogans,
    "recycler": make_recycler,
}

if __name__ == "__main__":
    CACHE = sys.argv[1]
    OUT = sys.argv[2]
    os.makedirs(OUT, exist_ok=True)
    only = sys.argv[3:] or list(GROUPS)
    for g in only:
        print("[textures]", g)
        GROUPS[g]()
