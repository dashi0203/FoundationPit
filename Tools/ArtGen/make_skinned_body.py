# 带骨骼的蒙皮身体（2026-12-02，取代 make_fp_body.py 的刚性分段）：
#   回收者模型（Art/Characters/Recycler/Recycler.blend，A 字姿势，高 1.8 m，271 个顶点）
#   1. 在膝、肘、髋、肩各补一圈切线（低模弯起来不塌）；
#   2. 建人形骨架：Hips → Spine → Chest → Neck → Head；Chest → Clavicle → UpperArm → ForeArm → Hand；Hips → Thigh → Shin → Foot → Toe；
#   3. 权重自己算（不用自动热权重：腰包是不相连的一块，热权重常常失败）：按部位分好，再在关节两侧 ±几厘米平滑过渡；
#   4. 导出 Models/recycler_skinned.fbx（材质 tex_recycler）。Unity 侧 Game/SkinnedBody.cs 每帧用代码转骨骼（IK），不用动画状态机。
#   可选：-- <src.blend> <out.fbx> [预览图目录]  → 摆几个姿势（屈膝、屈肘、走路、攀爬）渲染出来检查权重。
# 坐标（Blender）：Z 朝上，正面朝 −Y，+X 是角色的左手边。
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix

args = sys.argv[sys.argv.index('--') + 1:]
SRC, OUT = args[0], args[1]
PREVIEW = args[2] if len(args) > 2 else None
bpy.ops.wm.open_mainfile(filepath=SRC)
for o in list(bpy.data.objects):
    if o.type != 'MESH':
        bpy.data.objects.remove(o, do_unlink=True)
src = [o for o in bpy.data.objects if o.type == 'MESH'][0]
src.data.transform(src.matrix_world)
src.matrix_world.identity()
src.name = 'RecyclerBody'

# ---- 关节（和 make_fp_body.py 一样，量过模型定的） ----
J = {}
for side, s in (('L', 1), ('R', -1)):
    J['shoulder' + side] = Vector((0.205 * s, 0.07, 1.42))
    J['elbow' + side] = Vector((0.385 * s, 0.06, 1.18))
    J['wrist' + side] = Vector((0.555 * s, 0.05, 0.975))
    J['hip' + side] = Vector((0.10 * s, 0.03, 0.90))
    J['knee' + side] = Vector((0.12 * s, 0.05, 0.50))
    J['ankle' + side] = Vector((0.135 * s, 0.06, 0.12))
    J['clav' + side] = Vector((0.05 * s, 0.06, 1.42))
J['neck'] = Vector((0.0, 0.05, 1.52))
J['pelvis'] = Vector((0.0, 0.03, 0.92))
J['spine'] = Vector((0.0, 0.04, 1.08))
J['chest'] = Vector((0.0, 0.045, 1.25))
J['headTop'] = Vector((0.0, 0.05, 1.80))
J['headBase'] = Vector((0.0, 0.05, 1.60))

me = src.data
# 脚尖：每只脚最前面的点
for side, s in (('L', 1), ('R', -1)):
    foot = [v.co for v in me.vertices if v.co.z < 0.1 and v.co.x * s > 0.02]
    ymin = min(c.y for c in foot)
    J['toe' + side] = Vector((J['ankle' + side].x, ymin + 0.03, 0.03))
    J['ball' + side] = Vector((J['ankle' + side].x, (ymin + J['ankle' + side].y) * 0.5 - 0.02, 0.04))

# ---- 1. 关节处补切线 ----
bm = bmesh.new()
bm.from_mesh(me)


def bisect_near(center, normal, radius):
    faces = [f for f in bm.faces if (f.calc_center_median() - center).length < radius]
    if not faces:
        return
    geom = list({e for f in faces for e in f.edges}) + faces + list({v for f in faces for v in f.verts})
    bmesh.ops.bisect_plane(bm, geom=geom, plane_co=center, plane_no=normal, dist=1e-4)


for side in ('L', 'R'):
    for a, b, c in (('hip', 'knee', 'ankle'), ('shoulder', 'elbow', 'wrist')):
        ja, jb, jc = J[a + side], J[b + side], J[c + side]
        n = ((jb - ja).normalized() + (jc - jb).normalized()).normalized()
        for off in (-0.035, 0.035):
            bisect_near(jb + n * off, n, 0.16)
    bisect_near(J['hip' + side] + Vector((0, 0, -0.05)), Vector((0, 0, 1)), 0.18)
    sh = J['shoulder' + side]
    bisect_near(sh, (J['elbow' + side] - sh).normalized(), 0.14)

# ---- 1b. 手指（2026-12-02：用户说别换模型，加环切，让手指卷起来握镐）----
#   原模型的手是摊开的解剖姿势（掌心朝前，手长约 0.19 m）。在指根（腕外 0.085 m）和指中（0.14 m）各切一圈，
#   后面加 Fingers1 / Fingers2 / Thumb 骨，Unity 里卷手指。握点在掌心前面、手指卷起来围住的地方。
GRIP, HANDF = {}, {}
for side, s_ in (('L', 1), ('R', -1)):
    wr, el = J['wrist' + side], J['elbow' + side]
    d = (wr - el).normalized()
    pn = Vector((0, -1, 0))
    pn = (pn - d * pn.dot(d)).normalized()           # 掌心朝前
    a = d.cross(pn).normalized()
    if a.x * s_ < 0:
        a = -a                                        # 拇指那边（A 字姿势里朝外上）
    for t in (0.085, 0.14):
        bisect_near(wr + d * t, d, 0.12)
    HANDF[side] = (d, pn, a)
    GRIP[side] = (wr + d * 0.075 + pn * 0.03, a)

bm.to_mesh(me)
bm.free()
me.update()
print('vertices after loops:', len(me.vertices))

# ---- 2. 骨架 ----
arm_data = bpy.data.armatures.new('RecyclerRig')
rig = bpy.data.objects.new('RecyclerRig', arm_data)
bpy.context.scene.collection.objects.link(rig)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode='EDIT')
eb = arm_data.edit_bones
FWD = Vector((0, -1, 0))   # 角色正面


def bone(name, head, tail, parent=None, roll_up=Vector((0, 0, 1))):
    b = eb.new(name)
    b.head, b.tail = head, tail
    if parent:
        b.parent = eb[parent]
        b.use_connect = False
    b.align_roll(roll_up)
    return b


bone('Hips', J['pelvis'], J['spine'], roll_up=FWD)
bone('Spine', J['spine'], J['chest'], 'Hips', FWD)
bone('Chest', J['chest'], J['neck'], 'Spine', FWD)
bone('Neck', J['neck'], J['headBase'], 'Chest', FWD)
bone('Head', J['headBase'], J['headTop'], 'Neck', FWD)
for side in ('L', 'R'):
    S = '_' + side
    bone('Clavicle' + S, J['clav' + side], J['shoulder' + side], 'Chest', FWD)
    bone('UpperArm' + S, J['shoulder' + side], J['elbow' + side], 'Clavicle' + S, FWD)
    bone('ForeArm' + S, J['elbow' + side], J['wrist' + side], 'UpperArm' + S, FWD)
    hand_dir = (J['wrist' + side] - J['elbow' + side]).normalized()
    bone('Hand' + S, J['wrist' + side], J['wrist' + side] + hand_dir * 0.1, 'ForeArm' + S, FWD)
    bone('Thigh' + S, J['hip' + side], J['knee' + side], 'Hips', FWD)
    bone('Shin' + S, J['knee' + side], J['ankle' + side], 'Thigh' + S, FWD)
    bone('Foot' + S, J['ankle' + side], J['ball' + side], 'Shin' + S, Vector((0, 0, 1)))
    bone('Toe' + S, J['ball' + side], J['toe' + side], 'Foot' + S, Vector((0, 0, 1)))
    # 手指：Fingers1（指根 → 指中）、Fingers2（指中 → 指尖）、Thumb（拇指根 → 拇指尖）
    d, pn, ax = HANDF[side]
    wr = J['wrist' + side]
    bone('Fingers1' + S, wr + d * 0.085, wr + d * 0.14, 'Hand' + S, pn)
    bone('Fingers2' + S, wr + d * 0.14, wr + d * 0.195, 'Fingers1' + S, pn)
    bone('Thumb' + S, wr + d * 0.03 + ax * 0.05 + pn * 0.01, wr + d * 0.09 + ax * 0.095 + pn * 0.06, 'Hand' + S, pn)
    # 握点标记（不带权重）：Grip 在拳头里握柄的洞中心，GripUp 在柄朝镐头那边 0.1 m —— Unity 用它们把冰镐固定在拳头里
    g, up = GRIP[side]
    hd = (J['wrist' + side] - J['elbow' + side]).normalized()
    bone('Grip' + S, g, g + hd * 0.04, 'Hand' + S, FWD)
    bone('GripUp' + S, g + up * 0.1, g + up * 0.1 + hd * 0.04, 'Grip' + S, FWD)
bpy.ops.object.mode_set(mode='OBJECT')

# ---- 3. 权重 ----
def smooth(a, b, v):
    t = max(0.0, min(1.0, (v - a) / (b - a)))
    return t * t * (3 - 2 * t)


def seg_t(p, a, b):
    d = b - a
    return (p - a).dot(d) / d.length_squared


def in_arm(c, side):
    s = 1 if side == 'L' else -1
    d = (J['wrist' + side] - J['shoulder' + side]).normalized()
    rel = c - J['shoulder' + side]
    t = rel.dot(d)
    off = (rel - d * t).length
    return c.x * s > 0.15 and c.z > 0.72 and t > -0.06 and off < 0.15


groups = {}
for b in arm_data.bones:
    groups[b.name] = src.vertex_groups.new(name=b.name)


def limb_weights(p, joints, bones, blend):
    """沿一串关节分段：每段一根骨头，关节两侧 ±blend（m）平滑过渡。"""
    w = {}
    # 落在哪一段：投影参数
    total = [0.0]
    for i in range(len(joints) - 1):
        total.append(total[-1] + (joints[i + 1] - joints[i]).length)
    # 沿链的弧长坐标
    best, bs = 1e9, 0.0
    for i in range(len(joints) - 1):
        a, b = joints[i], joints[i + 1]
        t = max(0.0, min(1.0, seg_t(p, a, b)))
        q = a + (b - a) * t
        dist = (p - q).length
        if dist < best:
            best, bs = dist, total[i] + (b - a).length * t
    # 每个关节处的过渡
    for i, name in enumerate(bones):
        lo = total[i] if i > 0 else -1e9
        hi = total[i + 1] if i + 1 < len(total) else 1e9
        wi = 1.0
        if i > 0:
            wi *= smooth(lo - blend, lo + blend, bs)
        if i + 1 < len(bones):
            wi *= 1.0 - smooth(hi - blend, hi + blend, bs)
        if wi > 1e-3:
            w[name] = wi
    return w


for v in me.vertices:
    c = v.co
    w = {}
    side = 'L' if c.x > 0 else 'R'
    S = '_' + side
    hand_t = (c - J['wrist' + side]).dot(HANDF[side][0]) if c.x * (1 if side == 'L' else -1) > 0.3 else -1
    if hand_t > 0.02:
        # 手：拇指（靠拇指那边、掌心那面的一片）给 Thumb；其余沿手指分 Hand / Fingers1 / Fingers2
        d, pn, ax = HANDF[side]
        rel = c - J['wrist' + side]
        if rel.dot(ax) > 0.075 and rel.dot(pn) > 0.015:
            k = smooth(0.03, 0.06, hand_t)
            w = {'Thumb' + S: k, 'Hand' + S: 1 - k}
        else:
            wr = J['wrist' + side]
            w = limb_weights(c, [wr, wr + d * 0.085, wr + d * 0.14, wr + d * 0.25], ['Hand' + S, 'Fingers1' + S, 'Fingers2' + S], 0.02)
    elif c.z > J['neck'].z - 0.02 and abs(c.x) < 0.16:
        w = limb_weights(c, [J['neck'], J['headBase'], J['headTop']], ['Neck', 'Head'], 0.03)
        k = smooth(J['neck'].z - 0.04, J['neck'].z + 0.02, c.z)   # 脖子根接胸
        w = {n: x * k for n, x in w.items()}
        w['Chest'] = w.get('Chest', 0) + (1 - k)
    elif in_arm(c, side):
        w = limb_weights(c, [J['clav' + side], J['shoulder' + side], J['elbow' + side], J['wrist' + side], J['wrist' + side] + (J['wrist' + side] - J['elbow' + side]).normalized() * 0.2],
                         ['Clavicle' + S, 'UpperArm' + S, 'ForeArm' + S, 'Hand' + S], 0.045)
        # 肩膀根部一部分跟胸走
        tsh = seg_t(c, J['clav' + side], J['shoulder' + side])
        kc = smooth(0.2, 0.9, tsh)
        if 'Clavicle' + S in w:
            cw = w.pop('Clavicle' + S)
            w['Chest'] = w.get('Chest', 0) + cw * (1 - kc)
            w['Clavicle' + S] = cw * kc
    elif c.z < J['hip' + side].z + 0.06 and abs(c.x) > 0.015:
        w = limb_weights(c, [J['hip' + side], J['knee' + side], J['ankle' + side], J['ball' + side], J['toe' + side]],
                         ['Thigh' + S, 'Shin' + S, 'Foot' + S, 'Toe' + S], 0.05)
        kh = smooth(J['hip' + side].z - 0.08, J['hip' + side].z + 0.06, c.z)   # 胯接骨盆
        w = {n: x * (1 - kh) for n, x in w.items()}
        w['Hips'] = w.get('Hips', 0) + kh
    else:
        w = limb_weights(c, [J['pelvis'] - Vector((0, 0, 0.2)), J['spine'], J['chest'], J['neck']], ['Hips', 'Spine', 'Chest'], 0.07)
    s_ = sum(w.values())
    for n, x in w.items():
        if x / s_ > 1e-3:
            groups[n].add([v.index], x / s_, 'REPLACE')

mod = src.modifiers.new('Armature', 'ARMATURE')
mod.object = rig
src.parent = rig
for m in me.materials:
    if m:
        m.name = 'tex_recycler'

# ---- 4. 导出 ----
bpy.ops.object.select_all(action='DESELECT')
rig.select_set(True)
src.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.fbx(filepath=OUT, use_selection=True, axis_forward='-Z', axis_up='Y', apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS', embed_textures=False,
                         add_leaf_bones=False, bake_anim=False, object_types={'ARMATURE', 'MESH'}, mesh_smooth_type='FACE',
                         use_armature_deform_only=True, path_mode='STRIP')
print('exported', OUT, len(me.vertices), 'vertices', len(arm_data.bones), 'bones')

# ---- 可选：摆姿势渲染检查 ----
if PREVIEW:
    os.makedirs(PREVIEW, exist_ok=True)
    tex = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'Assets', 'FoundationPit', 'Resources', 'FoundationPit', 'Textures', 'tex_recycler.png')
    mat = me.materials[0] if me.materials else bpy.data.materials.new('tex_recycler')
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get('Principled BSDF')
    if os.path.exists(tex):
        img = nt.nodes.new('ShaderNodeTexImage')
        img.image = bpy.data.images.load(tex)
        nt.links.new(img.outputs['Color'], bsdf.inputs['Base Color'])
    bsdf.inputs['Roughness'].default_value = 1
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.samples = 16
    sc.render.resolution_x, sc.render.resolution_y = 640, 720
    w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
    w.node_tree.nodes['Background'].inputs[0].default_value = (0.8, 0.82, 0.86, 1)
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sun.data.energy = 3
    sun.rotation_euler = (math.radians(50), 0, math.radians(-30)); sc.collection.objects.link(sun)
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.lens = 50

    def pose(spec):
        bpy.context.view_layer.objects.active = rig
        bpy.ops.object.mode_set(mode='POSE')
        for pb in rig.pose.bones:
            pb.rotation_mode = 'XYZ'
            pb.rotation_euler = (0, 0, 0)
        for name, (rx, ry, rz) in spec.items():
            rig.pose.bones[name].rotation_euler = (math.radians(rx), math.radians(ry), math.radians(rz))
        bpy.ops.object.mode_set(mode='OBJECT')

    # 骨骼的 roll 对齐了正面（局部 Z 朝角色前方 −Y，局部 Y 沿骨头），所以局部 X 朝角色的右边，
    # 绕局部 X 转正角度 = 骨头的末端往前摆：大腿往前抬 = 正，小腿往后折（屈膝）= 负，前臂往前弯（屈肘）= 正。
    # （2026-12-02 修：之前符号全反了，预览里膝盖、手肘都是反曲的）
    POSES = {
        'rest': {},
        'knee_elbow': {'Thigh_L': (50, 0, 0), 'Shin_L': (-80, 0, 0), 'UpperArm_R': (40, 0, 0), 'ForeArm_R': (90, 0, 0)},
        'walk': {'Thigh_L': (30, 0, 0), 'Shin_L': (-10, 0, 0), 'Thigh_R': (-20, 0, 0), 'Shin_R': (-45, 0, 0), 'Foot_R': (15, 0, 0),
                 'UpperArm_L': (-20, 0, 0), 'UpperArm_R': (25, 0, 0), 'ForeArm_R': (30, 0, 0)},
        'climb': {'UpperArm_L': (150, 0, 0), 'ForeArm_L': (40, 0, 0), 'UpperArm_R': (120, 0, 0), 'ForeArm_R': (70, 0, 0),
                  'Thigh_L': (60, 0, 0), 'Shin_L': (-90, 0, 0), 'Thigh_R': (20, 0, 0), 'Shin_R': (-40, 0, 0), 'Spine': (10, 0, 0)},
    }
    for name, spec in POSES.items():
        pose(spec)
        for view, loc in (('side', (2.8, 0.0, 1.0)), ('front', (0.6, -2.8, 1.0))):
            cam.location = loc
            cam.rotation_euler = (Vector((0, 0, 0.95)) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
            sc.render.filepath = os.path.join(PREVIEW, f'{name}_{view}.png')
            bpy.ops.render.render(write_still=True)
    print('previews in', PREVIEW)
