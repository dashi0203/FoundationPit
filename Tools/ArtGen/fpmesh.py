"""网格构建库。所有坐标都用 **Unity 坐标**（x 右、y 上、z 前，单位 m）书写，
直接照抄 Spec.md 里的数字；写入 Blender 时统一换算成 Blender 坐标：
    Blender = (-x_u, -z_u, y_u)      （导出 FBX 后 Unity = (-x_b, z_b, -y_b)）
这个映射是一次镜像（行列式 -1），所以写入 Blender 时把每个面的顶点顺序反过来，
保证法线仍然朝外。

UV：默认按真实尺寸做平面投影（每个面单独投影，竖直面 v 朝上），
u = dot(p, right) / tile，v = dot(p, up) / tile，tile = 一张贴图代表多少米。
right 按"站在面前看"的屏幕右方向计算（Unity 左手系：right = n x up），
所以贴图上的文字从正面看不会左右颠倒。
"""
import math
from mathutils import Vector

# 每张贴图代表多少米（平铺贴图）。图集贴图不走这里，用 atlas 矩形。
TILE = {}

UP = Vector((0, 1, 0))


def V(*a):
    if len(a) == 1:
        a = a[0]
    return Vector((float(a[0]), float(a[1]), float(a[2])))


def frame_for_normal(n):
    """给定朝外法线（Unity 坐标），返回 (right, up)：站在面前看时的右和上。"""
    n = n.normalized()
    if abs(n.y) < 0.7:
        up = UP - n * n.dot(UP)
    else:
        z = Vector((0, 0, 1))
        up = z - n * n.dot(z)
    up.normalize()
    right = n.cross(up)
    return right.normalized(), up


class Mesh:
    def __init__(self, name):
        self.name = name
        self.faces = []  # (pts[Vector], uvs[(u,v)], mat, smooth)

    # ------------------------------------------------------------ 基础
    def face(self, pts, mat, uvs=None, normal=None, smooth=False, tile=None,
             uvoff=(0.0, 0.0), uvrot=False, up=None):
        """pts：Unity 坐标点。normal：希望的朝外法线（给了就自动纠正顶点顺序）。
        不给 uvs 就按真实尺寸平面投影。"""
        pts = [V(p) for p in pts]
        if len(pts) < 3:
            return
        n = (pts[1] - pts[0]).cross(pts[2] - pts[0])
        if n.length < 1e-12 and len(pts) > 3:
            n = (pts[2] - pts[0]).cross(pts[3] - pts[0])
        if n.length < 1e-12:
            return
        if normal is not None and n.dot(V(normal)) < 0:
            pts = pts[::-1]
            if uvs is not None:
                uvs = uvs[::-1]
            n = -n
        if uvs is None:
            t = tile if tile is not None else TILE.get(mat, 1.0)
            if up is not None:
                nn = n.normalized()
                u_ = V(up) - nn * nn.dot(V(up))
                u_.normalize()
                r = nn.cross(u_)
            else:
                r, u_ = frame_for_normal(n)
            if uvrot:
                r, u_ = u_, -r
            uvs = [(p.dot(r) / t + uvoff[0], p.dot(u_) / t + uvoff[1]) for p in pts]
        self.faces.append((pts, list(uvs), mat, smooth))

    def quad_atlas(self, c, n, w, h, mat, rect, up=None, flipu=False):
        """以 c 为中心、朝 n 的矩形面片，贴图集里的 rect=(u0,v0,u1,v1)。"""
        c = V(c); n = V(n).normalized()
        if up is None:
            r, u_ = frame_for_normal(n)
        else:
            u_ = V(up) - n * n.dot(V(up)); u_.normalize(); r = n.cross(u_)
        u0, v0, u1, v1 = rect
        if flipu:
            u0, u1 = u1, u0
        p = [c - r * w / 2 - u_ * h / 2, c + r * w / 2 - u_ * h / 2,
             c + r * w / 2 + u_ * h / 2, c - r * w / 2 + u_ * h / 2]
        uv = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
        self.face(p, mat, uvs=uv, normal=n)

    # ------------------------------------------------------------ 盒子
    def box(self, lo, hi, mat, skip=(), tile=None, mats=None, atlas=None, uvoff=(0, 0)):
        """轴对齐盒子。skip：不要的面（'px','nx','py','ny','pz','nz'）。
        mats：按面覆盖材质；atlas：按面给图集矩形 {face: (mat, rect)}。"""
        lo = V(lo); hi = V(hi)
        x0, y0, z0 = min(lo.x, hi.x), min(lo.y, hi.y), min(lo.z, hi.z)
        x1, y1, z1 = max(lo.x, hi.x), max(lo.y, hi.y), max(lo.z, hi.z)
        F = {
            'px': ([(x1, y0, z0), (x1, y0, z1), (x1, y1, z1), (x1, y1, z0)], (1, 0, 0)),
            'nx': ([(x0, y0, z0), (x0, y1, z0), (x0, y1, z1), (x0, y0, z1)], (-1, 0, 0)),
            'py': ([(x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1)], (0, 1, 0)),
            'ny': ([(x0, y0, z0), (x0, y0, z1), (x1, y0, z1), (x1, y0, z0)], (0, -1, 0)),
            'pz': ([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], (0, 0, 1)),
            'nz': ([(x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (x1, y0, z0)], (0, 0, -1)),
        }
        for k, (pts, n) in F.items():
            if k in skip:
                continue
            if atlas and k in atlas:
                m, rect = atlas[k]
                c = sum((V(p) for p in pts), Vector()) / 4
                nn = V(n)
                r, u_ = frame_for_normal(nn)
                ext = [V(p) - c for p in pts]
                w = max(e.dot(r) for e in ext) * 2
                h = max(e.dot(u_) for e in ext) * 2
                self.quad_atlas(c, nn, w, h, m, rect)
                continue
            m = mats.get(k, mat) if mats else mat
            self.face(pts, m, normal=n, tile=tile, uvoff=uvoff)

    def obox(self, c, ax, ay, az, hx, hy, hz, mat, skip=(), tile=None):
        """任意朝向的盒子：中心 c，三个轴（单位向量），半尺寸。"""
        c = V(c); ax = V(ax).normalized(); ay = V(ay).normalized(); az = V(az).normalized()
        def P(i, j, k):
            return c + ax * (hx * i) + ay * (hy * j) + az * (hz * k)
        F = {
            'px': ([P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1)], ax),
            'nx': ([P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1)], -ax),
            'py': ([P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1)], ay),
            'ny': ([P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1)], -ay),
            'pz': ([P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1)], az),
            'nz': ([P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1)], -az),
        }
        for k, (pts, n) in F.items():
            if k in skip:
                continue
            self.face(pts, mat, normal=n, tile=tile)

    def beam(self, p0, p1, w, h=None, mat='tex_steel_dark', up=None, caps=False, tile=None, roll=0.0):
        """两点之间的方钢（w 宽、h 高）。默认不封端（端头一般埋在节点里）。"""
        p0 = V(p0); p1 = V(p1)
        h = w if h is None else h
        d = p1 - p0
        L = d.length
        if L < 1e-6:
            return
        az = d / L
        upv = V(up) if up is not None else UP
        if abs(az.dot(upv)) > 0.95:
            upv = Vector((0, 0, 1)) if abs(az.z) < 0.95 else Vector((1, 0, 0))
        ax = az.cross(upv).normalized()
        ay = ax.cross(az).normalized()
        if roll:
            ca, sa = math.cos(roll), math.sin(roll)
            ax, ay = ax * ca + ay * sa, ay * ca - ax * sa
        skip = () if caps else ('pz', 'nz')
        self.obox((p0 + p1) / 2, ax, ay, az, w / 2, h / 2, L / 2, mat, skip=skip, tile=tile)

    def ibeam(self, p0, p1, w, h, mat, up=None, t=None, caps=True):
        """简化工字钢：上下翼缘 + 腹板（12 个侧面）。"""
        p0 = V(p0); p1 = V(p1)
        d = (p1 - p0)
        L = d.length
        az = d / L
        upv = V(up) if up is not None else UP
        if abs(az.dot(upv)) > 0.95:
            upv = Vector((0, 0, 1))
        ax = az.cross(upv).normalized()
        ay = ax.cross(az).normalized()
        t = t if t is not None else max(0.02, h * 0.12)
        c = (p0 + p1) / 2
        sk = () if caps else ('pz', 'nz')
        self.obox(c + ay * (h / 2 - t / 2), ax, ay, az, w / 2, t / 2, L / 2, mat, skip=sk)
        self.obox(c - ay * (h / 2 - t / 2), ax, ay, az, w / 2, t / 2, L / 2, mat, skip=sk)
        self.obox(c, ax, ay, az, t / 2, h / 2 - t, L / 2, mat, skip=sk + ('py', 'ny'))

    # ------------------------------------------------------------ 圆柱 / 旋转体
    def cyl(self, c0, c1, r, segs, mat, caps=(True, True), smooth=True, r1=None,
            tile=None, phase=0.0, cap_mat=None, cap_rect=None, inner=False):
        """圆柱 / 圆台：从 c0 到 c1，半径 r（到 r1）。UV 绕圆周展开。"""
        c0 = V(c0); c1 = V(c1)
        r1 = r if r1 is None else r1
        d = c1 - c0
        L = d.length
        az = d / L
        ref = UP if abs(az.dot(UP)) < 0.9 else Vector((0, 0, 1))
        ax = az.cross(ref).normalized()
        ay = ax.cross(az).normalized()
        t = tile if tile is not None else TILE.get(mat, 1.0)
        ring0, ring1 = [], []
        for i in range(segs + 1):
            a = phase + 2 * math.pi * i / segs
            dirv = ax * math.cos(a) + ay * math.sin(a)
            ring0.append(c0 + dirv * r)
            ring1.append(c1 + dirv * r1)
        circ = 2 * math.pi * max(r, r1)
        for i in range(segs):
            u0 = circ * i / segs / t
            u1 = circ * (i + 1) / segs / t
            pts = [ring0[i], ring0[i + 1], ring1[i + 1], ring1[i]]
            mid = (ring0[i] + ring0[i + 1] + ring1[i] + ring1[i + 1]) / 4
            axis_pt = (c0 + c1) / 2
            outward = mid - axis_pt - az * (mid - axis_pt).dot(az)
            if inner:
                outward = -outward
            self.face(pts, mat, uvs=[(u0, 0), (u1, 0), (u1, L / t), (u0, L / t)],
                      normal=outward, smooth=smooth)
        cm = cap_mat or mat
        for ci, (cc, ring, nrm) in enumerate(((c0, ring0, -az), (c1, ring1, az))):
            if not caps[ci]:
                continue
            pts = ring[:segs]
            if cap_rect is not None:
                u0, v0, u1, v1 = cap_rect
                uvs = []
                for i in range(segs):
                    a = phase + 2 * math.pi * i / segs
                    uvs.append(((u0 + u1) / 2 + math.cos(a) * (u1 - u0) / 2,
                                (v0 + v1) / 2 + math.sin(a) * (v1 - v0) / 2))
                if ci == 0:
                    uvs = [(u0 + u1 - u, v) for u, v in uvs]
                self.face(pts, cm, uvs=uvs, normal=nrm)
            else:
                self.face(pts, cm, normal=nrm)

    def ring(self, c, axis, r_out, r_in, width, segs, mat, smooth=True, tile=None):
        """带孔圆环（法兰、导向套、手轮）：外圆柱 + 内圆柱 + 两个环面。"""
        c = V(c); az = V(axis).normalized()
        a0 = c - az * width / 2; a1 = c + az * width / 2
        self.cyl(a0, a1, r_out, segs, mat, caps=(False, False), smooth=smooth, tile=tile)
        self.cyl(a0, a1, r_in, segs, mat, caps=(False, False), smooth=smooth, tile=tile, inner=True)
        ref = UP if abs(az.dot(UP)) < 0.9 else Vector((0, 0, 1))
        ax = az.cross(ref).normalized(); ay = ax.cross(az).normalized()
        for cc, nrm in ((a0, -az), (a1, az)):
            for i in range(segs):
                a = 2 * math.pi * i / segs; b = 2 * math.pi * (i + 1) / segs
                da = ax * math.cos(a) + ay * math.sin(a); db = ax * math.cos(b) + ay * math.sin(b)
                self.face([cc + da * r_in, cc + db * r_in, cc + db * r_out, cc + da * r_out], mat,
                          normal=nrm, tile=tile)

    def revolve(self, base, axis, profile, segs, mat, smooth=True, tile=None, phase=0.0):
        """旋转体：profile = [(半径, 沿轴高度), ...]，从下往上。半径 0 的点收成尖。"""
        base = V(base); az = V(axis).normalized()
        ref = UP if abs(az.dot(UP)) < 0.9 else Vector((0, 0, 1))
        ax = az.cross(ref).normalized(); ay = ax.cross(az).normalized()
        t = tile if tile is not None else TILE.get(mat, 1.0)
        rings = []
        for (rr, hh) in profile:
            ring = []
            for i in range(segs + 1):
                a = phase + 2 * math.pi * i / segs
                ring.append(base + az * hh + (ax * math.cos(a) + ay * math.sin(a)) * rr)
            rings.append(ring)
        vacc = [0.0]
        for k in range(1, len(profile)):
            dr = profile[k][0] - profile[k - 1][0]; dh = profile[k][1] - profile[k - 1][1]
            vacc.append(vacc[-1] + math.hypot(dr, dh))
        rmax = max(p[0] for p in profile)
        for k in range(len(profile) - 1):
            for i in range(segs):
                a, b = rings[k][i], rings[k][i + 1]
                cc, dd = rings[k + 1][i + 1], rings[k + 1][i]
                u0 = 2 * math.pi * rmax * i / segs / t; u1 = 2 * math.pi * rmax * (i + 1) / segs / t
                v0 = vacc[k] / t; v1 = vacc[k + 1] / t
                mid = (a + b + cc + dd) / 4
                axp = base + az * (mid - base).dot(az)
                outward = mid - axp
                # 用相邻剖面点的法线方向：(dh, -dr) 在径向/轴向平面里
                dr = profile[k + 1][0] - profile[k][0]; dh = profile[k + 1][1] - profile[k][1]
                if outward.length > 1e-9:
                    rad = outward.normalized()
                    nrm = rad * dh - az * dr
                else:
                    nrm = -az * dr
                if profile[k][0] < 1e-6:
                    self.face([a, cc, dd], mat, uvs=[(u0, v0), (u1, v1), (u0, v1)], normal=nrm, smooth=smooth)
                elif profile[k + 1][0] < 1e-6:
                    self.face([a, b, dd], mat, uvs=[(u0, v0), (u1, v0), (u0, v1)], normal=nrm, smooth=smooth)
                else:
                    self.face([a, b, cc, dd], mat, uvs=[(u0, v0), (u1, v0), (u1, v1), (u0, v1)],
                              normal=nrm, smooth=smooth)

    # ------------------------------------------------------------ 挤出多边形
    def prism(self, poly, origin, ua, va, depth, mat, caps=(True, True), sides=True, tile=None,
              cap_mats=None):
        """把一个凸多边形（ua/va 平面上的 2D 点）沿 n = ua x va 方向挤出 depth。
        （n 按普通右手叉积算；两端都会加面，法线自动纠正。）"""
        o = V(origin); ua = V(ua).normalized(); va = V(va).normalized()
        n = ua.cross(va).normalized()
        P0 = [o + ua * x + va * y for x, y in poly]
        P1 = [p + n * depth for p in P0]
        cen = sum(P0, Vector()) / len(P0)
        if caps[0]:
            self.face(P0, (cap_mats or {}).get(0, mat), normal=-n, tile=tile)
        if caps[1]:
            self.face(P1, (cap_mats or {}).get(1, mat), normal=n, tile=tile)
        if sides:
            k = len(P0)
            for i in range(k):
                j = (i + 1) % k
                mid = (P0[i] + P0[j]) / 2
                out = mid - cen
                out = out - n * out.dot(n)
                self.face([P0[i], P0[j], P1[j], P1[i]], mat, normal=out, tile=tile)

    # ------------------------------------------------------------ 统计 / 变换
    def tris(self):
        return sum(len(f[0]) - 2 for f in self.faces)

    def bounds(self):
        xs = [p.x for f in self.faces for p in f[0]]
        ys = [p.y for f in self.faces for p in f[0]]
        zs = [p.z for f in self.faces for p in f[0]]
        return (min(xs), min(ys), min(zs)), (max(xs), max(ys), max(zs))

    def transformed(self, fn, other):
        """把 other 里的面变换（fn: Vector->Vector）后并进来。"""
        for pts, uvs, mat, sm in other.faces:
            np_ = [fn(p) for p in pts]
            # 变换可能是镜像，按变换前后的法线方向纠正
            n0 = (pts[1] - pts[0]).cross(pts[2] - pts[0])
            c0 = sum(pts, Vector()) / len(pts)
            tip = fn(c0 + n0.normalized() * 0.01) - fn(c0)
            n1 = (np_[1] - np_[0]).cross(np_[2] - np_[0])
            if n1.dot(tip) < 0:
                np_ = np_[::-1]; uvs = uvs[::-1]
            self.faces.append((np_, list(uvs), mat, sm))

    def merge(self, other, offset=(0, 0, 0), rot_y=0.0, scale=1.0):
        off = V(offset)
        ca, sa = math.cos(rot_y), math.sin(rot_y)
        def fn(p):
            q = p * scale
            # 绕 Unity Y 轴旋转（从上往下看顺时针为正，与 Unity 一致）
            return Vector((q.x * ca + q.z * sa, q.y, -q.x * sa + q.z * ca)) + off
        self.transformed(fn, other)


def to_blender(mesh, bpy, materials):
    """把 Mesh 写成一个 Blender 对象。materials: name -> bpy material。"""
    verts = []
    index = {}
    faces = []
    uvs = []
    mats = []
    smooth = []
    mat_names = []
    for pts, fuv, mat, sm in mesh.faces:
        idx = []
        for p in pts:
            b = (round(-p.x, 6), round(-p.z, 6), round(p.y, 6))
            if b not in index:
                index[b] = len(verts)
                verts.append(b)
            idx.append(index[b])
        # 镜像 -> 反转顶点顺序
        idx = idx[::-1]
        fuv = fuv[::-1]
        if len(set(idx)) < 3:
            continue
        if mat not in mat_names:
            mat_names.append(mat)
        faces.append(idx)
        uvs.append(fuv)
        mats.append(mat_names.index(mat))
        smooth.append(sm)
    me = bpy.data.meshes.new(mesh.name)
    me.from_pydata(verts, [], faces)
    me.update()
    uvl = me.uv_layers.new(name="UVMap")
    li = 0
    for poly, fuv in zip(me.polygons, uvs):
        for k in range(poly.loop_total):
            uvl.data[poly.loop_start + k].uv = fuv[k]
    for poly, mi, sm in zip(me.polygons, mats, smooth):
        poly.material_index = mi
        poly.use_smooth = sm
    for m in mat_names:
        me.materials.append(materials(m))
    obj = bpy.data.objects.new(mesh.name, me)
    return obj
