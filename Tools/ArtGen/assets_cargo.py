"""货物：原点在底面中心，正面 +Z。占格 0.5 m；外形比格子小 1–2 cm，放在相邻格子里不会穿插。"""
import math

from fpmesh import Mesh as _Mesh, V


class Mesh(_Mesh):
    """货物会被搬起、翻倒，底面也要封上：忽略 box() 里对 'ny' 的跳过。"""
    def box(self, lo, hi, mat, skip=(), **kw):
        return super().box(lo, hi, mat, skip=tuple(k for k in skip if k != "ny"), **kw)
from registry import asset
from texdefs import rect_uv, sub_uv

P = "tex_atlas_props"
IRON = "tex_iron_dark"


def R(key):
    return rect_uv(P, key)


@asset("crate", "1 × 1 格（0.5 × 0.5），高 0.45", "cargo")
def crate():
    m = Mesh("crate")
    B = "tex_paint_blue"
    w, d, h, t = 0.215, 0.235, 0.45, 0.018
    # 敞口铁皮箱：四壁（内外两面）+ 底 + 口沿
    m.box((-w, 0, -d), (w, 0.03, d), B, skip=("py",))
    for sx in (-1, 1):
        a, b = sorted((sx * w, sx * (w - t)))
        m.box((a, 0, -d), (b, h - 0.02, d), B, skip=("py", "ny"))
    for sz in (-1, 1):
        a, b = sorted((sz * d, sz * (d - t)))
        m.box((-w + t, 0, a), (w - t, h - 0.02, b), B, skip=("py", "ny", "px", "nx"))
    for sz in (-1, 1):   # 口沿卷边
        m.box((-w - 0.01, h - 0.03, sz * d - 0.012), (w + 0.01, h, sz * d + 0.012), IRON)
    for sx in (-1, 1):
        m.box((sx * w - 0.012, h - 0.03, -d + 0.012), (sx * w + 0.012, h, d - 0.012), IRON)
    # 加强筋（前后各两道竖筋）、底部包角
    for sz in (-1, 1):
        for x in (-0.18, 0.18):
            m.box((x - 0.015, 0.03, sz * (d + 0.008) - 0.008), (x + 0.015, h - 0.03, sz * (d + 0.008) + 0.008), IRON)
    # 提手：左右两侧的弯钢条
    for sx in (-1, 1):
        x = sx * (w + 0.024)
        m.beam((sx * w, 0.36, -0.1), (x, 0.36, -0.1), 0.02, 0.02, IRON)
        m.beam((sx * w, 0.36, 0.1), (x, 0.36, 0.1), 0.02, 0.02, IRON)
        m.beam((x, 0.36, -0.11), (x, 0.36, 0.11), 0.022, 0.022, IRON, caps=True)
    # 标签
    m.quad_atlas((0, 0.25, d + 0.0085), (0, 0, 1), 0.27, 0.135, P, R("label_parts"))
    # 箱里的零件：齿轮、轴、法兰块（露出箱口一点点）
    m.box((-w + t, 0.03, -d + t), (w - t, 0.30, d - t), IRON, skip=("ny", "px", "nx", "pz", "nz"))
    m.cyl((-0.1, 0.30, -0.08), (-0.1, 0.36, -0.08), 0.085, 10, IRON, smooth=False)
    m.cyl((-0.1, 0.36, -0.08), (-0.1, 0.39, -0.08), 0.03, 6, IRON)
    m.cyl((0.02, 0.33, 0.12), (0.2, 0.36, -0.05), 0.025, 6, IRON)
    m.box((0.04, 0.30, 0.0), (0.16, 0.37, 0.12), IRON, skip=("ny",))
    m.cyl((0.1, 0.30, -0.15), (0.1, 0.34, -0.15), 0.05, 8, IRON, smooth=False)
    return m


@asset("lathe", "2 × 1 格（1.0 × 0.5），高 1.1", "cargo")
def lathe():
    m = Mesh("lathe")
    G = "tex_paint_green"
    # 底座：两个床脚柜 + 中间接屑盘
    for x0, x1 in ((-0.48, -0.2), (0.22, 0.46)):
        m.box((x0, 0, -0.22), (x1, 0.72, 0.2), G, skip=("ny",))
        m.box((x0 - 0.01, 0, -0.23), (x1 + 0.01, 0.06, 0.21), IRON, skip=("ny",))
        m.quad_atlas(((x0 + x1) / 2, 0.42, 0.2005), (0, 0, 1), x1 - x0 - 0.06, 0.5, G, (0.1, 0.1, 0.5, 0.6))
    m.box((-0.2, 0.55, -0.2), (0.22, 0.6, 0.18), IRON, skip=())
    m.box((-0.48, 0.72, -0.24), (0.47, 0.76, 0.22), G, skip=())     # 床身底板
    # 床身 + 导轨
    m.box((-0.46, 0.76, -0.14), (0.45, 0.86, 0.1), G, skip=("ny",))
    for z in (-0.1, 0.06):
        m.box((-0.46, 0.86, z - 0.025), (0.45, 0.885, z + 0.025), IRON, skip=("ny",))
    # 主轴箱（左）：顶到 1.1
    m.box((-0.47, 0.86, -0.2), (-0.17, 1.1, 0.14), G, skip=("ny",))
    m.box((-0.49, 0.86, -0.22), (-0.47, 1.06, 0.1), IRON, skip=())    # 皮带罩
    m.quad_atlas((-0.32, 1.02, 0.1405), (0, 0, 1), 0.16, 0.08, P, R("nameplate"))
    for i, x in enumerate((-0.42, -0.32, -0.22)):  # 变速手柄
        m.cyl((x, 0.94, 0.14), (x, 0.94, 0.2), 0.012, 5, IRON)
        m.cyl((x, 0.94, 0.2), (x, 0.94, 0.22), 0.022, 6, IRON)
    # 卡盘（朝 +X）
    m.cyl((-0.17, 0.99, -0.03), (-0.1, 0.99, -0.03), 0.085, 10, IRON, cap_rect=R("chuck"), cap_mat=P)
    # 尾座（右）
    m.box((0.22, 0.885, -0.12), (0.4, 1.02, 0.08), G, skip=("ny",))
    m.cyl((0.1, 0.99, -0.03), (0.22, 0.99, -0.03), 0.03, 6, IRON, caps=(True, False))
    m.cyl((0.4, 0.99, -0.03), (0.46, 0.99, -0.03), 0.01, 5, IRON, caps=(False, False))
    m.cyl((0.45, 0.95, -0.03), (0.45, 1.03, -0.03), 0.04, 8, IRON, smooth=False)
    # 溜板箱 + 刀架（中间）
    m.box((-0.05, 0.885, -0.13), (0.12, 0.93, 0.1), G, skip=("ny",))
    m.box((-0.05, 0.7, 0.1), (0.12, 0.92, 0.17), G, skip=())
    m.box((0.0, 0.93, -0.07), (0.07, 1.0, 0.0), IRON, skip=("ny",))
    m.cyl((0.035, 0.81, 0.17), (0.035, 0.81, 0.19), 0.06, 8, IRON, smooth=False)   # 大手轮
    m.cyl((0.09, 0.88, 0.17), (0.09, 0.88, 0.2), 0.008, 4, IRON)
    # 丝杠、光杠
    m.cyl((-0.17, 0.79, 0.12), (0.45, 0.79, 0.12), 0.01, 5, IRON, caps=(False, False))
    m.cyl((-0.17, 0.75, 0.12), (0.45, 0.75, 0.12), 0.008, 4, IRON, caps=(False, False))
    # 电机（后面）
    m.cyl((-0.45, 0.4, -0.15), (-0.22, 0.4, -0.15), 0.08, 8, G)
    return m


@asset("radiator", "2 × 1 格（1.0 × 0.5），高 0.6", "cargo")
def radiator():
    m = Mesh("radiator")
    W = "tex_wood_old"
    # 木托盘
    for z in (-0.2, 0.0, 0.2):
        m.box((-0.49, 0.0, z - 0.04), (0.49, 0.06, z + 0.04), W, skip=("ny",))
    for x in (-0.42, -0.14, 0.14, 0.42):
        m.box((x - 0.06, 0.06, -0.24), (x + 0.06, 0.08, 0.24), W, skip=("ny",))
    # 暖气片：10 片，每片前后两根竖柱 + 中间腹板，上下两根横管穿起来
    n = 10
    L = 0.9
    for i in range(n):
        x = -L / 2 + (i + 0.5) * L / n
        for z in (-0.045, 0.045):
            m.box((x - 0.034, 0.08, z - 0.034), (x + 0.034, 0.6, z + 0.034), IRON, skip=("ny",))
        m.box((x - 0.012, 0.14, -0.011), (x + 0.012, 0.55, 0.011), IRON, skip=("ny", "py"))
    for y in (0.13, 0.55):
        m.cyl((-L / 2 - 0.02, y, 0), (L / 2 + 0.02, y, 0), 0.03, 6, IRON)
    # 堵头
    for sx in (-1, 1):
        for y in (0.13, 0.55):
            m.cyl((sx * (L / 2 + 0.02), y, 0), (sx * (L / 2 + 0.04), y, 0), 0.04, 6, IRON, smooth=False)
    # 捆扎钢带
    for x in (-0.3, 0.3):
        m.box((x - 0.012, 0.08, -0.09), (x + 0.012, 0.605, -0.081), "tex_steel_rust", skip=("ny",))
        m.box((x - 0.012, 0.08, 0.081), (x + 0.012, 0.605, 0.09), "tex_steel_rust", skip=("ny",))
        m.box((x - 0.012, 0.6, -0.09), (x + 0.012, 0.605, 0.09), "tex_steel_rust", skip=("ny",))
    return m


@asset("instrument", "1 × 1 格（0.5 × 0.5），高 0.4，易碎", "cargo")
def instrument():
    m = Mesh("instrument")
    C = "tex_console_paint"
    w, d, h = 0.22, 0.205, 0.33
    for x in (-0.18, 0.18):
        for z in (-0.18, 0.18):
            m.box((x - 0.025, 0, z - 0.025), (x + 0.025, 0.02, z + 0.025), IRON, skip=("ny",))
    m.box((-w, 0.02, -d), (w, h, d), C, skip=("ny", "pz"))
    # 正面：前框 + 面板（图集：示波管、玻璃表、旋钮）
    m.box((-w - 0.012, 0.02, d - 0.02), (w + 0.012, h + 0.012, d + 0.012), IRON)
    m.quad_atlas((0, (0.02 + h + 0.012) / 2, d + 0.0125), (0, 0, 1), 2 * w, h - 0.02 - 0.012, P, R("scope_front"))
    # 玻璃表盘外凸的表圈（右上）
    m.ring((0.075, 0.262, d + 0.016), (0, 0, 1), 0.06, 0.05, 0.024, 10, IRON, smooth=False)
    # 示波管遮光罩
    for (a, b) in (((-0.19, 0.31, d), (-0.03, 0.32, d + 0.04)), ((-0.19, 0.155, d), (-0.03, 0.165, d + 0.04))):
        m.box(a, b, IRON)
    # 提手
    for x in (-0.14, 0.14):
        m.box((x - 0.015, h, -0.02), (x + 0.015, h + 0.03, 0.02), IRON, skip=("ny",))
        m.beam((x, h + 0.03, 0), (x * 0.85, 0.395, 0), 0.02, 0.02, IRON)
    m.beam((-0.12, 0.395, 0), (0.12, 0.395, 0), 0.025, 0.02, IRON, caps=True)
    # 顶上"小心玻璃"标签、侧面散热孔
    m.quad_atlas((0, h + 0.001, -0.12), (0, 1, 0), 0.2, 0.1, P, R("label_fragile"), up=(0, 0, -1))
    for sx in (-1, 1):
        for k in range(4):
            y = 0.12 + k * 0.045
            m.box((sx * w - 0.003, y, -0.1), (sx * w + 0.003, y + 0.015, 0.1), IRON, skip=())
    return m


@asset("cable_spool", "1 × 1 格（0.5 × 0.5），高 0.5", "cargo")
def cable_spool():
    m = Mesh("cable_spool")
    WD = "tex_wood_planks"
    r = 0.245
    y = r
    half = 0.23
    ft = 0.035
    for sx in (-1, 1):   # 两块侧板，外侧贴图集里的线盘面
        a = sx * (half - ft); b = sx * half
        # cyl 从内侧 a 画到外侧 b：外侧端面是 c1（两边都一样），贴线盘面图案
        m.cyl((a, y, 0), (b, y, 0), r, 12, WD, smooth=False, cap_mat=P, cap_rect=R("spool_face"),
              caps=(False, True))
        cap_in = [V(a, y + r * math.sin(2 * math.pi * i / 12), r * math.cos(2 * math.pi * i / 12)) for i in range(12)]
        m.face(cap_in, WD, normal=(-sx, 0, 0))
    # 铜缆卷（侧板之间），最外一圈
    m.cyl((-half + ft, y, 0), (half - ft, y, 0), 0.19, 12, P, caps=(False, False), tile=0.6)
    # 把铜缆的 UV 压到图集的铜线区域
    cu = R("copper")
    faces = m.faces[-12:]
    for k, (pts, uvs, mat, sm) in enumerate(faces):
        u0 = cu[0] + (cu[2] - cu[0]) * (k / 12); u1 = cu[0] + (cu[2] - cu[0]) * ((k + 1) / 12)
        m.faces[len(m.faces) - 12 + k] = (pts, [(u0, cu[1]), (u1, cu[1]), (u1, cu[3]), (u0, cu[3])], mat, sm)
    # 穿轴的方木、侧板上的螺栓、线头
    m.box((-half - 0.02, y - 0.03, -0.03), (half + 0.02, y + 0.03, 0.03), WD)
    m.cyl((0.1, y + 0.13, 0.12), (0.12, y + 0.21, 0.2), 0.012, 5, P, caps=(False, True), tile=1.0)
    return m


@asset("ration_crate", "1 × 1 格（0.5 × 0.5），高 0.3", "cargo")
def ration_crate():
    m = Mesh("ration_crate")
    WD = "tex_wood_old"
    w, d, h = 0.215, 0.23, 0.3
    m.box((-w, 0.0, -d), (w, h, d), WD, skip=("ny",))
    # 箱框：四条竖角 + 上下两道箍条
    for sx in (-1, 1):
        for sz in (-1, 1):
            xa, xb = sorted((sx * (w - 0.03), sx * (w + 0.012)))
            za, zb = sorted((sz * (d - 0.03), sz * (d + 0.012)))
            m.box((xa, 0, za), (xb, h + 0.004, zb), WD, skip=("ny",))   # 比箱顶高 4 mm，顶面不和箱顶共面
    for y0 in (0.0, h - 0.05):
        for sz in (-1, 1):
            m.box((-w + 0.03, y0, sz * d - 0.0 - (0.0 if sz > 0 else 0.012)), (w - 0.03, y0 + 0.05, sz * d + (0.012 if sz > 0 else 0.0)), WD, skip=())
        for sx in (-1, 1):
            m.box((sx * w - (0 if sx > 0 else 0.012), y0, -d + 0.03), (sx * w + (0.012 if sx > 0 else 0), y0 + 0.05, d - 0.03), WD, skip=())
    # 顶板接缝（两道细槽用薄条表示）
    for x in (-0.08, 0.08):
        m.box((x - 0.006, h, -d), (x + 0.006, h + 0.004, d), "tex_wood_planks", skip=("ny",))
    # 模板喷字：正面 + 顶面
    m.quad_atlas((0, 0.15, d + 0.0125), (0, 0, 1), 0.34, 0.17, P, R("label_ration"))
    m.quad_atlas((0, h + 0.005, 0), (0, 1, 0), 0.28, 0.14, P, R("label_ration"), up=(0, 0, -1))
    # 两侧绳把手
    for sx in (-1, 1):
        x = sx * (w + 0.015)
        m.beam((x, 0.2, -0.08), (x + sx * 0.012, 0.16, 0), 0.015, 0.015, "tex_wood_planks", caps=True)
        m.beam((x + sx * 0.012, 0.16, 0), (x, 0.2, 0.08), 0.015, 0.015, "tex_wood_planks", caps=True)
    return m


@asset("med_box", "1 × 1 格（0.5 × 0.5），高 0.25", "cargo")
def med_box():
    m = Mesh("med_box")
    WH = "tex_paint_white"
    w, d, h = 0.23, 0.2, 0.22
    m.box((-w, 0.004, -d), (w, h - 0.06, d), WH, skip=("ny",))   # 箱底比防滑脚高 4 mm（翻倒时底面不闪）
    m.box((-w - 0.008, h - 0.06, -d - 0.008), (w + 0.008, h, d + 0.008), WH, skip=())   # 盖子
    m.quad_atlas((0, h + 0.001, 0), (0, 1, 0), 0.22, 0.22, P, R("red_cross"), up=(0, 0, -1))
    m.quad_atlas((0, 0.085, d + 0.001), (0, 0, 1), 0.13, 0.13, P, R("red_cross"))
    # 搭扣、合页、提手（平放）
    for x in (-0.12, 0.12):
        m.box((x - 0.02, h - 0.1, d), (x + 0.02, h - 0.03, d + 0.012), IRON)
    for x in (-0.13, 0.13):
        m.box((x - 0.03, h - 0.08, -d - 0.012), (x + 0.03, h - 0.04, -d), IRON)
    for x in (-0.07, 0.07):
        m.box((x - 0.012, h, -0.02), (x + 0.012, h + 0.012, 0.02), IRON, skip=("ny",))
    m.beam((-0.07, h + 0.02, 0), (0.07, h + 0.02, 0), 0.025, 0.016, IRON, caps=True)
    # 防滑脚
    for x in (-0.19, 0.19):
        for z in (-0.16, 0.16):
            m.box((x - 0.02, -0.0, z - 0.02), (x + 0.02, 0.01, z + 0.02), IRON, skip=("ny",))
    return m


@asset("child_bed", "2 × 1 格（1.0 × 0.5），高 0.8，高瘦易倒", "cargo")
def child_bed():
    m = Mesh("child_bed")
    WH = "tex_paint_white"
    F = "tex_fabric"
    L, Wd = 0.47, 0.225
    # 床头 / 床尾：两根立柱 + 上下横管 + 竖栏杆
    for sx, top in ((-1, 0.8), (1, 0.7)):
        x = sx * L
        for z in (-Wd, Wd):
            m.cyl((x, 0, z), (x, top - 0.02, z), 0.016, 6, WH, caps=(False, False))
            m.cyl((x, top - 0.02, z), (x, top, z), 0.024, 6, WH, smooth=False)    # 柱顶球
        for y in (0.3, top - 0.06):
            m.cyl((x, y, -Wd), (x, y, Wd), 0.012, 5, WH, caps=(False, False))
        for k in range(1, 6):
            z = -Wd + 2 * Wd * k / 6
            m.cyl((x, 0.3, z), (x, top - 0.06, z), 0.007, 4, WH, caps=(False, False))
    # 侧框（角铁）+ 床板钢丝网（简化成几根横条）+ 床垫
    for z in (-Wd, Wd):
        m.box((-L, 0.3, z - 0.012), (L, 0.33, z + 0.012), WH)
    for k in range(5):
        x = -L + 0.08 + k * (2 * L - 0.16) / 4
        m.box((x - 0.01, 0.31, -Wd), (x + 0.01, 0.325, Wd), WH, skip=())
    m.box((-L + 0.02, 0.33, -Wd + 0.015), (L - 0.02, 0.41, Wd - 0.015), F, skip=("ny",))
    m.box((-L + 0.04, 0.41, -0.15), (-L + 0.22, 0.46, 0.15), P, skip=("ny",),
          atlas={"py": (P, R("pillow"))}, mats={"px": F, "nx": F, "pz": F, "nz": F})
    # 侧面安全栏（一侧，高 0.55）
    for x in (-0.3, 0.0, 0.3):
        m.cyl((x, 0.33, Wd), (x, 0.58, Wd), 0.007, 4, WH, caps=(False, False))
    m.cyl((-L, 0.58, Wd), (L, 0.58, Wd), 0.01, 5, WH, caps=(False, False))
    return m
