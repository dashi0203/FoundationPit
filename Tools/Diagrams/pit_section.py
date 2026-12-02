"""生成 Docs/Diagrams/pit_section.svg：坑的剖面示意（南 ← → 北，水平放大 2 倍）。
python3 Tools/Diagrams/pit_section.py（在仓库根目录运行）  然后用浏览器（或 playwright）把 SVG 转成 PNG。"""
import math, random, pathlib

random.seed(3)
W, H = 1400, 1240
Y0 = 100          # 地面
SY, SX = 7.0, 10.0 # 每米像素：竖直 7，水平 10（水平相对放大约 1.4 倍）
CX = 520

def y(d): return Y0 + SY * d
def xs(r): return CX - SX * r   # 南壁（左）
def xn(r): return CX + SX * r   # 北壁（右）

out = []
def add(s): out.append(s)

C = dict(bg="#f4f6f8", rock="#8d8882", rock2="#7d7872", soil="#a8927a", conc="#c4c1b8",
         ice="#cfeaf6", ice2="#9fd0ea", iceS="#4f9bc8", snow="#ffffff", cave="#dfe8ee",
         room="#ece7dc", roomS="#5d6168", scaf="#e0782a", anchor="#f2c230", gas="#b8c84a",
         text="#24272b", sub="#5a6068", line="#9aa3ad")

def poly(pts, fill, stroke="none", sw=1, extra=""):
    p = " ".join(f"{a:.1f},{b:.1f}" for a, b in pts)
    add(f'<polygon points="{p}" fill="{fill}" stroke="{stroke}" stroke-width="{sw}" {extra}/>')

def pline(pts, stroke, sw=1.5, extra=""):
    p = " ".join(f"{a:.1f},{b:.1f}" for a, b in pts)
    add(f'<polyline points="{p}" fill="none" stroke="{stroke}" stroke-width="{sw}" {extra}/>')

def text(x, yy, s, size=13, fill=None, anchor="start", weight="normal"):
    add(f'<text x="{x:.1f}" y="{yy:.1f}" font-size="{size}" fill="{fill or C["text"]}" text-anchor="{anchor}" font-weight="{weight}">{s}</text>')

add(f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}" font-family="WenQuanYi Zen Hei, Noto Sans CJK SC, sans-serif">')
add(f'<rect width="{W}" height="{H}" fill="{C["bg"]}"/>')
add('<defs><pattern id="hatch" width="8" height="8" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">'
    f'<line x1="0" y1="0" x2="0" y2="8" stroke="{C["gas"]}" stroke-width="2" opacity="0.55"/></pattern>'
    '<marker id="arr" viewBox="0 0 10 10" refX="5" refY="5" markerWidth="6" markerHeight="6" orient="auto-start-reverse">'
    '<path d="M0,0 L10,5 L0,10 z" fill="#4f9bc8"/></marker>'
    '<marker id="arrw" viewBox="0 0 10 10" refX="5" refY="5" markerWidth="6" markerHeight="6" orient="auto-start-reverse">'
    '<path d="M0,0 L10,5 L0,10 z" fill="#6b7480"/></marker></defs>')

# ---- 岩体底色 + 覆盖层 + 岩层线
XL, XR = 20, 935
add(f'<rect x="{XL}" y="{Y0}" width="{XR-XL}" height="{y(150)-Y0+14}" fill="{C["rock"]}"/>')
add(f'<rect x="{XL}" y="{Y0}" width="{XR-XL}" height="{SY*15}" fill="{C["soil"]}"/>')
for d in (28, 47, 66, 88, 104, 123, 139):
    yy = y(d) + random.uniform(-3, 3)
    pline([(XL, yy), (XR, yy + random.uniform(-6, 6))], C["rock2"], 1, 'opacity="0.7"')

# ---- 坑内空气：南壁（漏斗 + 直立 + 台阶），北壁（提升线衬砌，直立）
def south_r(d):
    if d < 15:  # 漏斗：半径 42 → 30
        t = d / 15
        return 42 - 12 * (1 - (1 - t) ** 2)
    r = 30
    for bd in (30, 50, 90, 130):  # 施工台阶：往下每道往里收 0.8 m
        if d > bd: r -= 0.8
    return r + 0.6 * math.sin(d * 0.9) + 0.4 * math.sin(d * 2.3)

sp = [(xs(south_r(d)), y(d)) for d in [i * 0.5 for i in range(0, 301)]]
# 台阶做成直角
south = []
for (px, py), d in zip(sp, [i * 0.5 for i in range(0, 301)]):
    south.append((px, py))
floor_d = 150
talus = [(xs(26), y(150)), (xs(14), y(147.5)), (CX - 10, y(146)), (xn(8), y(147)), (xn(22), y(149.2)), (xn(29.0), y(150))]
north = [(xn(29.0), y(d)) for d in (150, 0)]
air = south + talus + north
poly(air, C["bg"])
# 坑底碎石锥
poly([(xs(26), y(150)), (xs(14), y(147.5)), (CX - 10, y(146)), (xn(8), y(147)), (xn(22), y(149.2)), (xn(29), y(150)), (xn(29), y(150) + 14), (xs(26), y(150) + 14)], "#9b958d", "#6f6a64")

# 北壁混凝土衬砌
add(f'<rect x="{xn(29):.1f}" y="{Y0}" width="{SX*0.8:.1f}" height="{y(150)-Y0}" fill="{C["conc"]}" stroke="#8f8c85" stroke-width="1"/>')
# 环梁
for d in (20, 60, 100, 140):
    add(f'<rect x="{xn(29)-2:.1f}" y="{y(d):.1f}" width="{SX*0.8+4:.1f}" height="{SY*1.5:.1f}" fill="#a9a59c"/>')

# 锁口圈（南沿，悬着的混凝土环，背后的土塌空）
poly([(xs(42.5), y(0)), (xs(39.5), y(0)), (xs(39.5), y(2.2)), (xs(42.5), y(2.2))], C["conc"], "#8f8c85")
poly([(xs(39.5), y(2.2)), (xs(42.5), y(2.2)), (xs(41), y(4.5))], C["bg"])   # 背后塌空的一点

# ---- 冰：南沿雪檐 + 冰前缘（把漏斗撑直）+ 冰洞；随深度变薄
ice_front = []
for d in [i * 0.5 for i in range(0, 141)]:   # 0–70 m
    if d < 4:   r = 28.0 - 0.2 * d
    elif d < 20: r = 27.2 + 0.05 * (d - 4)
    else:
        th = max(0.0, 4.5 * (1 - (d - 20) / 48)) ** 1.0
        r = south_r(d) - th
    r += 0.35 * math.sin(d * 1.7) + 0.25 * math.sin(d * 4.1)
    ice_front.append((xs(r), y(d)))
# 冰覆盖：岩面（左）到冰前缘（右）
rock_side = [(xs(south_r(d)), y(d)) for d in [i * 0.5 for i in range(140, -1, -1)]]
poly(ice_front + rock_side, C["ice"], C["iceS"], 1.2)
# 冰洞：冰前缘和漏斗之间的空腔
cave = [(xs(38.5), y(3.5)), (xs(34), y(4.2)), (xs(30.5), y(6.5)), (xs(29.6), y(11)), (xs(30.2), y(15.5)), (xs(31.5), y(13)), (xs(33.5), y(10)), (xs(36.2), y(7.2))]
poly(cave, C["cave"], C["iceS"], 1)
text(xs(34.2), y(9.4), "冰洞", 11, C["sub"], "middle")
# 封在冰里的旧脚手架（虚线）
for d0 in range(18, 34, 4):
    add(f'<rect x="{xs(29.6):.1f}" y="{y(d0):.1f}" width="{SX*1.0:.1f}" height="{SY*4:.1f}" fill="none" stroke="{C["scaf"]}" stroke-width="1.3" stroke-dasharray="3,2"/>')
# 雪檐（顶上，悬出）
cornice = [(xs(47), y(-0.2)), (xs(40), y(-1.6)), (xs(32), y(-2.2)), (xs(26.6), y(-1.6)), (xs(25.4), y(-0.4)), (xs(26.2), y(0.9)), (xs(28.2), y(1.4)), (xs(38), y(0.6)), (xs(47), y(0))]
poly(cornice, C["snow"], "#b8c7d3", 1.2)
# 冰柱：雪檐下沿 + 冰前缘的凸起
def icicle(x0, y0, L, w=3.2):
    poly([(x0 - w, y0), (x0 + w, y0), (x0 + 0.4, y0 + L)], C["ice2"], C["iceS"], 0.8, 'opacity="0.95"')
for i, r in enumerate([26.4, 27.0, 27.6, 28.3, 29.0, 29.8]):
    icicle(xs(r), y(1.0) + random.uniform(-1, 2), random.uniform(10, 34))
for d in (12, 21, 33, 44, 55):
    r = None
    px = min(p[0] for p in ice_front if abs(p[1] - y(d)) < 3)
    icicle(px + 4, y(d), random.uniform(14, 30), 2.6)
# 北壁：薄冰皮 + 冰柱（顶上 0–40 m）
nf = [(xn(29) - SX * max(0, 1.6 * (1 - d / 42)) - 0.0, y(d)) for d in [i * 0.5 for i in range(0, 85)]]
poly(nf + [(xn(29), y(42)), (xn(29), y(0))], C["ice"], C["iceS"], 1)
for d in (0.5, 7, 16, 27):
    icicle(xn(29) - SX * 1.6 * (1 - d / 42) - 2, y(d) + 2, random.uniform(10, 22), 2.2)
# 地面积雪
poly([(XL, Y0), (xs(47), Y0 - 1), (xs(47), Y0 + 2), (XL, Y0 + 3)], C["snow"], "#b8c7d3")
poly([(xn(29.8), Y0 - 1), (XR, Y0 - 2), (XR, Y0 + 3), (xn(29.8), Y0 + 3)], C["snow"], "#b8c7d3")
text(xs(30), Y0 - 26, "雪檐（南沿，悬出 3–6 m，会塌）", 12, C["sub"], "middle")
text(xs(41), Y0 - 10, "锁口圈", 11, C["text"], "middle")
text(XL + 6, y(8), "覆盖层（冻土、砂砾）", 11, "#f6efe6")
text(XL + 6, y(9) + 14, "融化滑塌成漏斗", 11, "#f6efe6")
text(XL + 6, y(40), "基岩", 12, "#eeeae4")

# ---- 井架、钢缆、平台（北）
hx = xn(27.2)
pline([(hx - 26, Y0), (hx, Y0 - 54), (hx + 22, Y0)], "#55595f", 2.2)
pline([(hx - 13, Y0 - 27), (hx + 11, Y0 - 27)], "#55595f", 1.5)
add(f'<circle cx="{hx:.1f}" cy="{Y0-54:.1f}" r="4" fill="none" stroke="#55595f" stroke-width="1.6"/>')
pd = 88
px0 = hx - SX * 0.875
pline([(px0 + 1, Y0 - 54), (px0 + 1, y(pd))], "#55595f", 0.8)
pline([(px0 + SX * 1.75 - 1, Y0 - 54), (px0 + SX * 1.75 - 1, y(pd))], "#55595f", 0.8)
add(f'<rect x="{px0:.1f}" y="{y(pd):.1f}" width="{SX*1.75:.1f}" height="3.5" fill="#3b3f45"/>')
text(px0 - 4, y(pd) + 4, "1.75 m 平台", 11, C["text"], "end")
text(hx + 6, Y0 - 44, "井架（厚雾凇）", 11, C["sub"])

# ---- 停靠层（北边主入口，灰框挖进岩体）
def room(x0, d0, wm, hm, label=None, side="n", sealed=False):
    x = x0 if side == "n" else x0 - SX * wm
    add(f'<rect x="{x:.1f}" y="{y(d0):.1f}" width="{SX*wm:.1f}" height="{SY*hm:.1f}" fill="{C["room"]}" stroke="{C["roomS"]}" stroke-width="1.3"/>')
    if sealed:
        pline([(x, y(d0)), (x + SX * wm, y(d0 + hm))], C["roomS"], 1)
        pline([(x + SX * wm, y(d0)), (x, y(d0 + hm))], C["roomS"], 1)
    if label:
        tx = x + SX * wm / 2
        text(tx, y(d0 + hm / 2) + 4.5, label, 11, C["text"], "middle")
NX = xn(29.8)
for d, lab in ((12, "浅层基地 12 m"), (40, "B1 40 m"), (75, "B2 75 m"), (110, "B3 110 m"), (145, "核心 145 m")):
    room(NX, d - 3.2, 9.5, 3.2, lab)
# 风巷
for d in (50, 63):
    add(f'<rect x="{NX:.1f}" y="{y(d)-6:.1f}" width="{SX*6:.1f}" height="9" fill="{C["room"]}" stroke="{C["roomS"]}" stroke-width="1"/>')
    add(f'<line x1="{NX+SX*4:.1f}" y1="{y(d)-1.5:.1f}" x2="{xn(24.5):.1f}" y2="{y(d)-1.5:.1f}" stroke="#6b7480" stroke-width="1.4" marker-end="url(#arrw)"/>')
    text(NX + SX * 6 + 4, y(d) + 2, f"风巷 {d} m", 10.5, C["sub"])

# ---- 南壁：人工结构（立面、阳台、栈道），脚手架，锚点站
SW = lambda d: xs(south_r(d))
room(SW(46) - 0, 44, 6, 2.6, None, "s", sealed=True)
room(SW(80), 78, 8, 3.4, "住宅立面", "s")
room(SW(96), 94, 7, 2.6, None, "s", sealed=True)
room(SW(118), 116, 9, 3.6, "避难所入口", "s")
room(SW(134), 132, 6, 2.8, None, "s")
# 阳台 / 栈道（橙色小条，伸进坑里）
for d, w in ((80.6, 1.6), (96.4, 1.2), (118.8, 2.0), (134.4, 1.3), (60, 1.0)):
    add(f'<rect x="{SW(d):.1f}" y="{y(d):.1f}" width="{SX*w:.1f}" height="3.2" fill="none" stroke="{C["scaf"]}" stroke-width="1.6"/>')
# 脚手架（沿南壁，残破、有缺口）：竖杆 + 每 2 m 一步
def scaffold(d0, d1, gaps=()):
    x0 = SW((d0 + d1) / 2) + SX * 0.5
    x1 = x0 + SX * 1.0
    pline([(x0, y(d0)), (x0, y(d1))], C["scaf"], 1.3)
    pline([(x1, y(d0)), (x1, y(d1))], C["scaf"], 1.3)
    d = d0
    while d <= d1:
        if not any(g0 <= d <= g1 for g0, g1 in gaps):
            pline([(x0, y(d)), (x1, y(d))], C["scaf"], 1.6)
        d += 2
scaffold(38, 70, gaps=((44, 50), (58, 61)))
scaffold(84, 112, gaps=((92, 99),))
scaffold(122, 148)
text(SW(95) + SX * 2.2, y(95.5), "缺口：自己搭", 10.5, C["scaf"])
# 锚点站 + 绳
def anchor(x, d, label=None, rope=0, dead=False):
    add(f'<circle cx="{x:.1f}" cy="{y(d):.1f}" r="4.2" fill="{C["bg"] if dead else C["anchor"]}" stroke="#7a5b00" stroke-width="1.3"/>')
    if rope:
        pline([(x + 2, y(d) + 4), (x + 3, y(d + rope))], "#7a5b00", 0.9, 'stroke-dasharray="4,2"')
    if label: text(x + 8, y(d) + 4, label, 10.5, "#7a5b00")
anchor(SW(36) + 5, 36, "锚点站（冻住，要先敲出来）", 22)
anchor(SW(72) + 5, 72, None, 26)
anchor(SW(100) + 5, 100, "断电", 0, dead=True)
anchor(SW(124) + 5, 124, None, 20)
anchor(xn(29) - 6, 70, None, 0)
anchor(xn(29) - 6, 102, None, 0)
# 落冰
for (d0, dx) in ((48, 0), (57, 10)):
    x0 = min(p[0] for p in ice_front if abs(p[1] - y(d0)) < 3) + 12 + dx
    add(f'<line x1="{x0:.1f}" y1="{y(d0)+18:.1f}" x2="{x0+3:.1f}" y2="{y(d0+26):.1f}" stroke="{C["iceS"]}" stroke-width="1.5" stroke-dasharray="5,3" marker-end="url(#arr)"/>')
text(xs(22.5), y(72.5), "落冰（早上回暖）", 11, C["iceS"])
# 攀冰示意：人 + 两把镐
def climber(x, d, label):
    yy = y(d)
    add(f'<circle cx="{x:.1f}" cy="{yy-9:.1f}" r="2.6" fill="#2b2f35"/>')
    pline([(x, yy - 6.5), (x, yy + 2)], "#2b2f35", 1.8)
    pline([(x - 4, yy - 12), (x, yy - 5), (x + 4, yy - 12)], "#2b2f35", 1.2)
    pline([(x - 3, yy + 7), (x, yy + 2), (x + 3, yy + 7)], "#2b2f35", 1.2)
    text(x + 8, yy, label, 10.5, C["text"])
fx = lambda d: min(p[0] for p in ice_front if abs(p[1] - y(d)) < 3)
climber(fx(24) + 5, 24, "冰镐 + 冰爪")
climber(fx(46) + 5, 46, "跳起插镐")
climber(SW(84) + SX * 4.2, 86, "绳索：蹬壁下降")

# ---- 毒气潮汐
add(f'<rect x="{xs(29.5):.1f}" y="{y(70):.1f}" width="{xn(29)-xs(29.5):.1f}" height="{y(140)-y(70):.1f}" fill="url(#hatch)" opacity="0.8"/>')
for d, lab in ((70, "毒气最高 70 m（下午 2 点）"), (140, "毒气最低 140 m（凌晨 2 点）")):
    add(f'<line x1="{xs(29.5):.1f}" y1="{y(d):.1f}" x2="{xn(29):.1f}" y2="{y(d):.1f}" stroke="#8a9a20" stroke-width="1.2" stroke-dasharray="6,4"/>')
    text(CX + 6, y(d) - 5 if d == 70 else y(d) + 14, lab, 11, "#5f6c10", "middle")

# ---- 带的分界 + 右侧说明
for d in (35, 70):
    add(f'<line x1="{XL}" y1="{y(d):.1f}" x2="{W-20}" y2="{y(d):.1f}" stroke="{C["line"]}" stroke-width="1" stroke-dasharray="2,4"/>')
LX = 985
def zone(d0, d1, title, lines, color):
    add(f'<rect x="{LX-12}" y="{y(d0)+2:.1f}" width="5" height="{y(d1)-y(d0)-4:.1f}" fill="{color}"/>')
    text(LX, y(d0) + 20, title, 15, C["text"], weight="bold")
    for i, s in enumerate(lines):
        text(LX, y(d0) + 40 + i * 17, s, 12, C["sub"])
zone(0, 35, "冰封带 0–35 m", ["老冰 1–6 m 厚，越往上越厚", "冰瀑、冰柱、冰帘把漏斗撑直", "冰后面有冰洞，脚手架封在冰里", "冰镐 + 冰爪全程能用（上部冰硬脆）"], C["iceS"])
zone(35, 70, "消融带 35–70 m", ["岩石露出越来越多，冰在化", "冰镐只能跳起来瞬间插住", "落冰的源头；风巷 50 / 63 m", "0 °C 线在这里：夜里往下、午后往上"], "#8fb6cc")
zone(70, 150, "岩壁 / 人工带 70–150 m", ["没有冰墙，湿黑岩壁", "锚杆钢筋网、管线、立面、入口", "脚手架全程（残破，可拆可搭）", "锚点站最密：绳索 + 电动上升器", "毒气潮汐 70–140 m"], "#8d8882")
# 0 °C 线范围
bx = LX - 26
add(f'<line x1="{bx}" y1="{y(30):.1f}" x2="{bx}" y2="{y(60):.1f}" stroke="#c0504d" stroke-width="2"/>')
for d in (30, 60): add(f'<line x1="{bx-4}" y1="{y(d):.1f}" x2="{bx+4}" y2="{y(d):.1f}" stroke="#c0504d" stroke-width="2"/>')

# 标题、图例、刻度
text(20, 30, "坑的剖面（南 ← → 北，穿过提升线）", 18, C["text"], weight="bold")
text(20, 52, "水平方向放大约 1.4 倍；米数是参考。红竖线 = 0 °C 线一天里移动的范围（约 30–60 m）。", 12, C["sub"])
for d in range(0, 151, 10):
    add(f'<line x1="{XR+2}" y1="{y(d):.1f}" x2="{XR+8}" y2="{y(d):.1f}" stroke="{C["line"]}"/>')
    text(XR + 11, y(d) + 4, f"{d}", 10, C["sub"])
lg = [(C["ice"], "冰"), (C["snow"], "雪"), (C["room"], "房间 / 入口"), ("none", "脚手架 / 阳台"), (C["anchor"], "锚点站")]
lx, ly = LX, y(150) + 36
for i, (fill, lab) in enumerate(lg):
    xx = lx + (i % 3) * 120; yy = ly + (i // 3) * 20
    stroke = C["scaf"] if lab.startswith("脚手架") else ("#7a5b00" if lab == "锚点站" else "#8a949e")
    add(f'<rect x="{xx}" y="{yy-10}" width="14" height="10" fill="{fill}" stroke="{stroke}" stroke-width="1.3"/>')
    text(xx + 19, yy, lab, 11, C["sub"])
text(20, H - 14, "南 ←", 12, C["sub"]); text(XR - 4, H - 14, "→ 北", 12, C["sub"], "end")
add("</svg>")
pathlib.Path("Docs/Diagrams/pit_section.svg").write_text("\n".join(out), encoding="utf-8")
print("ok")
