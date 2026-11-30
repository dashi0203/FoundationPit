"""坑里的道具（脚手架、冰）和地下各层的家具、门、灯、管道、标语。"""
import math
import random

from fpmesh import Mesh, V
from registry import asset
from texdefs import rect_uv, sub_uv

P = "tex_atlas_props"
IR = "tex_iron_dark"
RU = "tex_steel_rust"
WO = "tex_wood_old"
ICE = "tex_ice"
WH = "tex_paint_white"
FA = "tex_fabric"


def R(key):
    return rect_uv(P, key)


def flat_uv(m, n, rect, skip_last=0):
    u0, v0, u1, v1 = rect
    for i in range(len(m.faces) - n, len(m.faces) - skip_last):
        pts, uvs, mat, sm = m.faces[i]
        m.faces[i] = (pts, [(u0 + (u1 - u0) * (0.25 + 0.5 * (k % 2)), v0 + (v1 - v0) * (0.25 + 0.5 * (k // 2 % 2))) for k in range(len(pts))], mat, sm)


# ====================================================================== 脚手架
@asset("scaffold_frame", "2 × 1 × 2 锈蚀钢管脚手架一节", "pit")
def scaffold_frame():
    m = Mesh("scaffold_frame")
    r = 0.024
    xs, zs = (-0.94, 0.94), (-0.44, 0.44)
    for x in xs:
        for z in zs:
            m.cyl((x, 0.01, z), (x, 2.0, z), r, 6, RU, caps=(False, True))
            m.box((x - 0.07, 0.0, z - 0.07), (x + 0.07, 0.012, z + 0.07), IR)      # 底座板
    for y in (0.15, 1.0, 1.95):
        for z in zs:
            m.cyl((-0.99, y, z + 0.035 * (1 if z < 0 else -1)), (0.99, y, z + 0.035 * (1 if z < 0 else -1)), r, 6, RU)  # 大横杆（沿 x）
        for x in xs:
            m.cyl((x + 0.035 * (1 if x < 0 else -1), y + 0.05, -0.49), (x + 0.035 * (1 if x < 0 else -1), y + 0.05, 0.49), r, 6, RU)  # 小横杆
    # 前后两面的剪刀撑
    for z in zs:
        zz = z + (0.06 if z < 0 else -0.06) * -1
        m.cyl((-0.94, 0.15, zz), (0.94, 1.95, zz), r * 0.9, 5, RU)
    # 扣件
    for x in xs:
        for z in zs:
            for y in (0.15, 1.0, 1.95):
                m.box((x - 0.04, y - 0.03, z - 0.04), (x + 0.04, y + 0.03, z + 0.04), IR)
    return m


@asset("scaffold_plank", "2 × 0.25 × 0.05 旧木跳板", "pit")
def scaffold_plank():
    m = Mesh("scaffold_plank")
    m.box((-1.0, 0.0, -0.125), (1.0, 0.05, 0.125), WO)
    for x in (-0.97, 0.97):
        m.box((x - 0.025, -0.002, -0.127), (x + 0.025, 0.052, 0.127), IR, skip=())
    return m


@asset("scaffold_plank_broken", "2 × 0.25 × 0.05 断裂、开裂的跳板", "pit")
def scaffold_plank_broken():
    m = Mesh("scaffold_plank_broken")
    # 左半段：四条木纤维，断口长短不齐；右半段往下耷拉
    strips = [(-0.125, -0.06, 0.12), (-0.06, 0.0, -0.02), (0.0, 0.07, 0.18), (0.07, 0.125, 0.05)]
    for z0, z1, xe in strips:
        m.box((-1.0, 0.0, z0), (xe, 0.05, z1), WO)
    m.box((-0.995, -0.002, -0.127), (-0.945, 0.052, 0.127), IR, skip=())
    # 右半段：绕断口转 -6°（往下垂），断口同样参差
    ang = math.radians(-6)
    piv = V(0.2, 0.0, 0)
    def rot(p):
        d = p - piv
        return piv + V(d.x * math.cos(ang) - d.y * math.sin(ang), d.x * math.sin(ang) + d.y * math.cos(ang), d.z)
    part = Mesh("tmp")
    rs = [(-0.125, -0.06, 0.22), (-0.06, 0.0, 0.08), (0.0, 0.07, 0.25), (0.07, 0.125, 0.14)]
    for z0, z1, xs in rs:
        part.box((xs, 0.0, z0), (1.0, 0.05, z1), WO)
    part.box((0.945, -0.002, -0.127), (0.995, 0.052, 0.127), IR, skip=())
    m.transformed(lambda p: rot(p) + V(0, 0.07, 0), part)
    # 纵向裂缝（薄的深色条）
    m.box((-0.8, 0.0505, -0.002), (-0.2, 0.051, 0.006), P, skip=("ny",))
    flat_uv(m, 5, R("dirt_black"))
    return m


# ====================================================================== 冰
@asset("icicles", "2 × 0.5 × 1.5 一簇冰挂，原点在顶部中心，往下挂", "pit")
def icicles():
    m = Mesh("icicles")
    rnd = random.Random(11)
    # 顶上的冰檐（贴着墙的不规则冰壳）
    m.box((-1.0, -0.12, -0.25), (1.0, 0.0, 0.25), ICE)
    for i in range(16):
        x = -0.92 + i * 0.123 + (rnd.random() - 0.5) * 0.05
        z = (rnd.random() - 0.5) * 0.32
        L = 0.3 + rnd.random() * 0.9
        if i in (5, 10):
            L = 1.36 + rnd.random() * 0.04
        r = 0.035 + 0.04 * (L / 1.5) + rnd.random() * 0.015
        segs = 5
        top = V(x, -0.1, z)
        mid = V(x + (rnd.random() - 0.5) * 0.04, -0.1 - L * 0.45, z + (rnd.random() - 0.5) * 0.03)
        tip = V(x + (rnd.random() - 0.5) * 0.05, -0.1 - L, z)
        m.cyl(top, mid, r, segs, ICE, r1=r * 0.55, caps=(False, False), phase=rnd.random())
        m.cyl(mid, tip, r * 0.55, segs, ICE, r1=0.003, caps=(False, False), phase=rnd.random())
    return m


@asset("ice_chunk", "0.4 m 掉下来的冰块", "pit")
def ice_chunk():
    m = Mesh("ice_chunk")
    rnd = random.Random(3)
    # 斜切过的八面体 + 随机扰动 = 不规则冰块
    pts = []
    for k in range(18):   # 球面上的随机点 + 半径扰动 -> 凸包 = 不规则冰块
        yv = 1 - 2 * (k + 0.5) / 18
        rr = math.sqrt(max(0.0, 1 - yv * yv))
        a = k * 2.39996 + rnd.random() * 0.4
        s = 0.75 + rnd.random() * 0.45
        pts.append(V(math.cos(a) * rr, yv, math.sin(a) * rr) * s)
    # 凸包（简单 O(n^4) 枚举，点很少）
    faces = []
    n = len(pts)
    for i in range(n):
        for j in range(i + 1, n):
            for k in range(j + 1, n):
                nrm = (pts[j] - pts[i]).cross(pts[k] - pts[i])
                if nrm.length < 1e-9:
                    continue
                side = [nrm.dot(pts[q] - pts[i]) for q in range(n) if q not in (i, j, k)]
                if all(s_ <= 1e-9 for s_ in side) or all(s_ >= -1e-9 for s_ in side):
                    out = nrm if all(s_ <= 1e-9 for s_ in side) else -nrm
                    faces.append(((i, j, k), out))
    lo = min(p.y for p in pts)
    cx = (min(p.x for p in pts) + max(p.x for p in pts)) / 2
    cz = (min(p.z for p in pts) + max(p.z for p in pts)) / 2
    ex = max(p.x for p in pts) - min(p.x for p in pts)
    ez = max(p.z for p in pts) - min(p.z for p in pts)
    ey = max(p.y for p in pts) - lo
    sc = V(0.4 / ex, 0.3 / ey, 0.34 / ez)
    def T(p):
        return V((p.x - cx) * sc.x, (p.y - lo) * sc.y, (p.z - cz) * sc.z)
    for (i, j, k), out in faces:
        m.face([T(pts[i]), T(pts[j]), T(pts[k])], ICE, normal=V(out.x / sc.x, out.y / sc.y, out.z / sc.z), tile=0.5)
    return m


# ====================================================================== 宿舍：双层床
@asset("bunk_bed", "2 × 0.9 × 1.6 铁架双层床", "under")
def bunk_bed():
    m = Mesh("bunk_bed")
    B = "tex_paint_blue"
    L, W = 0.98, 0.43
    for x in (-L, L):
        for z in (-W, W):
            m.box((x - 0.02, 0.0, z - 0.02), (x + 0.02, 1.6, z + 0.02), B)
        for y in (0.35, 0.55, 1.2, 1.4, 1.58):
            m.box((x - 0.012, y - 0.012, -W), (x + 0.012, y + 0.012, W), B, skip=("pz", "nz"))
    for y in (0.4, 1.25):
        for z in (-W, W):
            m.box((-L, y - 0.03, z - 0.015), (L, y + 0.03, z + 0.015), B, skip=("px", "nx"))
        for k in range(6):
            x = -L + 0.15 + k * (2 * L - 0.3) / 5
            m.box((x - 0.012, y - 0.02, -W), (x + 0.012, y, W), B, skip=("pz", "nz"))
        m.box((-L + 0.03, y, -W + 0.02), (L - 0.03, y + 0.12, W - 0.02), FA)
        m.box((-L + 0.05, y + 0.12, -0.25), (-L + 0.4, y + 0.18, 0.25), P, atlas={"py": (P, R("pillow"))},
              mats={"px": FA, "nx": FA, "pz": FA, "nz": FA}, skip=("ny",))
        # 叠好的灰毯子
        m.box((L - 0.45, y + 0.12, -0.3), (L - 0.1, y + 0.2, 0.3), "tex_plaster", skip=("ny",))
    # 上铺护栏 + 梯子
    m.box((-L, 1.45, W - 0.012), (0.3, 1.47, W + 0.012), B)
    return m


# ====================================================================== 医院：病床
@asset("hospital_bed", "2 × 0.9 × 0.9 医院病床", "under")
def hospital_bed():
    m = Mesh("hospital_bed")
    L, W = 0.95, 0.43
    for x, top in ((-L, 0.9), (L, 0.75)):
        for z in (-W, W):
            m.cyl((x, 0.08, z), (x, top, z), 0.018, 6, WH, caps=(False, True))
            m.cyl((x, 0.0, z), (x, 0.08, z), 0.04, 6, IR, caps=(False, True), smooth=False)   # 脚轮
        for y in (0.45, top - 0.04):
            m.cyl((x, y, -W), (x, y, W), 0.014, 5, WH, caps=(False, False))
        for k in range(1, 7):
            z = -W + 2 * W * k / 7
            m.cyl((x, 0.45, z), (x, top - 0.04, z), 0.008, 4, WH, caps=(False, False))
    for z in (-W, W):
        m.box((-L, 0.42, z - 0.015), (L, 0.47, z + 0.015), WH)
    m.box((-L + 0.03, 0.47, -W + 0.02), (L - 0.03, 0.6, W - 0.02), FA,
          atlas={"py": (P, R("sheet"))}, mats={})
    m.box((-L + 0.05, 0.6, -0.28), (-L + 0.42, 0.68, 0.28), P, atlas={"py": (P, R("pillow"))},
          mats={"px": WH, "nx": WH, "pz": WH, "nz": WH}, skip=("ny",))
    # 床尾挂的病历夹
    m.box((L + 0.012, 0.55, -0.12), (L + 0.025, 0.72, 0.12), "tex_wood_planks", skip=())
    return m


# ====================================================================== 医院：药品柜
@asset("med_cabinet", "0.8 × 0.4 × 1.8 玻璃门药品柜", "under")
def med_cabinet():
    m = Mesh("med_cabinet")
    X, Z = 0.4, 0.2
    for x in (-0.36, 0.36):
        for z in (-0.16, 0.16):
            m.box((x - 0.02, 0.0, z - 0.02), (x + 0.02, 0.12, z + 0.02), WH, skip=("ny",))
    m.box((-X, 0.12, -Z), (X, 1.8, Z - 0.02), WH, skip=("pz",))
    # 正面：上部两扇玻璃门（图集：玻璃后面的格板和药瓶），下部两扇铁门
    for s in (-1, 1):
        cx = s * X / 2
        # 门板正好填满门框之间（横向 0.015…0.385，竖向贴着横条），不留能看进柜子里的缝
        m.quad_atlas((cx, 1.2, Z - 0.02), (0, 0, 1), X - 0.03, 1.04, P, R("med_glass"), flipu=(s > 0))
        m.quad_atlas((cx, 0.425, Z - 0.02), (0, 0, 1), X - 0.03, 0.51, WH, (0.1, 0.1, 0.4, 0.5))
    # 门框（白漆铁条）：两边竖条通高；横条夹在竖条中间、比竖条凸出 3 mm；中梃在横条后面穿过。互相不共面
    for (a, b) in (((-X, 0.12, Z - 0.02), (-X + 0.03, 1.8, Z)), ((X - 0.03, 0.12, Z - 0.02), (X, 1.8, Z)),
                   ((-0.015, 0.17, Z - 0.02), (0.015, 1.72, Z))):
        m.box(a, b, WH, skip=("nz",))
    for (y0, y1) in ((1.72, 1.8), (0.68, 0.74), (0.12, 0.17)):
        m.box((-X + 0.03, y0, Z - 0.02), (X - 0.03, y1, Z + 0.003), WH, skip=("nz", "px", "nx"))
    for x in (-0.04, 0.04):   # 把手
        m.box((x - 0.006, 1.05, Z), (x + 0.006, 1.15, Z + 0.015), IR)
        m.box((x - 0.006, 0.46, Z), (x + 0.006, 0.54, Z + 0.015), IR)
    m.quad_atlas((0, 1.76, Z + 0.001), (0, 0, 1), 0.07, 0.07, P, R("red_cross"))
    return m


# ====================================================================== 车间：工作台 + 台虎钳
@asset("workbench", "2 × 0.8 × 0.9 车间工作台 + 台虎钳", "under")
def workbench():
    m = Mesh("workbench")
    X, Z, H = 1.0, 0.4, 0.74
    for x in (-0.94, 0.94):
        for z in (-0.34, 0.34):
            m.box((x - 0.03, 0.0, z - 0.03), (x + 0.03, H - 0.06, z + 0.03), IR, skip=("ny", "py"))
    for z in (-0.34, 0.34):
        m.box((-0.94, 0.18, z - 0.02), (0.94, 0.22, z + 0.02), IR, skip=("px", "nx"))
    m.box((-0.965, 0.22, -0.365), (0.965, 0.25, 0.365), WO)    # 下层隔板（四角埋进桌腿里，不和桌腿外皮共面）
    m.box((-X, H - 0.06, -Z), (X, H, Z), WO)               # 厚木台面
    m.box((-X, H - 0.1, Z - 0.03), (X, H - 0.06, Z), IR)   # 前沿角铁
    # 右侧抽屉柜
    m.box((0.35, 0.25, -0.36), (0.92, H - 0.06, 0.36), IR, skip=("ny", "py"))
    for k in range(3):
        y = 0.3 + k * 0.17
        m.box((0.38, y, 0.36), (0.89, y + 0.15, 0.37), IR)
        m.box((0.58, y + 0.06, 0.37), (0.69, y + 0.085, 0.39), "tex_steel_rust")
    # 台虎钳（左前角，伸出台面前沿）
    vx = -0.62
    m.box((vx - 0.1, H, 0.12), (vx + 0.1, H + 0.04, 0.32), IR, skip=("ny",))         # 底座
    m.box((vx - 0.06, H + 0.04, 0.1), (vx + 0.06, H + 0.14, 0.24), IR, skip=("ny",))  # 固定钳身
    m.box((vx - 0.075, H + 0.08, 0.24), (vx + 0.075, H + 0.16, 0.27), IR, atlas={"pz": (P, R("vise_jaw"))}, skip=("ny",))
    m.box((vx - 0.075, H + 0.08, 0.33), (vx + 0.075, H + 0.16, 0.36), IR, atlas={"nz": (P, R("vise_jaw"))}, skip=("ny",))
    m.box((vx - 0.045, H + 0.05, 0.27), (vx + 0.045, H + 0.1, 0.33), IR, skip=("ny",))
    m.cyl((vx, H + 0.1, 0.36), (vx, H + 0.1, 0.42), 0.012, 5, IR)
    m.cyl((vx - 0.1, H + 0.1, 0.42), (vx + 0.1, H + 0.1, 0.42), 0.008, 4, IR, caps=(True, True))
    # 台面上的东西：锤子、几块铁料
    m.box((0.1, H, -0.1), (0.36, H + 0.025, -0.07), "tex_wood_planks", skip=("ny",))
    m.box((0.33, H, -0.13), (0.37, H + 0.035, -0.04), IR, skip=("ny",))
    m.box((-0.2, H, -0.3), (0.05, H + 0.03, -0.18), "tex_steel_rust", skip=("ny",))
    return m


# ====================================================================== 更衣柜
@asset("locker", "0.5 × 0.5 × 1.8 铁皮更衣柜", "under")
def locker():
    m = Mesh("locker")
    B = "tex_paint_blue"
    X, Z = 0.24, 0.215
    m.box((-X, 0.0, -Z), (X, 0.08, Z - 0.02), IR, skip=("ny",))
    m.box((-X, 0.08, -Z), (X, 1.8, Z - 0.02), B, skip=("pz", "ny"))
    m.quad_atlas((0, 0.94, Z - 0.02 + 0.012), (0, 0, 1), 2 * X - 0.04, 1.68, P, R("locker_door"))
    m.box((-X, 0.08, Z - 0.02), (X, 0.1, Z), B, skip=("ny",))
    m.box((-X, 1.78, Z - 0.02), (X, 1.8, Z), B)
    m.box((-X, 0.1, Z - 0.02), (-X + 0.02, 1.78, Z), B, skip=("py", "ny"))
    m.box((X - 0.02, 0.1, Z - 0.02), (X, 1.78, Z), B, skip=("py", "ny"))
    # 门轴、挂锁
    m.box((X - 0.07, 0.95, Z), (X - 0.05, 1.05, Z + 0.025), IR)
    m.cyl((X - 0.06, 0.92, Z + 0.03), (X - 0.06, 0.88, Z + 0.03), 0.018, 5, IR)
    return m


# ====================================================================== 核心居住区防爆门
@asset("core_door", "3 × 0.5 × 3 防爆门，圆形手轮，门缝透暖光", "under")
def core_door():
    m = Mesh("core_door")
    S = "tex_steel_dark"
    # 门框：混凝土包钢，外 3 x 3，深 0.5（z ∈ [-0.25, 0.25]），门洞 2.2 x 2.4
    m.box((-1.5, 0.0, -0.25), (-1.1, 3.0, 0.25), S)
    m.box((1.1, 0.0, -0.25), (1.5, 3.0, 0.25), S)
    m.box((-1.1, 2.4, -0.25), (1.1, 3.0, 0.25), S, skip=("px", "nx"))
    m.box((-1.1, 0.0, -0.25), (1.1, 0.06, 0.25), S, skip=("ny", "px", "nx"))
    # 门框正面的黄黑警示条
    for (c, w, h) in (((0, 2.7, 0.251), 2.2, 0.3), ((-1.3, 1.5, 0.251), 0.25, 2.9), ((1.3, 1.5, 0.251), 0.25, 2.9)):
        rect = sub_uv(R("hazard"), 0, 0, 0.5, 1)
        if w < h:   # 竖条：图集横条转 90°（up = x，所以宽高对调）
            m.quad_atlas(c, (0, 0, 1), h, w, P, rect, up=(1, 0, 0))
        else:
            m.quad_atlas(c, (0, 0, 1), w, h, P, rect)
    # 门缝后面的暖光（门扇四周留 3 cm 缝）。门扇整体往门框里缩 0.14 m（见下），手轮外沿正好到 z = 0.25
    g = R("door_glow")
    m.quad_atlas((0, 1.23, -0.19), (0, 0, 1), 2.2, 2.34, P, g)
    d = Mesh("leaf")   # 门扇按 z 0 起画，最后整体往 -Z 挪 0.14，让手轮不凸出门框（总深 0.5）
    # 门扇：厚钢板（z -0.02..0.18），四周 3 cm 缝；横向加强筋 + 铆钉带
    d.box((-1.07, 0.11, -0.02), (1.03, 2.37, 0.18), S, skip=("nz",))   # 右边（锁闩侧）和下面的缝更宽
    for y in (0.45, 1.23, 2.0):
        d.box((-1.0, y - 0.07, 0.18), (1.0, y + 0.07, 0.22), S)
    for x in (-0.95, 0.95):
        d.box((x - 0.05, 0.15, 0.18), (x + 0.05, 2.3, 0.21), S)
    # 铰链（左）、门闩（右）
    for y in (0.5, 1.9):
        d.cyl((-1.12, y - 0.15, 0.22), (-1.12, y + 0.15, 0.22), 0.06, 6, S)
    for y in (0.7, 1.75):
        d.box((0.7, y - 0.04, 0.22), (1.25, y + 0.04, 0.28), S)
    # 圆形手轮（门中间）：轮缘 + 4 根辐条 + 轮毂
    c = V(0, 1.23, 0.36)
    d.ring(c, (0, 0, 1), 0.42, 0.37, 0.05, 12, P, smooth=True)
    flat_uv(d, 12 * 4, R("handwheel"))
    for k in range(4):
        a = math.pi / 4 + k * math.pi / 2
        d.beam(c, c + V(math.cos(a) * 0.38, math.sin(a) * 0.38, 0), 0.04, 0.04, P)
        flat_uv(d, 4, R("handwheel"))
    d.cyl(c - V(0, 0, 0.14), c + V(0, 0, 0.03), 0.08, 8, S)
    # 门上的小观察窗（挡板）+ 编号牌
    d.box((-0.15, 1.85, 0.18), (0.15, 2.0, 0.24), S)
    d.quad_atlas((0, 2.25, 0.181), (0, 0, 1), 0.3, 0.12, P, R("nameplate"))
    m.merge(d, offset=(0, 0, -0.14))
    return m


# ====================================================================== 防爆壁灯
@asset("wall_lamp", "0.25 × 0.15 × 0.25 带铁丝罩的防爆壁灯（背板在 z = -0.075）", "under")
def wall_lamp():
    m = Mesh("wall_lamp")
    m.box((-0.125, 0.0, -0.075), (0.125, 0.25, -0.055), IR)      # 背板（0.25 × 0.25）
    for x in (-0.095, 0.095):                                     # 背板上的两颗固定螺栓
        m.cyl((x, 0.215, -0.055), (x, 0.215, -0.045), 0.012, 6, IR, smooth=False)
        m.cyl((x, 0.035, -0.055), (x, 0.035, -0.045), 0.012, 6, IR, smooth=False)
    m.cyl((0, 0.125, -0.055), (0, 0.125, -0.02), 0.09, 8, IR, smooth=False)   # 灯座
    m.revolve((0, 0.125, -0.02), (0, 0, 1), [(0.075, 0.0), (0.07, 0.04), (0.05, 0.07), (0.0, 0.08)], 8, P, smooth=True)
    flat_uv(m, 8 * 3, R("lamp_glass"))
    # 铁丝罩：两道圈 + 四根拱条
    for zz, rr in ((-0.015, 0.085), (0.03, 0.078)):
        m.ring((0, 0.125, zz), (0, 0, 1), rr, rr - 0.008, 0.008, 8, IR, smooth=False)
    for k in range(4):
        a = k * math.pi / 2 + math.pi / 4
        d = V(math.cos(a), math.sin(a), 0)
        p0 = V(0, 0.125, -0.015) + d * 0.082
        p1 = V(0, 0.125, 0.045) + d * 0.07
        p2 = V(0, 0.125, 0.075) + d * 0.02
        m.beam(p0, p1, 0.006, 0.006, IR, caps=True)
        m.beam(p1, p2, 0.006, 0.006, IR, caps=True)
    # 接线盒
    m.box((-0.03, 0.215, -0.055), (0.03, 0.25, -0.02), IR)
    return m


# ====================================================================== 管道
@asset("pipe_run", "4 × 0.25 × 0.25 沿墙管道（带法兰），管中心 (y 0.125, z 0)", "under")
def pipe_run():
    m = Mesh("pipe_run")
    y = 0.125
    m.cyl((-2.0, y, 0), (2.0, y, 0), 0.085, 8, RU, caps=(True, True), tile=1.0)
    for x in (-1.98, -0.02, 0.02, 1.98):   # 两端 + 中间接头的法兰
        x0 = x - 0.02 if x > 0 else x
        m.cyl((x0, y, 0), (x0 + 0.02, y, 0), 0.122, 8, RU, smooth=False, tile=1.0)
    for x in (-1.0, 1.0):   # 管卡（抱箍 + 伸到墙上的支架，墙在 z = -0.125）
        m.ring((x, y, 0), (1, 0, 0), 0.1, 0.086, 0.04, 8, IR, smooth=False)
        m.box((x - 0.02, y - 0.02, -0.125), (x + 0.02, y + 0.02, -0.09), IR)
        m.box((x - 0.05, y - 0.08, -0.125), (x + 0.05, y + 0.08, -0.115), IR)
    # 阀门（手轮在上面）
    return m


# ====================================================================== 隧道墙上的标语
@asset("slogan_banner", "3 × 0.05 × 0.8 隧道墙上的标语：ЗА ОБЩИЙ ДОМ ПРОЛЕТАРИАТА", "under")
def slogan_banner():
    m = Mesh("slogan_banner")
    SB = "tex_slogan_banner"
    # 布面：竖向分成 6 条，前后稍有起伏（褶皱），上沿穿在铁杆上
    n = 6
    W, H = 3.0, 0.72
    zs = [0.0, 0.012, -0.004, 0.01, -0.006, 0.008, 0.0]
    for i in range(n):
        x0 = -W / 2 + W * i / n; x1 = -W / 2 + W * (i + 1) / n
        # 正面朝 +Z 时屏幕右边是 -X，所以 u = 0.5 - x / W
        u0 = 0.5 - x0 / W; u1 = 0.5 - x1 / W
        pts = [(x0, 0.0, zs[i]), (x1, 0.0, zs[i + 1]), (x1, H, zs[i + 1] * 0.3), (x0, H, zs[i] * 0.3)]
        # 布面有褶皱，四个角不共面：拆成两个三角形写死对角线，正反两面用同一条对角线，
        # 背面往后挪 2 mm（共用顶点的话导出时会被当成重复面合并掉），这样两面不会互相穿插。
        uv = [(u0, 0.01), (u1, 0.01), (u1, 0.99), (u0, 0.99)]
        back = [(x, y, z - 0.002) for (x, y, z) in pts]
        for tri in ((0, 1, 2), (0, 2, 3)):
            m.face([pts[k] for k in tri], SB, uvs=[uv[k] for k in tri], normal=(0, 0, 1))
            m.face([back[k] for k in tri], IR, normal=(0, 0, -1))
    m.cyl((-1.55, 0.76, 0), (1.55, 0.76, 0), 0.015, 5, IR)
    for x in (-1.45, 1.45):
        m.beam((x, 0.76, 0), (x, 0.8, -0.025), 0.01, 0.01, IR)
    return m
