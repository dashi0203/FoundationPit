"""小镇：配给站、收购车、赫鲁晓夫楼、锅炉房、玩家小屋、标语牌、路灯、电线杆、公交站、栅栏、雪堆。"""
import math

from fpmesh import Mesh, V
from parts import downpipe, gable_roof, railing, snow_slab, wall, window_box
from registry import asset
from texdefs import rect_uv, sub_uv

AT = "tex_atlas_building"
SN = "tex_snow"
ST = "tex_steel_dark"
CO = "tex_concrete_old"
BR = "tex_brick"
PL = "tex_plaster"


def A(key):
    return rect_uv(AT, key)


def flat_roof(m, x0, x1, z0, z1, y, parapet=0.35, t=0.25, mat=CO, snow=0.15):
    """平屋顶：女儿墙一圈 + 屋面 + 积雪。"""
    m.box((x0, y, z0), (x1, y + parapet, z0 + t), mat, skip=("ny",))
    m.box((x0, y, z1 - t), (x1, y + parapet, z1), mat, skip=("ny",))
    m.box((x0, y, z0 + t), (x0 + t, y + parapet, z1 - t), mat, skip=("ny", "pz", "nz"))
    m.box((x1 - t, y, z0 + t), (x1, y + parapet, z1 - t), mat, skip=("ny", "pz", "nz"))
    m.face([(x0 + t, y, z0 + t), (x1 - t, y, z0 + t), (x1 - t, y, z1 - t), (x0 + t, y, z1 - t)], mat, normal=(0, 1, 0))
    if snow:
        snow_slab(m, (x0 + t, y, z0 + t), (x1 - t, y + snow, z1 - t))
        for (a, b) in (((x0, y + parapet, z0), (x1, y + parapet + 0.06, z0 + t)), ((x0, y + parapet, z1 - t), (x1, y + parapet + 0.06, z1)),
                       ((x0, y + parapet, z0 + t), (x0 + t, y + parapet + 0.06, z1 - t)), ((x1 - t, y + parapet, z0 + t), (x1, y + parapet + 0.06, z1 - t))):
            m.box(a, b, SN, skip=("ny",))


# ====================================================================== ration_station
@asset("ration_station", "8 × 6 × 4；正面出货窗口 1.2 × 0.8，窗台 1.05 m，外面 0.4 m 台面；ПУНКТ ВЫДАЧИ", "town")
def ration_station():
    m = Mesh("ration_station")
    X, Z, H = 4.0, 3.0, 3.6
    hatch = (-0.6, 0.6, 1.05, 1.85)
    # 墙身：抹灰，前墙开出货窗口；勒脚混凝土 0.6 m
    wall(m, "x", -X, X, 0.6, H, Z, Z - 0.3, holes=[hatch], mat=PL, reveal_mat=CO, skip_faces=("in",), skip_edges=("y0", "y1"))
    m.box((-X, 0.6, -Z), (X, H, Z - 0.3), PL, skip=("pz", "ny", "py"))
    m.box((-X - 0.06, 0.0, -Z - 0.06), (X + 0.06, 0.6, Z + 0.06), CO, skip=("ny",))
    m.quad_atlas((0, 1.45, Z - 0.22), (0, 0, 1), 1.2, 0.8, AT, A("hatch_lit"))
    # 窗外 0.4 m 深的台面（混凝土板 + 两个铁托架）+ 铁皮窗框 + 可以推上去的卷帘盒
    m.box((-0.9, 0.99, Z), (0.9, 1.05, Z + 0.4), ST, skip=())
    for x in (-0.7, 0.7):
        m.beam((x, 0.99, Z + 0.35), (x, 0.7, Z + 0.02), 0.04, 0.04, ST)
    m.box((-0.66, 1.845, Z - 0.02), (0.66, 1.92, Z + 0.06), ST)
    for x in (-0.65, 0.59):   # 铁皮窗框比洞口往里收 1 cm，不和洞口侧面共面
        m.box((x, 1.05, Z - 0.02), (x + 0.06, 1.85, Z + 0.04), ST)
    m.box((-0.75, 1.92, Z), (0.75, 2.1, Z + 0.2), ST)
    m.box((-0.85, 1.05, Z + 0.2), (0.85, 1.08, Z + 0.4), SN, skip=("ny",))
    # 牌子 ПУНКТ ВЫДАЧИ（2.6 x 0.65），挂在窗口上方
    m.box((-1.35, 2.3, Z), (1.35, 3.0, Z + 0.06), ST)
    m.quad_atlas((0, 2.65, Z + 0.063), (0, 0, 1), 2.6, 0.65, AT, A("sign_punkt"))   # 离底板 3 mm，远处不闪
    m.box((-1.35, 3.0, Z), (1.35, 3.06, Z + 0.07), SN, skip=("ny",))
    # 侧面：铁门（-X）+ 钉板窗（+X）+ 后墙两扇窗
    m.quad_atlas((-X - 0.005, 1.6, -1.2), (-1, 0, 0), 1.0, 2.0, AT, A("door_metal"))
    m.box((-X - 0.08, 0.0, -1.9), (-X, 0.6, -0.5), CO, skip=("ny",))
    m.box((-X - 0.5, 2.7, -1.9), (-X, 2.76, -0.5), ST)   # 门上雨棚
    m.box((-X - 0.48, 2.76, -1.88), (-X, 2.84, -0.52), SN, skip=("ny",))
    m.box((-X - 0.5, 0.0, -1.8), (-X - 0.08, 0.15, -0.6), CO, skip=("ny",))   # 台阶
    window_box(m, (X, 1.9, 0.5), (1, 0, 0), 1.2, 1.5, PL, AT, A("win_boarded"), depth=0.12)
    for x in (-2.0, 2.0):
        window_box(m, (x, 1.9, -Z), (0, 0, -1), 1.2, 1.5, PL, AT, A("win_frost"), depth=0.12)
    # 檐口线脚 + 平屋顶
    m.box((-X - 0.1, H - 0.2, -Z - 0.1), (X + 0.1, H, Z + 0.1), CO, skip=("py",))   # 顶面就是屋面，不重复
    flat_roof(m, -X - 0.1, X + 0.1, -Z - 0.1, Z + 0.1, H, parapet=0.25, t=0.2)
    downpipe(m, X - 0.25, Z + 0.15, 0.0, H - 0.2, ST, out=(0, 0, 1))
    # 屋顶通风管
    m.cyl((1.5, H, -1.0), (1.5, H + 0.7, -1.0), 0.12, 6, ST)
    m.cyl((1.5, H + 0.7, -1.0), (1.5, H + 0.78, -1.0), 0.2, 6, ST, r1=0.05)
    return m


# ====================================================================== capital_truck
TR = "tex_truck"


def T(key):
    return rect_uv(TR, key)


def tbox(m, lo, hi, faces=None, default="paint", skip=()):
    """卡车用的盒子：每个面都映射到 tex_truck 图集里的一块。"""
    faces = faces or {}
    atlas = {k: (TR, T(faces.get(k, default))) for k in ("px", "nx", "py", "ny", "pz", "nz")}
    m.box(lo, hi, TR, atlas=atlas, skip=skip)


@asset("capital_truck", "2.5 × 7.5 × 3.4；车头 +Z；后门打开；后厢地板 1.2 m，后厢 z ∈ [-3.75, -0.5]", "town", view=(0.8, 0.5, -1.0))
def capital_truck():
    m = Mesh("capital_truck")
    # 底盘大梁
    for x in (-0.45, 0.45):
        tbox(m, (x - 0.08, 0.6, -3.6), (x + 0.08, 0.85, 3.5), default="black")
    # ---- 后厢：z ∈ [-3.75, -0.5]，地板面 1.2，顶 3.4，宽 2.5（x ±1.25）
    z0, z1 = -3.75, -0.5
    y0, y1 = 1.2, 3.4
    t = 0.05
    tbox(m, (-1.25, 1.0, z0), (1.25, y0, z1), {"py": "floor", "pz": "black", "nz": "black"}, default="black")
    # 注意：相邻的盒子不要有重叠的共面面（Unity 里会闪）：侧壁顶到顶板下面，门框、门楣比车厢外皮凸出 1 cm。
    for sx in (-1, 1):   # 侧壁（外：白底彩条；内：胶合板）
        a, b = sorted((sx * 1.25, sx * (1.25 - t)))
        tbox(m, (a, y0, z0 + 0.01), (b, y1 - t, z1), {"px" if sx > 0 else "nx": "box_side", "nx" if sx > 0 else "px": "box_back_in"}, default="chrome")
    tbox(m, (-1.25, y1 - t, z0 + 0.08), (1.25, y1, z1), {"ny": "box_back_in", "py": "paint"}, default="chrome")
    tbox(m, (-1.25 + t, y0, z1 - t), (1.25 - t, y1 - t, z1), {"nz": "box_back_in", "pz": "box_front"}, default="chrome")
    # 门框（铝）、尾灯、保险杠、车牌
    tbox(m, (-1.26, y0, z0 - 0.01), (-1.15, y1 - 0.12, z0 + 0.08), default="chrome")
    tbox(m, (1.15, y0, z0 - 0.01), (1.26, y1 - 0.12, z0 + 0.08), default="chrome")
    tbox(m, (-1.26, y1 - 0.12, z0 - 0.01), (1.26, y1 + 0.01, z0 + 0.08), default="chrome")
    tbox(m, (-1.2, 0.75, z0 - 0.05), (1.2, 0.95, z0 + 0.1), default="black")
    for sx in (-1, 1):
        m.quad_atlas((sx * 0.95, 0.85, z0 - 0.051), (0, 0, -1), 0.3, 0.14, TR, T("taillight"))
    m.quad_atlas((0, 0.85, z0 - 0.051), (0, 0, -1), 0.5, 0.12, TR, T("plate"))
    # 后门：两扇，打开约 260°，贴在车厢两侧
    for sx in (-1, 1):
        x = sx * 1.3
        a, b = sorted((x - 0.03, x + 0.03))
        tbox(m, (a, y0 + 0.05, z0 + 0.05), (b, y1 - 0.05, z0 + 1.25), {"px" if sx > 0 else "nx": "box_back_in", "nx" if sx > 0 else "px": "chrome"}, default="chrome")
        for y in (y0 + 0.4, y1 - 0.4):
            tbox(m, (min(sx * 1.25, x), y - 0.04, z0 - 0.02), (max(sx * 1.25, x), y + 0.04, z0 + 0.1), default="chrome")
    # ---- 驾驶室 z ∈ [-0.3, 1.9]，车头（发动机舱）z ∈ [1.9, 3.55]
    cz0, cz1 = -0.3, 1.9
    tbox(m, (-1.15, 1.0, cz0), (1.15, 2.0, cz1), {"px": "cab_side", "nx": "cab_side"}, default="paint")
    # 上半截：前挡风玻璃斜面
    ytop = 2.95
    pts_side = [(cz0, 2.0), (cz1, 2.0), (cz1 - 0.55, ytop), (cz0, ytop)]
    for sx in (-1, 1):
        x = sx * 1.12
        rect = sub_uv(T("cab_side"), 0.08, 0.6, 0.95, 0.98)
        m.face([(x, 2.0, cz0), (x, 2.0, cz1), (x, ytop, cz1 - 0.55), (x, ytop, cz0)], TR,
               uvs=[(rect[0] if sx < 0 else rect[2], rect[1]), (rect[2] if sx < 0 else rect[0], rect[1]),
                    (rect[2] if sx < 0 else rect[0], rect[3]), (rect[0] if sx < 0 else rect[2], rect[3])], normal=(sx, 0, 0))
    ws = T("windshield")
    m.face([(-1.12, 2.0, cz1), (1.12, 2.0, cz1), (1.12, ytop, cz1 - 0.55), (-1.12, ytop, cz1 - 0.55)], TR,
           uvs=[(ws[2], ws[1]), (ws[0], ws[1]), (ws[0], ws[3]), (ws[2], ws[3])], normal=(0, 0.5, 1))
    pr = T("paint")
    m.face([(-1.12, ytop, cz0), (1.12, ytop, cz0), (1.12, ytop, cz1 - 0.55), (-1.12, ytop, cz1 - 0.55)], TR,
           uvs=[(pr[0], pr[1]), (pr[2], pr[1]), (pr[2], pr[3]), (pr[0], pr[3])], normal=(0, 1, 0))
    m.face([(-1.12, 2.0, cz0), (1.12, 2.0, cz0), (1.12, ytop, cz0), (-1.12, ytop, cz0)], TR,
           uvs=[(pr[0], pr[1]), (pr[2], pr[1]), (pr[2], pr[3]), (pr[0], pr[3])], normal=(0, 0, -1))
    tbox(m, (-1.0, ytop, cz0 + 0.1), (1.0, ytop + 0.12, cz1 - 0.9), default="paint")   # 导流罩
    # 发动机舱 + 格栅 + 保险杠
    tbox(m, (-1.1, 0.9, cz1), (1.1, 1.85, 3.55), {"pz": "cab_front"}, default="paint")
    tbox(m, (-1.2, 0.55, 3.5), (1.2, 0.85, 3.75), {"pz": "black"}, default="black")
    # 后视镜
    for sx in (-1, 1):
        tbox(m, (min(sx * 1.15, sx * 1.24), 2.25, 1.62), (max(sx * 1.15, sx * 1.24), 2.29, 1.68), default="chrome")
        tbox(m, (sx * 1.245 - 0.005, 1.95, 1.55), (sx * 1.245 + 0.005, 2.45, 1.7), default="black")
    # 踏板、油箱
    for sx in (-1, 1):
        tbox(m, (min(sx * 1.15, sx * 1.22), 0.55, 0.2), (max(sx * 1.15, sx * 1.22), 0.6, 1.4), default="chrome")
    m.cyl((0.7, 0.8, -0.4), (1.1, 0.8, -0.4), 0.25, 8, TR, caps=(False, True), cap_mat=TR, cap_rect=T("chrome"), tile=10.0)
    _remap_last(m, 9, T("chrome"), skip_last=1)
    # ---- 车轮：前轴 z = 2.6（单胎），后轴 z = -2.4（双胎）
    for z, dual in ((2.6, False), (-2.4, True)):
        for sx in (-1, 1):
            xs = [sx * 1.0] if not dual else [sx * 0.82, sx * 1.1]
            for x in xs:
                # 十边形轮胎：平边朝下、正好落地（轮心高 0.5·cos 18° ≈ 0.476）
                yc = 0.5 * math.cos(math.pi / 10)
                a = V(x - 0.14 * sx, yc, z); b = V(x + 0.14 * sx, yc, z)
                m.cyl(a, b, 0.5, 10, TR, caps=(False, True), cap_mat=TR, cap_rect=T("hub" if x == xs[-1] else "tire"), smooth=True, tile=10.0)
                _remap_last(m, 11, T("black"), skip_last=1)
        tbox(m, (-0.9, 0.42, z - 0.06), (0.9, 0.58, z + 0.06), default="black")   # 轴
    # 挡泥板
    tbox(m, (-1.29, 0.99, -2.95), (1.29, 1.04, -1.85), default="black")
    return m


def _remap_last(m, n, rect, skip_last=0):
    """把最后 n 个面（除了最后 skip_last 个）的 UV 压进图集里一块纯色区域。"""
    u0, v0, u1, v1 = rect
    cu, cv = (u0 + u1) / 2, (v0 + v1) / 2
    end = len(m.faces) - skip_last
    for i in range(len(m.faces) - n, end):
        pts, uvs, mat, sm = m.faces[i]
        m.faces[i] = (pts, [(cu + (u1 - u0) * 0.3 * (k % 2), cv + (v1 - v0) * 0.3 * (k // 2 % 2)) for k in range(len(pts))], mat, sm)


# ====================================================================== apartment_block
@asset("apartment_block", "40 × 12 × 15，五层赫鲁晓夫楼（背景），窗户靠贴图", "town", view=(0.6, 0.35, 1.0))
def apartment_block():
    m = Mesh("apartment_block")
    F = "tex_facade_panel"
    X, Z = 20.0, 6.0
    y0, y1 = 0.8, 14.8
    # 立面：u = x / 13.333，v = (y - 0.8) / 11.2（图集 4 开间 x 4 层，循环）
    for sz in (1, -1):
        z = sz * Z
        pts = [(-X, y0, z), (X, y0, z), (X, y1, z), (-X, y1, z)]
        uv = []
        for (x, y, _) in pts:
            u = (-x if sz > 0 else x) / 13.3333
            uv.append((u, (y - y0) / 11.2))
        m.face(pts, F, uvs=uv, normal=(0, 0, sz))
    for sx in (1, -1):   # 山墙：素墙
        x = sx * X
        m.face([(x, y0, -Z), (x, y0, Z), (x, y1, Z), (x, y1, -Z)], PL, normal=(sx, 0, 0), tile=4.0)
    m.box((-X - 0.05, 0.0, -Z - 0.05), (X + 0.05, y0, Z + 0.05), CO, skip=("ny",), tile=3.0)
    # 屋顶：女儿墙 + 雪
    flat_roof(m, -X - 0.1, X + 0.1, -Z - 0.1, Z + 0.1, y1, parapet=0.2, t=0.25, snow=0.2)
    # 四个单元门：门 + 雨棚（带雪）+ 台阶
    for x in (-15.0, -5.0, 5.0, 15.0):
        m.quad_atlas((x, 1.0 + 0.8, Z + 0.01), (0, 0, 1), 1.1, 2.0, AT, A("door_wood"))
        m.box((x - 1.0, 2.9, Z), (x + 1.0, 3.05, Z + 1.2), CO, tile=3.0)
        m.box((x - 0.95, 3.05, Z + 0.05), (x + 0.95, 3.2, Z + 1.15), SN, skip=("ny",))
        m.box((x - 1.0, 0.0, Z), (x + 1.0, 0.8, Z + 1.2), CO, skip=("ny",), tile=3.0)
        m.box((x - 0.9, 0.8, Z + 0.1), (x + 0.9, 0.86, Z + 1.1), SN, skip=("ny",))
    # 屋顶上的电视天线、排气小屋
    m.box((-1.5, y1, -1.0), (1.5, y1 + 1.6, 1.0), CO, skip=("ny",), tile=3.0)
    m.box((-1.6, y1 + 1.6, -1.1), (1.6, y1 + 1.75, 1.1), SN, skip=("ny",))
    for x in (-12, 9):
        m.cyl((x, y1, 2), (x, y1 + 2.5, 2), 0.03, 4, ST)
        m.beam((x - 0.8, y1 + 2.3, 2), (x + 0.8, y1 + 2.3, 2), 0.03, 0.03, ST)
        m.beam((x - 0.5, y1 + 2.0, 2), (x + 0.5, y1 + 2.0, 2), 0.03, 0.03, ST)
    return m


# ====================================================================== boiler_house
@asset("boiler_house", "10 × 8 × 6 砖砌锅炉房 + 25 m 砖烟囱", "town", view=(0.8, 0.45, 1.0))
def boiler_house():
    m = Mesh("boiler_house")
    X, Z, H = 5.0, 4.0, 5.0
    door = (-1.25, 1.25, 0.0, 2.5)
    wall(m, "x", -X, X, 0.0, H, Z, Z - 0.4, holes=[door], mat=BR, reveal_mat=BR, skip_faces=("in",), skip_edges=("y0", "y1"))
    m.box((-X, 0.0, -Z), (X, H, Z - 0.4), BR, skip=("pz", "ny", "py"))
    m.quad_atlas((0, 1.25, Z - 0.3), (0, 0, 1), 2.5, 2.5, AT, A("door_big"))
    m.box((-1.45, 2.5, Z), (1.45, 2.8, Z + 0.12), CO)          # 门楣（混凝土过梁）
    m.box((-1.45, 2.8, Z), (1.45, 2.86, Z + 0.12), SN, skip=("ny",))
    for x in (-3.4, 3.4):
        window_box(m, (x, 2.6, Z), (0, 0, 1), 1.2, 1.5, BR, AT, A("win_frost"), depth=0.15, sill_mat=CO)
    for z in (-2.0, 1.0):
        for sx in (-1, 1):
            window_box(m, (sx * X, 2.6, z), (sx, 0, 0), 1.2, 1.5, BR, AT, A("win_frost" if z > 0 else "win_dark"), depth=0.15, sill_mat=CO)
    # 勒脚、檐口砖线脚
    m.box((-X - 0.11, H - 0.25, -Z - 0.12), (X + 0.11, H, Z + 0.12), BR)   # 两端比屋面端头缩 1 cm
    # 人字屋顶（瓦楞铁 + 雪），屋脊沿 x
    gable_roof(m, -X - 0.12, X + 0.12, Z + 0.12, -Z - 0.12, H, 5.85, 0.3, "tex_roof_tin", snow=0.15)
    for sx in (-1, 1):   # 山墙三角（砖）
        x = sx * (X + 0.11)   # 比屋面端头往里 1 cm，不和铁皮屋面的端面共面
        m.face([(x, H, Z + 0.12), (x, H, -Z - 0.12), (x, 5.8, 0)], BR, normal=(sx, 0, 0))
    # 烟囱：在房子后部，圆锥形砖砌，底径 2.0、顶径 1.2，高 25 m；钢箍、避雷针、爬梯
    cx, cz = 2.5, -2.2
    m.box((cx - 1.1, 0.0, cz - 1.1), (cx + 1.1, 6.2, cz + 1.1), BR, skip=("ny",))
    m.cyl((cx, 6.2, cz), (cx, 25.0, cz), 0.95, 10, BR, r1=0.6, caps=(False, False), tile=1.5)
    m.ring((cx, 24.85, cz), (0, 1, 0), 0.68, 0.45, 0.3, 10, BR, tile=1.5)
    m.cyl((cx, 24.8, cz), (cx, 24.81, cz), 0.46, 10, "tex_atlas_props", caps=(False, True), cap_rect=rect_uv("tex_atlas_props", "dirt_black"))
    for y in range(8, 25, 3):
        r = 0.95 + (0.6 - 0.95) * (y - 6.2) / (25 - 6.2)
        m.ring((cx, y, cz), (0, 1, 0), r + 0.04, r - 0.02, 0.1, 10, ST, smooth=True)
    # 烟道（从屋顶接到烟囱）
    m.box((cx - 0.4, 5.0, cz + 0.9), (cx + 0.4, 5.8, cz + 2.0), BR, skip=("ny",))
    # 煤堆（门前侧）+ 锅炉房的铁皮小棚
    m.revolve((-3.6, 0, Z + 1.6), (0, 1, 0), [(1.4, 0.0), (1.1, 0.4), (0.5, 0.85), (0.0, 1.0)], 7, "tex_atlas_props", smooth=False)
    _flat_uv(m, 7 * 3, rect_uv("tex_atlas_props", "dirt_black"))
    downpipe(m, -X + 0.2, Z + 0.4, 0.0, H, ST, out=(0, 0, 1))
    return m


def _flat_uv(m, n, rect):
    u0, v0, u1, v1 = rect
    for i in range(len(m.faces) - n, len(m.faces)):
        pts, uvs, mat, sm = m.faces[i]
        m.faces[i] = (pts, [(u0 + (u1 - u0) * (0.2 + 0.6 * (k % 2)), v0 + (v1 - v0) * (0.2 + 0.6 * (k // 2 % 2))) for k in range(len(pts))], mat, sm)


# ====================================================================== player_house
@asset("player_house", "6 × 5 × 4.5 木屋 + 砖勒脚，坡屋顶积雪", "town")
def player_house():
    m = Mesh("player_house")
    WD = "tex_wood_planks"
    X, Z = 2.85, 2.25      # 墙体 5.7 × 4.5；加上挑檐 / 台阶 / 柴垛，总尺寸控制在规格 6 × 5 × 4.5 的 10% 以内
    PLH = 0.6
    YE = 2.9
    YR = 4.3
    door = (0.6, 1.5, PLH, 2.6)
    # 砖勒脚
    m.box((-X - 0.08, 0.0, -Z - 0.08), (X + 0.08, PLH, Z + 0.08), BR, skip=("ny",))
    # 木墙（外表面），前墙有门、两扇窗；侧墙一扇窗
    w1 = (-1.8, -0.6, 1.2, 2.4)
    wall(m, "x", -X, X, PLH, YE, Z, Z - 0.15, holes=[door, w1], mat=WD, reveal_mat=WD, skip_faces=("in",), skip_edges=("a0", "a1", "y0", "y1"))
    wall(m, "x", -X, X, PLH, YE, -Z, -Z + 0.15, holes=[(-0.6, 0.6, 1.2, 2.4)], mat=WD, skip_faces=("in",), skip_edges=("a0", "a1", "y0", "y1"))
    # 侧墙的端面会和前后墙外皮共面（转角由前后墙盖住），所以不出端面
    wall(m, "z", -Z, Z, PLH, YE, X, X - 0.15, holes=[(-0.6, 0.6, 1.2, 2.4)], mat=WD, skip_faces=("in",), skip_edges=("a0", "a1", "y0", "y1"))
    wall(m, "z", -Z, Z, PLH, YE, -X, -X + 0.15, mat=WD, skip_faces=("in",), skip_edges=("a0", "a1", "y0", "y1"))
    # 墙角立板
    for sx in (-1, 1):
        for sz in (-1, 1):
            xa, xb = sorted((sx * (X - 0.06), sx * (X + 0.05)))
            za, zb = sorted((sz * (Z - 0.06), sz * (Z + 0.05)))
            m.box((xa, PLH, za), (xb, YE, zb), "tex_wood_old", skip=("ny", "py"))
    # 窗（带窗套和窗台雪）、门
    for (c, n) in (((-1.2, 1.8, Z - 0.12), (0, 0, 1)), ((0.0, 1.8, -Z + 0.12), (0, 0, -1)), ((X - 0.12, 1.8, 0.0), (1, 0, 0))):
        m.quad_atlas(c, n, 1.2, 1.2, AT, sub_uv(A("win_lit"), 0, 0.1, 1, 1))
        cc = V(c) + V(n) * 0.12
        nn = V(n)
        r = nn.cross(V(0, 1, 0))
        for off, w, h in ((V(0, 0.65, 0), 1.45, 0.12), (V(0, -0.65, 0), 1.45, 0.1)):
            p = cc + off
            m.obox(p + nn * 0.03, r, V(0, 1, 0), nn, w / 2, h / 2, 0.03, "tex_wood_old")
        for s in (-1, 1):
            p = cc + r * (s * 0.66)
            m.obox(p + nn * 0.03, r, V(0, 1, 0), nn, 0.06, 0.6, 0.03, "tex_wood_old")
        m.obox(cc + V(0, -0.69, 0) + nn * 0.05, r, V(0, 1, 0), nn, 0.7, 0.03, 0.06, SN)
    m.quad_atlas((1.05, 1.6, Z - 0.13), (0, 0, 1), 0.9, 2.0, AT, sub_uv(A("door_wood"), 0.05, 0, 0.95, 1))
    # 门廊：台阶 + 雨棚
    m.box((0.4, 0.0, Z + 0.08), (1.7, 0.4, Z + 0.6), "tex_wood_old", skip=("ny",))
    m.box((0.45, 0.4, Z + 0.1), (1.65, 0.45, Z + 0.56), SN, skip=("ny",))
    m.box((0.3, 2.75, Z), (1.8, 2.8, Z + 0.55), "tex_wood_old")
    m.box((0.33, 2.8, Z + 0.02), (1.77, 2.9, Z + 0.53), SN, skip=("ny",))
    # 人字屋顶（屋脊沿 x）+ 山墙
    gable_roof(m, -X - 0.25, X + 0.25, Z, -Z, YE, YR, 0.3, "tex_roof_tin", snow=0.18)
    for sx in (-1, 1):
        x = sx * X
        m.face([(x, YE, Z), (x, YE, -Z), (x, YR - 0.05, 0)], WD, normal=(sx, 0, 0))
        m.quad_atlas((x + sx * 0.005, 3.5, 0), (sx, 0, 0), 0.4, 0.4, AT, A("vent"))
    # 砖烟囱
    m.box((-1.6, 3.2, -1.2), (-1.0, 4.36, -0.6), BR, skip=("ny",))
    m.box((-1.65, 4.36, -1.25), (-0.95, 4.44, -0.55), CO)
    m.box((-1.62, 4.44, -1.22), (-0.98, 4.5, -0.58), SN, skip=("ny",))
    # 柴垛（侧墙）
    for i in range(3):
        for j in range(4 - i):
            y = 0.12 + i * 0.22
            z = -1.6 + j * 0.24 + i * 0.12
            m.cyl((-X - 0.6, y, z), (-X - 0.1, y, z), 0.11, 5, "tex_wood_old", smooth=False)
    return m


# ====================================================================== slogan_board
@asset("slogan_board", "牌面 12 × 0.3 × 4，立在 3 m 高的支架上（总高 7 m）", "town", view=(0.5, 0.25, 1.0))
def slogan_board():
    m = Mesh("slogan_board")
    SB = "tex_slogan_board"
    W, Hb, yb = 6.0, 4.0, 3.0
    # 牌面（正面 +Z 贴标语；背面铁皮）+ 边框
    m.quad_atlas((0, yb + Hb / 2, 0.15), (0, 0, 1), 2 * W, Hb, SB, (0.002, 0.006, 0.998, 0.994))
    m.box((-W, yb, -0.05), (W, yb + Hb, 0.14), ST, skip=("pz",))
    for (a, b) in (((-W - 0.08, yb - 0.08, 0.0), (W + 0.08, yb, 0.2)), ((-W - 0.08, yb + Hb, 0.0), (W + 0.08, yb + Hb + 0.08, 0.2)),
                   ((-W - 0.08, yb, 0.0), (-W, yb + Hb, 0.2)), ((W, yb, 0.0), (W + 0.08, yb + Hb, 0.2))):
        m.box(a, b, ST)
    m.box((-W - 0.06, yb + Hb + 0.08, -0.05), (W + 0.06, yb + Hb + 0.2, 0.2), SN, skip=("ny",))   # 顶上积雪
    for y in (yb + 0.8, yb + 2.0, yb + 3.2):
        m.box((-W, y - 0.05, -0.15), (W, y + 0.05, -0.05), ST)
    # 三组格构支腿（两根立柱 + 斜撑），底部混凝土墩
    for x in (-4.5, 0.0, 4.5):
        for z in (-0.12, 0.12):
            m.box((x - 0.06, 0.0, z - 0.06 - 0.05), (x + 0.06, yb + Hb * 0.5, z + 0.06 - 0.05), ST, skip=("ny",))
        for y0 in (0.0, 1.0, 2.0):
            m.beam((x, y0 + 0.05, -0.17), (x, y0 + 1.0, 0.07), 0.04, 0.04, ST)
        m.box((x - 0.35, -0.2, -0.45), (x + 0.35, 0.25, 0.3), CO, skip=("ny",))
        m.box((x - 0.33, 0.25, -0.43), (x + 0.33, 0.33, 0.28), SN, skip=("ny",))
        m.beam((x, 0.25, -1.2), (x, 2.2, -0.12), 0.08, 0.08, ST)     # 后撑
        m.box((x - 0.2, -0.1, -1.4), (x + 0.2, 0.12, -1.0), CO, skip=("ny",))
    return m


# ====================================================================== lamp_post
@asset("lamp_post", "高 6，苏式弯臂路灯", "town")
def lamp_post():
    m = Mesh("lamp_post")
    # 锥形混凝土杆（八角）
    m.cyl((0, 0, 0), (0, 5.4, 0), 0.13, 8, CO, r1=0.08, caps=(False, True), smooth=False, tile=1.0)
    m.cyl((0, 0, 0), (0, 0.5, 0), 0.17, 8, CO, caps=(False, True), smooth=False, tile=1.0)
    # 弯臂：钢管从杆顶往 +Z 弯出去 1.6 m
    pts = [V(0, 5.2, 0), V(0, 5.75, 0.15), V(0, 5.95, 0.6), V(0, 5.95, 1.2), V(0, 5.85, 1.6)]
    for a, b in zip(pts[:-1], pts[1:]):
        m.cyl(a, b, 0.035, 6, ST, caps=(False, False))
    m.beam((0, 5.0, 0.05), (0, 5.7, 0.6), 0.03, 0.03, ST)   # 拉杆
    # 灯头：扁平的"眼镜蛇"灯罩 + 下面的玻璃罩
    c = V(0, 5.8, 1.75)
    m.revolve(c, (0, 1, 0), [(0.0, -0.02), (0.28, 0.0), (0.24, 0.12), (0.1, 0.2), (0.0, 0.21)], 8, ST, smooth=False)
    m.revolve(c, (0, 1, 0), [(0.0, -0.16), (0.18, -0.12), (0.22, 0.0)], 8, "tex_atlas_props", smooth=True)
    _flat_uv(m, 16, rect_uv("tex_atlas_props", "lamp_glass"))
    m.revolve(c + V(0, 0.2, 0), (0, 1, 0), [(0.24, 0.0), (0.1, 0.05), (0.0, 0.06)], 8, SN, smooth=False)
    # 检修门、杆上的雪
    m.box((-0.07, 1.2, 0.1), (0.07, 1.6, 0.13), ST)
    return m


# ====================================================================== power_pole
@asset("power_pole", "高 9，木电线杆 + 横担 + 瓷瓶", "town")
def power_pole():
    m = Mesh("power_pole")
    WO = "tex_wood_old"
    WH = "tex_paint_white"
    IR = "tex_iron_dark"
    m.cyl((0, 0, 0), (0, 8.85, 0), 0.14, 8, WO, r1=0.11, caps=(False, True), tile=2.0)
    # 横担（沿 x）+ 两根斜撑
    m.box((-1.2, 8.3, -0.06), (1.2, 8.42, 0.06), WO, tile=2.0)
    for sx in (-1, 1):
        m.beam((0, 7.7, 0.08), (sx * 0.7, 8.3, 0.08), 0.05, 0.015, IR)
    # 三个瓷瓶（钢脚 + 白瓷）+ 顶上一个
    for x in (-1.0, -0.4, 0.4, 1.0):
        m.cyl((x, 8.42, 0), (x, 8.55, 0), 0.015, 4, IR)
        m.revolve((x, 8.55, 0), (0, 1, 0), [(0.06, 0.0), (0.075, 0.04), (0.045, 0.07), (0.05, 0.1), (0.03, 0.14), (0.0, 0.15)], 6, WH, smooth=True)
    m.revolve((0, 8.85, 0), (0, 1, 0), [(0.06, 0.0), (0.075, 0.04), (0.045, 0.07), (0.03, 0.12), (0.0, 0.13)], 6, WH, smooth=True)
    # 下面一层低压线横担 + 两个小瓷瓶
    m.box((-0.6, 7.2, -0.05), (0.6, 7.3, 0.05), WO, tile=2.0)
    for x in (-0.5, 0.5):
        m.cyl((x, 7.3, 0), (x, 7.38, 0), 0.012, 4, IR)
        m.revolve((x, 7.38, 0), (0, 1, 0), [(0.04, 0.0), (0.05, 0.03), (0.03, 0.06), (0.0, 0.08)], 6, WH)
    # 底部钢箍、脚钉
    for y in (0.3, 1.0):
        m.ring((0, y, 0), (0, 1, 0), 0.15, 0.13, 0.05, 8, IR)
    for i in range(10):
        y = 2.0 + i * 0.6
        a = (i % 2) * math.pi
        m.beam((math.sin(a) * 0.12, y, math.cos(a) * 0.12), (math.sin(a) * 0.3, y, math.cos(a) * 0.3), 0.025, 0.025, IR, caps=True)
    return m


# ====================================================================== bus_stop
@asset("bus_stop", "4 × 1.5 × 2.6 混凝土公交站棚", "town")
def bus_stop():
    m = Mesh("bus_stop")
    WD = "tex_wood_planks"
    # 后墙（-Z 侧）+ 两片侧墙 + 顶板（带雪），正面 +Z 敞开
    m.box((-2.0, 0.0, -0.75), (2.0, 2.3, -0.6), CO, skip=("ny",))
    for sx in (-1, 1):
        a, b = sorted((sx * 2.0, sx * 1.85))
        m.box((a, 0.0, -0.6), (b, 2.3, 0.35), CO, skip=("ny",))
    m.box((-2.0, 2.3, -0.75), (2.0, 2.45, 0.75), CO)
    snow_slab(m, (-1.98, 2.45, -0.73), (1.98, 2.6, 0.73))
    # 后墙上的马赛克装饰带（用图集里的公交牌不合适，用混凝土 + 一条刷漆带）
    m.box((-1.85, 1.2, -0.6), (1.85, 1.45, -0.59), "tex_paint_blue", skip=("nz",))
    # 长凳：两个混凝土墩 + 木板
    for x in (-1.3, 1.3):
        m.box((x - 0.12, 0.0, -0.55), (x + 0.12, 0.42, -0.2), CO, skip=("ny",))
    for k in range(3):
        z = -0.55 + k * 0.12
        m.box((-1.6, 0.42, z), (1.6, 0.46, z + 0.1), WD)
    # 站牌：+X 侧墙前端外面的一根杆子（顶到棚顶板下面），牌子双面，整体不超出规格的 4 m 太多
    px, pz = 2.05, 0.62
    m.cyl((px, 0.05, pz), (px, 2.3, pz), 0.03, 6, ST, caps=(False, True))
    m.box((px - 0.18, 1.85, pz - 0.02), (px + 0.18, 2.12, pz + 0.02), ST)
    m.quad_atlas((px, 1.985, pz + 0.021), (0, 0, 1), 0.36, 0.27, AT, A("sign_bus"))
    m.quad_atlas((px, 1.985, pz - 0.021), (0, 0, -1), 0.36, 0.27, AT, A("sign_bus"))
    # 地台
    m.box((-2.1, -0.05, -0.85), (2.1, 0.05, 0.8), CO, skip=("ny",))
    return m


# ====================================================================== fence
@asset("fence", "2 × 0.1 × 1.2 一段木栅栏", "town")
def fence():
    m = Mesh("fence")
    WD = "tex_wood_planks"
    WO = "tex_wood_old"
    for x in (-0.96, 0.96):
        m.box((x - 0.04, 0.0, -0.05), (x + 0.04, 1.2, 0.03), WO, skip=("ny",))
    for y in (0.3, 0.9):
        m.box((-1.0, y - 0.04, -0.05), (1.0, y + 0.04, -0.01), WO)
        m.box((-1.0, y + 0.04, -0.05), (1.0, y + 0.065, -0.01), SN, skip=("ny",))
    for i in range(11):
        x = -0.85 + i * 0.17
        h = 1.1 + 0.05 * ((i * 7) % 3) - (0.12 if i == 6 else 0)
        tilt = 0.02 * ((i * 5) % 3 - 1)
        m.obox((x + tilt * h / 2, h / 2, 0.02), (1, 0, 0), (tilt, 1, 0), (0, 0, 1), 0.05, h / 2, 0.012, WD, skip=("ny",))
    return m


# ====================================================================== snowbank
@asset("snowbank", "4 × 2 × 1 雪堆", "town")
def snowbank():
    m = Mesh("snowbank")
    nx, nz = 8, 5
    import random
    rnd = random.Random(5)
    H = {}
    for i in range(nx + 1):
        for j in range(nz + 1):
            u = i / nx * 2 - 1
            v = j / nz * 2 - 1
            r = (u * u) ** 1.2 * 0.85 + (v * v) ** 1.1
            h = max(0.0, 1.0 - r) ** 0.7
            if 0 < i < nx and 0 < j < nz:
                h = h * (0.85 + 0.25 * rnd.random())
            else:
                h = 0.0
            H[i, j] = min(1.0, h)
    def P(i, j):
        x = (i / nx * 2 - 1) * 2.0
        z = (j / nz * 2 - 1) * 1.0
        if 0 < i < nx and 0 < j < nz:
            x += (rnd.random() - 0.5) * 0.1
        return V(x, H[i, j], z)
    pts = {(i, j): P(i, j) for i in range(nx + 1) for j in range(nz + 1)}
    for i in range(nx):
        for j in range(nz):
            q = [pts[i, j], pts[i + 1, j], pts[i + 1, j + 1], pts[i, j + 1]]
            m.face([q[0], q[1], q[2]], SN, normal=(0, 1, 0), smooth=True)
            m.face([q[0], q[2], q[3]], SN, normal=(0, 1, 0), smooth=True)
    return m
