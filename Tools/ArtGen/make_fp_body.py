# 第一人称身体：把回收者模型（Art/Characters/Recycler/Recycler.blend，A 字姿势，高 1.8 m）切成 PS1 式的刚性分段。
# 不做蒙皮：每一段是独立的网格，原点放在它的关节上，层级 = 骨骼层级。Unity 侧（FirstPersonBody）直接转这些节点：
# 腿走路、手臂两段式 IK 去够控件。分段之间在关节处是切开的（PS1 角色就是这样），切口用面封上，弯曲时不会看穿。
#
# 用法：blender-python make_fp_body.py -- <Recycler.blend> <输出 fbx>
# 坐标（Blender）：Z 朝上，正面朝 −Y，+X 是角色的左手边（导出到 Unity 后 = −X……按导出约定，Unity 坐标 = (−x, z, −y)）。
import bpy, bmesh, sys, math
from mathutils import Vector

args = sys.argv[sys.argv.index('--') + 1:]
SRC, OUT = args[0], args[1]
bpy.ops.wm.open_mainfile(filepath=SRC)
src = [o for o in bpy.data.objects if o.type == 'MESH'][0]
src.data.transform(src.matrix_world)
src.matrix_world.identity()

# ---- 关节（量过模型以后定的，见会话记录） ----
NECK_Z = 1.52
J = {}
for side, s in (('L', 1), ('R', -1)):
    J['shoulder' + side] = Vector((0.205 * s, 0.07, 1.42))
    J['elbow' + side] = Vector((0.385 * s, 0.06, 1.18))
    J['wrist' + side] = Vector((0.555 * s, 0.05, 0.975))
    J['hip' + side] = Vector((0.10 * s, 0.03, 0.90))
    J['knee' + side] = Vector((0.12 * s, 0.05, 0.50))
    J['ankle' + side] = Vector((0.135 * s, 0.06, 0.12))
J['neck'] = Vector((0.0, 0.05, NECK_Z))
J['pelvis'] = Vector((0.0, 0.03, 0.92))


def arm_dir(side, a, b):
    return (J[b + side] - J[a + side]).normalized()


bm = bmesh.new()
bm.from_mesh(src.data)


def faces_where(pred):
    return [f for f in bm.faces if pred(f.calc_center_median())]


def bisect(faces, co, no):
    if not faces:
        return
    geom = list({e for f in faces for e in f.edges}) + faces + list({v for f in faces for v in f.verts})
    bmesh.ops.bisect_plane(bm, geom=geom, plane_co=co, plane_no=no, dist=1e-4)


def in_arm(c, side):
    s = 1 if side == 'L' else -1
    d = arm_dir(side, 'shoulder', 'wrist')
    rel = c - J['shoulder' + side]
    t = rel.dot(d)
    off = (rel - d * t).length  # 离手臂轴线的距离：腰包这种贴在身上、但正好在手臂方向上的东西不算手臂
    return c.x * s > 0.15 and c.z > 0.72 and t > 0.0 and off < 0.14


# 1. 头：颈部一刀（只切 |x| < 0.16 的面，免得碰到肩膀）
bisect(faces_where(lambda c: abs(c.x) < 0.16 and c.z > 1.35), J['neck'], Vector((0, 0, 1)))
# 2. 手臂：肩、肘、腕三刀，只切这条手臂的面
for side in ('L', 'R'):
    d = arm_dir(side, 'shoulder', 'wrist')
    s = 1 if side == 'L' else -1
    bisect(faces_where(lambda c: c.x * s > 0.12 and c.z > 0.72 and abs(c.x) > 0.12), J['shoulder' + side], d)
    for j in ('elbow', 'wrist'):
        bisect(faces_where(lambda c, side=side: in_arm(c, side)), J[j + side], d)
# 3. 腿：髋一刀（水平），左右分开（x = 0），膝、踝各一刀
bisect(faces_where(lambda c: abs(c.x) < 0.3 and c.z < 1.0), J['pelvis'] + Vector((0, 0, -0.02)), Vector((0, 0, 1)))
bisect(faces_where(lambda c: abs(c.x) < 0.3 and c.z < 0.9), Vector((0, 0, 0)), Vector((1, 0, 0)))
for side in ('L', 'R'):
    s = 1 if side == 'L' else -1
    for j in ('knee', 'ankle'):
        bisect(faces_where(lambda c, s=s: c.x * s > -0.01 and c.z < 0.9), J[j + side], Vector((0, 0, 1)))


def part_of(c):
    if c.z > NECK_Z and abs(c.x) < 0.2:
        return 'Head'
    for side in ('L', 'R'):
        if in_arm(c, side):
            d = arm_dir(side, 'shoulder', 'wrist')
            t = (c - J['shoulder' + side]).dot(d)
            te = (J['elbow' + side] - J['shoulder' + side]).dot(d)
            tw = (J['wrist' + side] - J['shoulder' + side]).dot(d)
            return ('UpperArm' if t < te else 'ForeArm' if t < tw else 'Hand') + '.' + side
    if c.z < 0.9 and abs(c.x) < 0.3:
        side = 'L' if c.x >= 0 else 'R'
        return ('Thigh' if c.z > J['knee' + side].z else 'Shin' if c.z > J['ankle' + side].z else 'Foot') + '.' + side
    return 'Torso'


PIVOT = {'Torso': J['pelvis'], 'Head': J['neck']}
PARENT = {'Torso': None, 'Head': 'Torso'}
for side in ('L', 'R'):
    PIVOT['UpperArm.' + side] = J['shoulder' + side]; PARENT['UpperArm.' + side] = 'Torso'
    PIVOT['ForeArm.' + side] = J['elbow' + side]; PARENT['ForeArm.' + side] = 'UpperArm.' + side
    PIVOT['Hand.' + side] = J['wrist' + side]; PARENT['Hand.' + side] = 'ForeArm.' + side
    PIVOT['Thigh.' + side] = J['hip' + side]; PARENT['Thigh.' + side] = 'Torso'
    PIVOT['Shin.' + side] = J['knee' + side]; PARENT['Shin.' + side] = 'Thigh.' + side
    PIVOT['Foot.' + side] = J['ankle' + side]; PARENT['Foot.' + side] = 'Shin.' + side

assign = {f.index: part_of(f.calc_center_median()) for f in bm.faces}
# 腰包是一块单独的网格（不和身体相连）：整块归到躯干，别被切到手臂或大腿上
bm.faces.ensure_lookup_table()
seen = set()
for f0 in bm.faces:
    if f0.index in seen:
        continue
    isl, stack = [], [f0]
    seen.add(f0.index)
    while stack:
        f = stack.pop()
        isl.append(f)
        for e in f.edges:
            for g in e.link_faces:
                if g.index not in seen:
                    seen.add(g.index)
                    stack.append(g)
    c = sum((f.calc_center_median() for f in isl), Vector()) / len(isl)
    if len(isl) < 40 and 0.12 < abs(c.x) < 0.3 and 0.8 < c.z < 1.05:  # 只认腰包（拇指的背面片在 |x| ≈ 0.67，不算）
        for f in isl:
            assign[f.index] = 'Torso'
        print('pouch island ->', len(isl), 'faces at', tuple(round(x, 2) for x in c))
bm.faces.ensure_lookup_table()
counts = {}
for p in assign.values():
    counts[p] = counts.get(p, 0) + 1
print('faces per part', counts)

mat = src.data.materials[0]
mat.name = 'tex_recycler'  # 材质名 = 贴图名（Textures/tex_recycler.png）
objs = {}
for part in PIVOT:
    b2 = bm.copy()
    b2.faces.ensure_lookup_table()
    kill = [f for f in b2.faces if assign.get(f.index) != part]
    bmesh.ops.delete(b2, geom=kill, context='FACES')
    bmesh.ops.delete(b2, geom=[v for v in b2.verts if not v.link_faces], context='VERTS')
    # 封住切口，弯曲时看不穿
    holes = [e for e in b2.edges if e.is_boundary]
    if holes:
        r = bmesh.ops.holes_fill(b2, edges=holes, sides=24)
        uvl = b2.loops.layers.uv.active
        for f in r['faces']:
            src_loop = next((l for v in f.verts for l in v.link_loops if l.face not in r['faces']), None)
            if src_loop is not None and uvl is not None:
                for l in f.loops:
                    l[uvl].uv = src_loop[uvl].uv.copy()
        bmesh.ops.triangulate(b2, faces=r['faces'])
    # 每段都是封闭的了：统一法线朝外（封口面的朝向是随机的；Unity 不画背面，朝内的面就是一个洞）
    bmesh.ops.recalc_face_normals(b2, faces=b2.faces)
    for v in b2.verts:
        v.co -= PIVOT[part]
    me = bpy.data.meshes.new(part)
    b2.to_mesh(me)
    b2.free()
    me.materials.append(mat)
    o = bpy.data.objects.new(part, me)
    bpy.context.scene.collection.objects.link(o)
    o.location = PIVOT[part]
    objs[part] = o

# FBX 里不做父子层级（带层级导出时，坐标轴换算会把子物体的偏移弄乱）：每段平级，原点 = 自己的关节。
# Unity 侧按名字重新搭层级（FirstPersonBody.Parent 表），保持世界位置不变。
bpy.context.view_layer.update()

bpy.data.objects.remove(src)
for o in objs.values():
    tris = sum(len(p.vertices) - 2 for p in o.data.polygons)
    print(f'{o.name:12s} pivot {tuple(round(x, 3) for x in PIVOT[o.name])} tris {tris}')

bpy.ops.export_scene.fbx(filepath=OUT, use_selection=False, object_types={'MESH'},
                         apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS', bake_space_transform=True,
                         axis_forward='-Z', axis_up='Y', path_mode='STRIP', mesh_smooth_type='FACE')
print('exported', OUT)
