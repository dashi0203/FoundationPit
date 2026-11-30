"""玩法必需：平台、停靠层洞口、井架、稳车房。坐标全部是 Unity 坐标（见 fpmesh.py）。"""
import math

from fpmesh import Mesh, V
from parts import ladder, railing, rivet_plate, snow_slab, window_box, downpipe, wall, gable_roof
from registry import asset
from texdefs import rect_uv

Y = "tex_paint_yellow"
STEEL = "tex_steel_dark"
PLATE = "tex_checker_plate"


# ====================================================================== platform
@asset("platform", "3 × 3，原点 = 甲板上表面中心", "pit", view=(0.55, 0.9, 1.0))
def platform():
    m = Mesh("platform")
    h = 1.5
    # 甲板：花纹板 + 黄色 0.5 m 网格（tex_platform_deck 整张 = 3 m，网格线正好落在 x/z = -1.5, -1.0 … 1.5）
    m.box((-h, -0.03, -h), (h, 0.0, h), STEEL, mats={"py": "tex_platform_deck"}, skip=("ny",))
    # 甲板下 0.25 m 钢框：四周槽钢 + 井字梁
    d = 0.25
    t = 0.10
    m.box((-h, -d, -h), (h, -0.03, -h + t), STEEL)
    m.box((-h, -d, h - t), (h, -0.03, h), STEEL)
    m.box((-h, -d, -h + t), (-h + t, -0.03, h - t), STEEL, skip=("pz", "nz"))
    m.box((h - t, -d, -h + t), (h, -0.03, h - t), STEEL, skip=("pz", "nz"))
    for x in (-0.5, 0.5):
        m.box((x - 0.04, -0.2, -h + t), (x + 0.04, -0.03, h - t), STEEL, skip=("pz", "nz", "py"))
    for z in (-0.5, 0.5):
        m.box((-h + t, -0.2, z - 0.04), (h - t, -0.03, z + 0.04), STEEL, skip=("px", "nx", "py"))
    # 护栏：1.1 m 高，前边（+Z）中间留 1 m 门洞
    H = 1.1
    pw = 0.06
    # 四角立柱（中心正好在 (±1.5, ±1.5)），顶到 1.06，上面是吊耳
    for sx in (-1, 1):
        for sz in (-1, 1):
            c = V(sx * h, 0, sz * h)
            m.box(c + V(-pw / 2, -0.03, -pw / 2), c + V(pw / 2, 1.06, pw / 2), Y, skip=("ny",))
            m.box(c + V(-0.05, 1.04, -0.05), c + V(0.05, 1.06, 0.05), STEEL, skip=("ny",))
            # 吊耳：竖直钢板环，孔心 = (±1.5, 1.1, ±1.5)，板面朝平台中心方向
            axis = V(-sx, 0, -sz).normalized()
            m.ring(c + V(0, 1.105, 0), axis, 0.055, 0.025, 0.03, 8, STEEL, smooth=False)
    # 栏杆段（端点退到立柱外面一点，不和吊耳打架）
    def rail_run(a, b, end_posts=(False, False)):
        railing(m, a, b, H, Y, spacing=0.75, post=0.045, rail=0.045, toe=0.1, end_posts=end_posts)
    rail_run((-h, 0, -h), (h, 0, -h))            # 后边（控制台一侧）
    rail_run((-h, 0, -h), (-h, 0, h))            # 左
    rail_run((h, 0, -h), (h, 0, h))              # 右
    # 前边两段：门柱外皮正好在 x = ±0.5，净宽 1 m
    rail_run((-h, 0, h), (-0.5 - 0.0225, 0, h), end_posts=(False, True))
    rail_run((0.5 + 0.0225, 0, h), (h, 0, h), end_posts=(True, False))
    # 稳绳导向套：(±1.75, 0.3, 0)，竖管（带孔）+ 两层支架焊在侧边立柱上
    for sx in (-1, 1):
        c = V(sx * 1.75, 0.3, 0)
        m.ring(c, (0, 1, 0), 0.085, 0.045, 0.24, 8, STEEL)
        for y in (0.2, 0.4):
            for z in (-0.06, 0.06):
                m.box((sx * 1.5, y - 0.015, z - 0.012), (sx * 1.67, y + 0.015, z + 0.012), STEEL, skip=())
        m.box((sx * 1.5 - 0.03 * sx, -0.25, -0.1), (sx * 1.53, 0.45, 0.1), STEEL, skip=())
    return m


# ====================================================================== landing
@asset("landing", "4 × 1.4 × 3，原点 = 门框底边中心、与坑壁平齐", "pit")
def landing():
    m = Mesh("landing")
    C = "tex_concrete_old"
    # 混凝土门框：外 4 x 3，厚 0.6（z ∈ [-0.6, 0]，前脸和坑壁平齐），洞口 3.0 x 2.6
    m.box((-2.0, 0, -0.6), (-1.5, 3.0, 0), C)
    m.box((1.5, 0, -0.6), (2.0, 3.0, 0), C)
    m.box((-1.5, 2.6, -0.6), (1.5, 3.0, 0), C, skip=())
    # 门框内口包角钢
    for sx in (-1, 1):
        m.box((sx * 1.5 - 0.04 * (sx > 0), 0, -0.04), (sx * 1.5 + 0.04 * (sx < 0), 2.6, 0.005), STEEL)
    m.box((-1.5, 2.56, -0.04), (1.5, 2.6, 0.005), STEEL)
    # 门槛：洞口地面的钢板（隧道地面接在 y = 0）
    m.box((-1.5, -0.12, -0.6), (1.5, 0.0, 0.0), PLATE, skip=("ny",))
    # 停靠平台：z ∈ [0, 1.4]，宽 3 m，甲板面 y = 0
    m.box((-1.5, -0.03, 0.0), (1.5, 0.0, 1.32), PLATE, skip=("ny", "pz"))
    # 悬臂梁（埋进墙里，从 z = -0.6 伸到 1.4）+ 前沿槽钢
    for x in (-1.42, 0.0, 1.42):   # 底面比前沿槽钢高 2 cm，免得共面
        m.box((x - 0.06, -0.20, -0.6), (x + 0.06, -0.03, 1.36), STEEL, skip=("py", "nz"))
    m.box((-1.5, -0.22, 1.32), (1.5, 0.0, 1.4), Y, skip=())
    m.box((-1.5, -0.21, 0.0), (1.5, -0.03, 0.08), STEEL, skip=("py",))
    # 两侧栏杆 1.1 m（前端开口，对着平台）
    for sx in (-1, 1):
        railing(m, (sx * 1.47, 0, 0.03), (sx * 1.47, 0, 1.37), 1.1, Y, spacing=0.67, post=0.05, toe=0.1)
    # 洞口顶上一盏防爆灯的底座 + 门框上的锈水痕（靠贴图） – 只做底座
    m.box((-0.12, 2.48, -0.1), (0.12, 2.56, 0.02), STEEL)
    return m


# ====================================================================== headframe
# 钢缆走廊（代码画钢缆时参考）：四根提升缆从天轮往 +Z 方向斜着下到稳车房（z ≈ +20、y ≈ 2.6），
# 名义路线 y ≈ 22.6 - 1.05 (z - 1.5)。模型里 x ∈ [-3.1, 3.1] 的范围内，在这条线上下各 1 m 的带子里
# 没有横向构件：塔架前面 y 18.5–21、背面 y 7–15 的中间不做斜撑，塔里面不做横撑。
def _leg(sx, back, y):
    t = y / 22.0
    x = sx * (4.6 + (3.2 - 4.6) * t)
    z = (14.6 + (11.0 - 14.6) * t) if back else (5.4 + (4.0 - 5.4) * t)
    return V(x, y, z)


@asset("headframe", "原点 = 提升线在地面上的点；腿 x∈[-5,5] z∈[5,15]；悬臂 z∈[-2,3]；天轮梁 y = 22", "surface", view=(-0.85, 0.35, -1.0))
def headframe():
    m = Mesh("headframe")
    S = STEEL
    LW = 0.42   # 腿
    GW = 0.26   # 横梁
    BW = 0.16   # 斜撑
    levels = [0.4, 5.5, 11.0, 16.5, 21.8]
    # ---- 四条腿 + 基础
    for sx in (-1, 1):
        for back in (False, True):
            p0 = _leg(sx, back, -0.3)
            p1 = _leg(sx, back, 21.8)
            m.beam(p0, p1, LW, LW, S, up=(0, 0, 1))
            b = _leg(sx, back, 0)
            m.box(b + V(-0.4, -0.4, -0.4), b + V(0.4, 0.3, 0.4), "tex_concrete_old", skip=("ny",))
            m.box(b + V(-0.34, 0.3, -0.34), b + V(0.34, 0.34, 0.34), S, skip=("ny",))
            # 节点板（铆钉板）：每层横梁和腿相交处，贴在腿外侧两个面上
            for y in levels[1:4]:
                c = _leg(sx, back, y)
                m.obox(c + V(sx * (LW / 2 + 0.01), 0, 0), (1, 0, 0), (0, 1, 0), (0, 0, 1), 0.015, 0.45, 0.45, S)
                zf = -1 if not back else 1
                m.obox(c + V(0, 0, zf * (LW / 2 + 0.01)), (1, 0, 0), (0, 1, 0), (0, 0, 1), 0.45, 0.45, 0.015, S)
    # ---- 横梁（girt）
    for y in levels[1:4]:
        for sx in (-1, 1):
            m.beam(_leg(sx, False, y), _leg(sx, True, y), GW, GW, S)       # 侧面
        m.beam(_leg(-1, False, y), _leg(1, False, y), GW, GW, S)            # 前面
        if y != 11.0:
            m.beam(_leg(-1, True, y), _leg(1, True, y), GW, GW, S)         # 背面（11 m 那层让给钢缆）
    # ---- 侧面 X 斜撑（四个格）
    for sx in (-1, 1):
        for y0, y1 in zip(levels[:-1], levels[1:]):
            a0, a1 = _leg(sx, False, y0), _leg(sx, True, y0)
            b0, b1 = _leg(sx, False, y1), _leg(sx, True, y1)
            m.beam(a0, b1, BW, BW, S)
            m.beam(a1, b0, BW, BW, S)
    # ---- 前面：底层是门洞（只做角撑），中间两格 X 撑，顶格空着给钢缆
    for y0, y1 in ((5.5, 11.0), (11.0, 16.5)):
        m.beam(_leg(-1, False, y0), _leg(1, False, y1), BW, BW, S)
        m.beam(_leg(1, False, y0), _leg(-1, False, y1), BW, BW, S)
    for sx in (-1, 1):
        a = _leg(sx, False, 3.6)
        g = _leg(sx, False, 5.5)
        m.beam(a, g + V(-sx * 1.6, 0, 0), BW, BW, S)
        a = _leg(sx, False, 18.4)
        m.beam(_leg(sx, False, 16.5) + V(-sx * 0.0, 0, 0), _leg(sx, False, 16.5) + V(-sx * 1.2, 0, 0), BW, BW, S)
    # ---- 背面：底格、顶格 X 撑；中间（5.5–16.5）中间空着
    for y0, y1 in ((0.4, 5.5), (16.5, 21.8)):
        m.beam(_leg(-1, True, y0), _leg(1, True, y1), BW, BW, S)
        m.beam(_leg(1, True, y0), _leg(-1, True, y1), BW, BW, S)
    for sx in (-1, 1):  # 背面中格只在腿边做 K 撑
        m.beam(_leg(sx, True, 5.5), _leg(sx, True, 9.0) + V(-sx * 1.0, 0, 0), BW, BW, S)
        m.beam(_leg(sx, True, 16.5), _leg(sx, True, 13.5) + V(-sx * 1.0, 0, 0), BW, BW, S)
    # ---- 悬臂：两侧桁架（x = ±3.2），上弦 y 21.8（顶面 22.0）从 z -2.4 到 11，下弦 y 19.6
    zt = -2.1
    for sx in (-1, 1):
        x = sx * 3.2
        m.beam((x, 21.8, zt), (x, 21.8, 11.2), 0.4, 0.4, S, caps=True)
        fl = _leg(sx, False, 19.6)
        m.beam((x, 19.6, zt), (x, 19.6, fl.z), 0.3, 0.3, S, caps=True)
        zs = [zt + 0.05, -0.8, 0.8, 2.4, fl.z]
        for i, z in enumerate(zs[:-1]):
            m.beam((x, 19.6, z), (x, 21.8, z), 0.2, 0.2, S)
            z1 = zs[i + 1]
            if i % 2 == 0:
                m.beam((x, 19.6, z), (x, 21.8, z1), BW, BW, S)
            else:
                m.beam((x, 21.8, z), (x, 19.6, z1), BW, BW, S)
        # 斜撑：前腿 11 m 处 -> 悬臂下弦 z = -0.8
        m.beam(_leg(sx, False, 11.0), (x, 19.6, -0.8), 0.3, 0.3, S)
        rivet_plate(m, (x + sx * 0.16, 19.6, -0.8), (sx, 0, 0), 0.6, 0.5, S)
        rivet_plate(m, (x + sx * 0.2, 21.8, zt + 0.3), (sx, 0, 0), 0.7, 0.4, S)
    # 悬臂端头框架（z = -2.35）：上、下横梁 + X 撑
    m.beam((-3.2, 21.8, zt + 0.05), (3.2, 21.8, zt + 0.05), 0.2, 0.4, S)
    m.beam((-3.2, 19.6, zt + 0.05), (3.2, 19.6, zt + 0.05), 0.25, 0.25, S)
    m.beam((-3.2, 19.6, zt + 0.05), (3.2, 21.8, zt + 0.05), BW, BW, S)
    m.beam((3.2, 19.6, zt + 0.05), (-3.2, 21.8, zt + 0.05), BW, BW, S)
    for z in (-0.75, 0.75):   # 悬臂下横梁（避开 z = 0、±1.5 的竖缆）
        m.beam((-3.2, 19.6, z), (3.2, 19.6, z), 0.22, 0.22, S)
    # 塔顶框（y 21.8，z = 4 和 11）
    for z in (4.0, 11.0):
        m.beam((-3.2, 21.8, z), (3.2, 21.8, z), 0.3, 0.4, S)
    # ---- 天轮梁：四根纵向工字钢 x = ±0.95、±2.3（顶面 y = 22），z ∈ [-2.1, 2.75]
    for x in (-2.3, -0.95, 0.95, 2.3):
        m.ibeam((x, 21.75, zt), (x, 21.75, 2.75), 0.25, 0.5, S)
    # 轴座：每个天轮两块（x = 轮心 ± 0.32），坐在两根短横梁上。
    # 钢缆天轮和 HoistView.SheaveCenter 对齐：轮心 = (±1.5, 22.25, ±1.5 + 0.45)，轮半径 0.45（外缘 0.5），
    # 提升缆从轮子 -Z 一侧（z = ±1.5）竖直垂到平台角上。短横梁放在轮心前后 0.62 处，避开轮缘和垂下来的缆。
    # 稳绳天轮：(±1.75, 22.4, 0)，轴座顶面 22.4（稳绳从这里往下垂，轮子不画）。
    # 后面两根提升缆离开天轮以后从稳绳天轮旁边（x ≈ ±1.49、z -0.5…0）斜着穿下去，所以稳绳天轮只在外侧做一个
    # 轴座 + 悬臂托架（托架内端 x = ±1.65），不在 x ±1.1…1.6 里放东西。
    for sx in (-1, 1):
        for zc in (-1.05, 1.95):
            for dz in (-0.62, 0.62):
                z = zc + dz
                m.box((sx * 0.95, 21.62, z - 0.06), (sx * 2.3, 22.0, z + 0.06), S, skip=("px", "nx"))
            for dx in (-0.32, 0.32):
                x = sx * (1.5 + dx)
                m.box((x - 0.09, 22.0, zc - 0.68), (x + 0.09, 22.19, zc + 0.68), S)   # 轴座底梁，两头搭在短横梁上
                m.box((x - 0.13, 22.19, zc - 0.16), (x + 0.13, 22.31, zc + 0.16), S, skip=("ny",))  # 轴承座
        # 稳绳天轮：外侧短横梁（从外侧工字钢伸出来）+ 轴座 + 托架，稳绳挂点 (±1.75, 22.4, 0)
        for dz in (-0.3, 0.3):
            a, b = sorted((sx * 1.85, sx * 2.3))
            m.box((a, 21.62, dz - 0.06), (b, 22.0, dz + 0.06), S, skip=("px",) if sx > 0 else ("nx",))
        a, b = sorted((sx * 1.98, sx * 2.16))
        m.box((a, 22.0, -0.36), (b, 22.34, 0.36), S, skip=("ny",))
        a, b = sorted((sx * 1.65, sx * 2.2))
        m.box((a, 22.34, -0.1), (b, 22.46, 0.1), S, skip=())
    # ---- 甲板：悬臂顶上 z ∈ [-2.4, 2.4]（钢缆槽 x ∈ ±[1.08, 2.17] 不铺）+ 塔顶 z ∈ [4, 11]
    P = S
    def deck(x0, x1, z0, z1, y=22.0):
        m.box((x0, y, z0), (x1, y + 0.03, z1), P, skip=())
    deck(-0.83, 0.83, zt - 0.05, 2.75)
    for sx in (-1, 1):
        a, b = sorted((sx * 2.42, sx * 3.4))
        deck(a, b, zt - 0.05, 11.2)                       # 两侧走道一直通到塔顶
    deck(-2.42, 2.42, 4.0, 9.9)
    deck(-2.42, 1.9, 9.9, 11.2)                          # 爬梯出口（x 1.9–2.42, z 9.9–11.2）
    # 甲板栏杆
    R = "tex_paint_yellow"
    yd = 22.03
    railing(m, (-3.4, yd, zt - 0.03), (3.4, yd, zt - 0.03), 1.1, R, spacing=1.4)
    for sx in (-1, 1):
        railing(m, (sx * 3.4, yd, zt - 0.03), (sx * 3.4, yd, 11.2), 1.1, R, spacing=1.5, end_posts=(False, False))  # 角柱由前后两段出
    railing(m, (-3.4, yd, 11.2), (3.4, yd, 11.2), 1.1, R, spacing=1.4)
    for sx in (-1, 1):  # 钢缆槽两边的低护栏（0.5 m）
        railing(m, (sx * 1.0, yd, zt), (sx * 1.0, yd, 2.75), 0.5, R, spacing=1.6, toe=0, mid=False)
    # ---- 爬梯（带护笼）：x = 2.15，z = 10.55，从地面到塔顶出口
    ladder(m, (2.15, 0.0, 10.55), 22.03, 0.5, R, facing=(1, 0, 0), rung=0.35, rail=0.06, cage=True)
    m.box((1.9, 0.0, 10.25), (2.4, 0.06, 10.85), S, skip=("ny",))
    return m


# ====================================================================== winch_house
@asset("winch_house", "12 × 8 × 6，原点 = 正面墙底边中心，往 -Z 延伸 8 m；正面 y 2.2–3.0、x ±4.5 钢缆口；卷筒 (±1/±3, 1.3, -3)", "surface")
def winch_house():
    m = Mesh("winch_house")
    CR = "tex_corrugated_rust"
    BR = "tex_brick"
    AT = "tex_atlas_building"
    S = STEEL
    X = 6.0
    ZF, ZB = 0.0, -8.0
    PL = 1.0       # 砖勒脚高
    YE = 4.6       # 檐口高
    YR = 5.82      # 屋脊高（加雪后顶到 6.0）
    t_b = 0.38     # 砖墙厚
    t_c = 0.10     # 铁皮墙厚
    ins = 0.06     # 铁皮墙比砖勒脚往里收
    door = (-6.4, -5.4, 0.0, 2.0)   # 右侧墙（+X）上的门：z ∈ [-6.4, -5.4]
    # ---- 砖勒脚（四面），右墙门洞
    wall(m, "x", -X, X, 0, PL, ZF, ZF - t_b, mat=BR)
    wall(m, "x", -X, X, 0, PL, ZB, ZB + t_b, mat=BR)
    wall(m, "z", ZB + t_b, ZF - t_b, 0, PL, -X, -X + t_b, mat=BR, skip_edges=("a0", "a1"))
    wall(m, "z", ZB + t_b, ZF - t_b, 0, PL, X, X - t_b, holes=[door], mat=BR, skip_edges=("a0", "a1"))
    # 勒脚顶上的铁皮披水
    for (a, b) in (((-X - 0.03, PL, ZF - 0.2), (X + 0.03, PL + 0.03, ZF + 0.03)), ((-X - 0.03, PL, ZB - 0.03), (X + 0.03, PL + 0.03, ZB + 0.2))):
        m.box(a, b, S, skip=("ny",))
    for sx in (-1, 1):
        a, b = sorted((sx * (X + 0.03), sx * (X - 0.2)))
        if sx > 0:
            m.box((a, PL, door[1]), (b, PL + 0.03, ZF + 0.03), S, skip=("ny",))
            m.box((a, PL, ZB - 0.03), (b, PL + 0.03, door[0]), S, skip=("ny",))
        else:
            m.box((a, PL, ZB - 0.03), (b, PL + 0.03, ZF + 0.03), S, skip=("ny",))
    # ---- 铁皮墙
    zo_f, zo_b = ZF - ins, ZB + ins
    xo = X - ins
    slot = (-4.5, 4.5, 2.2, 3.0)
    wall(m, "x", -xo, xo, PL, YE, zo_f, zo_f - t_c, holes=[slot], mat=CR, reveal_mat=S)
    wall(m, "x", -xo, xo, PL, YE, zo_b, zo_b + t_c, mat=CR)
    hw = (-2.6, -1.8, 3.0, 3.8)     # 侧墙高窗（z 范围、y 范围）
    hw2 = (-6.2, -5.4, 3.0, 3.8)
    wall(m, "z", zo_b + t_c, zo_f - t_c, PL, YE, -xo, -xo + t_c, holes=[hw, hw2], mat=CR, reveal_mat=S, skip_edges=("a0", "a1"))
    wall(m, "z", zo_b + t_c, zo_f - t_c, PL, YE, xo, xo - t_c, holes=[(door[0], door[1], PL, 2.0), hw], mat=CR, reveal_mat=S, skip_edges=("a0", "a1"))
    for sx in (-1, 1):   # 墙角包边
        for zc in (zo_f, zo_b):
            m.box((sx * xo - 0.04, PL, zc - 0.04), (sx * xo + 0.04, YE, zc + 0.04), S, skip=("ny", "py"))
    # 山墙三角（铁皮）
    zr = (zo_f + zo_b) / 2
    for sx in (-1, 1):
        x_out = sx * xo
        x_in = sx * (xo - t_c)
        tri_o = [(x_out, YE, zo_f), (x_out, YE, zo_b), (x_out, YR - 0.05, zr)]
        tri_i = [(x_in, YE, zo_f), (x_in, YE, zo_b), (x_in, YR - 0.05, zr)]
        m.face(tri_o, CR, normal=(sx, 0, 0))
        m.face(tri_i, CR, normal=(-sx, 0, 0))
        m.quad_atlas((sx * (xo + 0.005), YE + 0.55, zr), (sx, 0, 0), 0.6, 0.6, AT, rect_uv(AT, "vent"))
    # 钢缆口：角钢包边 + 四个导向滚轮（x = -3, -1, 1, 3）
    m.box((-4.5, 2.2, zo_f - t_c - 0.02), (4.5, 2.24, zo_f + 0.04), S)
    m.box((-4.5, 2.96, zo_f - t_c - 0.02), (4.5, 3.0, zo_f + 0.04), S)
    for x in (-3, -1, 1, 3):
        m.cyl((x - 0.35, 2.28, zo_f - 0.05), (x + 0.35, 2.28, zo_f - 0.05), 0.07, 6, S)
        for dx in (-0.4, 0.4):
            m.box((x + dx - 0.03, 2.2, zo_f - 0.12), (x + dx + 0.03, 2.36, zo_f + 0.02), S, skip=("ny",))
    # 门（贴图）+ 门框 + 门上雨棚
    xd = X + 0.005
    m.quad_atlas((xd - t_b - 0.02, 1.0, (door[0] + door[1]) / 2), (1, 0, 0), 1.0, 2.0, AT, rect_uv(AT, "door_metal"))
    m.quad_atlas((xd - t_b - 0.04, 1.0, (door[0] + door[1]) / 2), (-1, 0, 0), 1.0, 2.0, AT, rect_uv(AT, "door_metal"))
    m.box((X - 0.02, 2.0, door[0] - 0.1), (X + 0.06, 2.08, door[1] + 0.1), S, skip=())
    m.box((X, 2.35, door[0] - 0.35), (X + 0.55, 2.4, door[1] + 0.35), S, skip=())
    m.box((X + 0.02, 2.4, door[0] - 0.33), (X + 0.53, 2.48, door[1] + 0.33), "tex_snow", skip=("ny",))
    m.box((X - 0.1, -0.02, door[0] - 0.2), (X + 0.7, 0.15, door[1] + 0.2), BR, skip=("ny",))   # 台阶
    # 高窗：玻璃（图集）
    for (z0, z1, y0, y1), sx in ((hw, -1), (hw2, -1), (hw, 1)):
        x = sx * (xo - t_c + 0.01)
        m.quad_atlas((x, (y0 + y1) / 2, (z0 + z1) / 2), (sx, 0, 0), z1 - z0, y1 - y0, AT, rect_uv(AT, "win_small"))
        m.quad_atlas((x - sx * 0.01, (y0 + y1) / 2, (z0 + z1) / 2), (-sx, 0, 0), z1 - z0, y1 - y0, AT, rect_uv(AT, "win_small"))
    # ---- 屋顶（瓦楞铁皮 + 雪），前后挑檐 0.3
    gable_roof(m, -X - 0.05, X + 0.05, zo_f, zo_b, YE, YR, 0.3, CR, snow=0.14, gable_overhang=0.0)
    # 天沟 + 雨水管（前檐两端）
    slope = (YR - YE) / ((zo_f - zo_b) / 2)
    ye = YE - slope * 0.3
    m.box((-X, ye - 0.16, zo_f + 0.3), (X, ye - 0.04, zo_f + 0.42), S, skip=())
    for sx in (-1, 1):
        downpipe(m, sx * (X - 0.25), zo_f + 0.36, 0.0, ye - 0.16, S, out=(0, 0, 1), funnel=False)
    # ---- 室内：地面、卷筒、轴承墩、电机
    m.box((-X + t_b, -0.05, ZB + t_b), (X - t_b, 0.0, ZF - t_b), S, skip=("ny",))
    for x in (-3, -1, 1, 3):
        c0 = V(x - 0.6, 1.3, -3.0); c1 = V(x + 0.6, 1.3, -3.0)
        m.cyl(c0, c1, 0.6, 12, S, caps=(False, False))
        for cx, sgn in ((x - 0.6, -1), (x + 0.6, 1)):     # 法兰
            m.cyl((cx - 0.025, 1.3, -3.0), (cx + 0.025, 1.3, -3.0), 0.72, 12, S, smooth=False)
        m.cyl((x - 0.8, 1.3, -3.0), (x + 0.8, 1.3, -3.0), 0.08, 6, S, caps=(True, True))   # 轴
        # 电机 + 减速箱（卷筒后面）
        m.box((x - 0.35, 0.0, -5.0), (x + 0.35, 0.9, -4.2), S, skip=("ny",))
        m.cyl((x, 0.6, -5.0), (x, 0.6, -6.2), 0.32, 8, S)
        m.box((x - 0.25, 0.0, -6.0), (x + 0.25, 0.25, -5.2), S, skip=("ny",))
        m.beam((x, 0.6, -4.2), (x + 0.55, 1.3, -3.0), 0.1, 0.1, S)  # 传动轴（示意）
    for x in (-4.0, -2.0, 0.0, 2.0, 4.0):     # 轴承墩（砖）+ 轴承座
        m.box((x - 0.15, 0.0, -3.4), (x + 0.15, 1.15, -2.6), BR, skip=("ny",))
        m.box((x - 0.18, 1.15, -3.22), (x + 0.18, 1.42, -2.78), S, skip=("ny",))
    # 后墙上的配电柜
    m.box((-1.0, 0.0, ZB + t_b), (1.0, 1.9, ZB + t_b + 0.45), S, skip=("ny", "nz"))
    return m
