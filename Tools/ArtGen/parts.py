"""常用部件：栏杆、爬梯、铆钉板、积雪、窗框等（Unity 坐标）。"""
import math

from mathutils import Vector

from fpmesh import V


def railing(m, p0, p1, h, mat, spacing=1.2, post=0.05, rail=0.045, toe=0.1, mid=True,
            end_posts=(True, True), outward=None):
    """p0 -> p1 的一段栏杆（p0/p1 在地面上）。toe = 踢脚板高度（0 不做）。"""
    p0 = V(p0); p1 = V(p1)
    d = p1 - p0
    L = d.length
    n = max(1, int(round(L / spacing)))
    for i in range(n + 1):
        if i == 0 and not end_posts[0]:
            continue
        if i == n and not end_posts[1]:
            continue
        c = p0 + d * (i / n)
        pw = min(post, rail * 0.85)  # 立柱比扶手细一点、顶在扶手下面，避免共面闪烁
        m.box(c + V(-pw / 2, 0, -pw / 2), c + V(pw / 2, h - rail * 0.5, pw / 2), mat)   # 底面也封上（立在板边上时从下面看得见）
    up = V(0, 1, 0)
    dn = d / L
    # 扶手两端伸过端柱半个柱宽，盖住柱顶
    q0 = p0 - dn * (rail / 2 if end_posts[0] else 0)
    q1 = p1 + dn * (rail / 2 if end_posts[1] else 0)
    m.beam(q0 + up * (h - rail / 2), q1 + up * (h - rail / 2), rail, rail, mat, caps=True)
    if mid:
        m.beam(p0 + up * (h * 0.5), p1 + up * (h * 0.5), rail * 0.8, rail * 0.8, mat)
    if toe:
        m.beam(p0 + up * (toe / 2 + 0.01), p1 + up * (toe / 2 + 0.01), 0.012, toe, mat, caps=True)


def ladder(m, base, top_y, width, mat, facing=(0, 0, 1), rung=0.3, rail=0.05, cage=False, cage_mat=None):
    """竖直爬梯：base = 底部中心，facing = 爬的人面朝的反方向（梯子背靠的一面朝 -facing）。"""
    b = V(base); f = V(facing).normalized()
    side = Vector((0, 1, 0)).cross(f).normalized()
    H = top_y - b.y
    for s in (-1, 1):
        c = b + side * (s * width / 2)
        m.box(c + V(-rail / 2, 0, -rail / 2), c + V(rail / 2, H, rail / 2), mat, skip=("ny", "py"))
    k = int(H / rung)
    for i in range(1, k + 1):
        y = b.y + i * rung
        p0 = b + side * (-width / 2) + V(0, y - b.y, 0)
        p1 = b + side * (width / 2) + V(0, y - b.y, 0)
        m.beam(p0, p1, 0.025, 0.025, mat)
    if cage:
        cm = cage_mat or mat
        r = 0.38
        # 护笼：从 2.2 m 往上每 1.2 m 一个半圆箍 + 4 根竖条
        hoops = []
        y = b.y + 2.2
        while y < top_y:
            hoops.append(y)
            y += 1.2
        segs = 6
        for y in hoops:
            pts = []
            for i in range(segs + 1):
                a = math.pi * i / segs
                pts.append(b + side * (math.cos(a) * (width / 2 + 0.02)) + f * (math.sin(a) * r * 1.6) + V(0, y - b.y, 0))
            for i in range(segs):
                m.beam(pts[i], pts[i + 1], 0.03, 0.04, cm)
        if hoops:
            for i in (1, 3, 5):
                a = math.pi * i / segs
                off = side * (math.cos(a) * (width / 2 + 0.02)) + f * (math.sin(a) * r * 1.6)
                m.beam(b + off + V(0, hoops[0] - b.y, 0), b + off + V(0, top_y - b.y, 0), 0.03, 0.03, cm)


def rivet_plate(m, c, n, w, h, mat, t=0.012):
    """节点板：一块贴在 c 处、朝 n 的薄板。"""
    c = V(c); n = V(n).normalized()
    up = V(0, 1, 0) if abs(n.y) < 0.9 else V(0, 0, 1)
    side = up.cross(n).normalized()
    up = n.cross(side).normalized()
    m.obox(c + n * (t / 2), side, up, n, w / 2, h / 2, t / 2, mat, skip=("nz",))


def snow_slab(m, lo, hi, mat="tex_snow", drift=0.0):
    """平屋顶 / 台面上的积雪：一块盒子，上表面四边向下倒角（看起来像雪堆边）。"""
    lo = V(lo); hi = V(hi)
    x0, y0, z0 = lo; x1, y1, z1 = hi
    t = y1 - y0
    c = min(t * 1.2, (x1 - x0) * 0.3, (z1 - z0) * 0.3)
    top = [(x0 + c, y1, z0 + c), (x1 - c, y1, z0 + c), (x1 - c, y1, z1 - c), (x0 + c, y1, z1 - c)]
    bot = [(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)]
    m.face(top, mat, normal=(0, 1, 0))
    for i in range(4):
        j = (i + 1) % 4
        mid = (V(bot[i]) + V(bot[j])) / 2
        cen = V((x0 + x1) / 2, y0, (z0 + z1) / 2)
        out = mid - cen + V(0, 0.5, 0)
        m.face([bot[i], bot[j], top[j], top[i]], mat, normal=out)


def window_box(m, c, n, w, h, wall_mat, glass_mat, glass_rect, depth=0.12, sill=True, sill_mat=None,
               snow=True):
    """墙上的窗：凹进去的窗洞（四个侧面用墙材质）+ 窗面（图集）+ 窗台 + 窗台上的雪。
    c = 窗中心（在墙面上），n = 墙面朝外法线（水平）。"""
    c = V(c); n = V(n).normalized()
    up = V(0, 1, 0)
    r = n.cross(up).normalized()
    bl = c - r * (w / 2) - up * (h / 2)
    corners = [c - r * (w / 2) - up * (h / 2), c + r * (w / 2) - up * (h / 2),
               c + r * (w / 2) + up * (h / 2), c - r * (w / 2) + up * (h / 2)]
    back = [p - n * depth for p in corners]
    # 窗洞侧面
    for i in range(4):
        j = (i + 1) % 4
        mid = (corners[i] + corners[j]) / 2
        inward = c - mid
        m.face([corners[i], corners[j], back[j], back[i]], wall_mat, normal=inward)
    m.quad_atlas(c - n * depth, n, w, h, glass_mat, glass_rect)
    if sill:
        sm = sill_mat or wall_mat
        s0 = c - up * (h / 2) - n * 0.02
        m.obox(s0 + n * 0.06 + V(0, -0.02, 0), r, up, n, w / 2 + 0.05, 0.025, 0.08, sm)
        if snow:
            m.obox(s0 + n * 0.06 + V(0, 0.02, 0), r, up, n, w / 2 + 0.02, 0.02, 0.07, "tex_snow", skip=("ny",))


def downpipe(m, x, z, y0, y1, mat, r=0.06, out=(0, 0, 1), funnel=True):
    """雨水管：竖管 + 底部弯头 + 顶部漏斗。"""
    o = V(out).normalized()
    m.cyl((x, y0 + 0.25, z), (x, y1, z), r, 6, mat, caps=(False, False))
    m.cyl((x, y0 + 0.25, z), V(x, y0 + 0.05, z) + o * 0.25, r, 6, mat, caps=(False, True))
    if funnel:
        m.cyl((x, y1, z), (x, y1 + 0.25, z), r, 6, mat, r1=r * 2.2, caps=(False, False))


def wall(m, axis, a0, a1, y0, y1, w_out, w_in, holes=(), mat="tex_brick", reveal_mat=None,
         skip_edges=(), skip_faces=()):
    """带洞口的墙板。axis='x'：墙沿 x 方向（墙面朝 ±z，w_out / w_in 是外 / 内表面的 z）；
    axis='z'：墙沿 z 方向（墙面朝 ±x，w_out / w_in 是外 / 内表面的 x）。
    holes：[(a0, a1, y0, y1), ...]。只输出看得见的面：内外两面 + 洞口侧面 + 墙边。
    skip_edges：不要的墙边（'a0','a1','y0','y1'）；skip_faces：'out' / 'in'。"""
    rm = reveal_mat or mat
    nsign = 1 if w_out > w_in else -1

    def P(a, y, w):
        return (a, y, w) if axis == "x" else (w, y, a)

    def N(da, dy, dw):
        return (da, dy, dw) if axis == "x" else (dw, dy, da)

    As = sorted(set([a0, a1] + [h[0] for h in holes] + [h[1] for h in holes]))
    Ys = sorted(set([y0, y1] + [h[2] for h in holes] + [h[3] for h in holes]))
    As = [a for a in As if a0 <= a <= a1]
    Ys = [y for y in Ys if y0 <= y <= y1]

    def solid(i, j):
        if i < 0 or j < 0 or i >= len(As) - 1 or j >= len(Ys) - 1:
            return False
        ca = (As[i] + As[i + 1]) / 2
        cy = (Ys[j] + Ys[j + 1]) / 2
        for h in holes:
            if h[0] < ca < h[1] and h[2] < cy < h[3]:
                return False
        return True

    for i in range(len(As) - 1):
        for j in range(len(Ys) - 1):
            if not solid(i, j):
                continue
            A0, A1, Y0, Y1 = As[i], As[i + 1], Ys[j], Ys[j + 1]
            if "out" not in skip_faces:
                m.face([P(A0, Y0, w_out), P(A1, Y0, w_out), P(A1, Y1, w_out), P(A0, Y1, w_out)], mat, normal=N(0, 0, nsign))
            if "in" not in skip_faces:
                m.face([P(A0, Y0, w_in), P(A1, Y0, w_in), P(A1, Y1, w_in), P(A0, Y1, w_in)], mat, normal=N(0, 0, -nsign))
            outer_edge = {(-1, 0): "a0", (1, 0): "a1", (0, -1): "y0", (0, 1): "y1"}
            for (di, dj), nm in outer_edge.items():
                if solid(i + di, j + dj):
                    continue
                border = (i + di < 0 or i + di >= len(As) - 1 or j + dj < 0 or j + dj >= len(Ys) - 1)
                if border and nm in skip_edges:
                    continue
                if di:
                    a = A0 if di < 0 else A1
                    pts = [P(a, Y0, w_out), P(a, Y1, w_out), P(a, Y1, w_in), P(a, Y0, w_in)]
                    m.face(pts, mat if border else rm, normal=N(di, 0, 0))
                else:
                    y = Y0 if dj < 0 else Y1
                    pts = [P(A0, y, w_out), P(A1, y, w_out), P(A1, y, w_in), P(A0, y, w_in)]
                    m.face(pts, mat if border else rm, normal=N(0, dj, 0))


def gable_roof(m, x0, x1, z_front, z_back, y_eave, y_ridge, overhang, mat, snow_mat="tex_snow",
               thick=0.08, snow=0.14, gable_overhang=0.0):
    """沿 x 方向的人字屋顶（屋脊平行于 x），前后两坡，带积雪。z_front > z_back。"""
    zr = (z_front + z_back) / 2
    half = (z_front - z_back) / 2
    slope = (y_ridge - y_eave) / half
    xa, xb = x0 - gable_overhang, x1 + gable_overhang
    for s in (1, -1):  # 1 = 前坡
        ze = zr + s * (half + overhang)
        ye = y_eave - slope * overhang
        top = [(xa, ye, ze), (xb, ye, ze), (xb, y_ridge, zr), (xa, y_ridge, zr)]
        bot = [(x, y - thick, z) for (x, y, z) in top]
        nrm = V(0, 1, s * slope).normalized()
        m.face(top, mat, normal=nrm)
        m.face(bot, mat, normal=-nrm)
        m.face([top[0], top[1], bot[1], bot[0]], mat, normal=(0, 0, s))   # 檐口
        for k, xs in ((0, xa), (1, xb)):
            sgn = -1 if k == 0 else 1
            i0, i1 = (0, 3) if k == 0 else (1, 2)
            m.face([top[i0], top[i1], bot[i1], bot[i0]], mat, normal=(sgn, 0, 0))
        if snow:
            # 雪：顶面 + 前沿（檐口挂一点）+ 两端
            inset = 0.05
            st = [(xa + inset, ye + snow * 0.6, ze - s * 0.02), (xb - inset, ye + snow * 0.6, ze - s * 0.02),
                  (xb - inset, y_ridge + snow, zr), (xa + inset, y_ridge + snow, zr)]
            sb = [(xa + inset, ye, ze - s * 0.02), (xb - inset, ye, ze - s * 0.02),
                  (xb - inset, y_ridge, zr), (xa + inset, y_ridge, zr)]
            m.face(st, snow_mat, normal=nrm)
            m.face([sb[0], sb[1], st[1], st[0]], snow_mat, normal=(0, -0.3, s))
            m.face([sb[0], st[0], st[3], sb[3]], snow_mat, normal=(-1, 0, 0))
            m.face([sb[1], st[1], st[2], sb[2]], snow_mat, normal=(1, 0, 0))
    # 屋脊盖板
    m.beam((xa, y_ridge + 0.02, zr), (xb, y_ridge + 0.02, zr), 0.18, 0.06, mat, caps=True)
