# 云端布局预览：把体素大坑（PitPreview 导出的 OBJ）和美术模型按 Unity 代码里的坐标摆进 Blender，渲染几个视角。
# 用法：blender-python render_layout.py -- <pit.obj> <输出目录> [视角,...]
# 坐标换算：Unity (x, y, z) → Blender (−x, −z, y)；Unity 绕 Y 转 θ → Blender 绕 Z 转 −θ。
import bpy, sys, os, math
from mathutils import Vector

args = sys.argv[sys.argv.index('--') + 1:]
OBJ, OUT = args[0], args[1]
VIEWS = args[2].split(',') if len(args) > 2 else ['overview', 'rim', 'b1', 'up']
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
RES = os.path.join(ROOT, 'Assets', 'FoundationPit', 'Resources', 'FoundationPit')
os.makedirs(OUT, exist_ok=True)


def U(x, y, z):
    return Vector((-x, -z, y))


bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene

# ---- 体素坑 ----
bpy.ops.wm.obj_import(filepath=OBJ)
pit = bpy.context.selected_objects[0]
pit.scale.x = -1  # OBJ 导入是 (x, −z, y)，再镜像 x 才和 FBX 的换算一致

# ---- 模型 ----
def place(id_, ux, uy, uz, yaw=0.0):
    p = os.path.join(RES, 'Models', id_ + '.fbx')
    if not os.path.exists(p):
        print('missing model', id_)
        return None
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=p)
    new = [o for o in bpy.data.objects if o not in before]
    roots = [o for o in new if o.parent is None]
    for o in roots:
        o.location = U(ux, uy, uz) + o.location
        o.rotation_euler.z += math.radians(-yaw)
    return roots

HZ = 27.0
place('headframe', 0, 0, HZ)
place('winch_house', 0, 0, 47, 180)
for name, d in [('base', 12), ('b1', 40), ('b2', 75), ('b3', 110), ('core', 145)]:
    if name != 'b2':
        place('landing', 0, -d, 30, 180)
place('platform', 0, -40.0, HZ)
for id_, x, z, yaw in [('ration_station', 56, 48, -90), ('capital_truck', 64, 28, 0), ('apartment_block', 100, 62, -90),
                       ('boiler_house', 74, 88, 180), ('player_house', 44, 70, -90), ('slogan_board', 0, -60, 0), ('slogan_board', 53, 2, -90)]:
    place(id_, x, 0, z, yaw)

# 钢缆 / 稳绳（简单的细圆柱）
def rope(a, b, r=0.03):
    a, b = Vector(a), Vector(b)
    d = b - a
    bpy.ops.mesh.primitive_cylinder_add(radius=r, depth=d.length, location=(a + b) / 2, vertices=6)
    o = bpy.context.object
    o.rotation_euler = d.to_track_quat('Z', 'Y').to_euler()
    o.data.materials.append(mat_solid('rope', (0.15, 0.15, 0.15)))

_solid = {}
def mat_solid(name, c):
    if name in _solid:
        return _solid[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    m.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (*c, 1)
    m.node_tree.nodes['Principled BSDF'].inputs['Roughness'].default_value = 1
    _solid[name] = m
    return m

for cx, cz in [(1.5, 1.5), (-1.5, 1.5), (-1.5, -1.5), (1.5, -1.5)]:
    rope(U(cx, 22.2, HZ + cz), U(cx, -40 + 1.1, HZ + cz))
for gx in (1.75, -1.75):
    rope(U(gx, 22.4, HZ), U(gx, -149, HZ), 0.025)

# 毒气面（傍晚 21:00 大约在 114 m）
bpy.ops.mesh.primitive_circle_add(radius=31, fill_type='NGON', location=U(0, -114, 0), vertices=48)
gas = bpy.context.object
gm = bpy.data.materials.new('gas')
gm.use_nodes = True
nt = gm.node_tree
bsdf = nt.nodes['Principled BSDF']
bsdf.inputs['Base Color'].default_value = (0.5, 0.6, 0.18, 1)
bsdf.inputs['Alpha'].default_value = 0.75
gas.data.materials.append(gm)

# 地面（坑外）
import bmesh
gm_ = bpy.data.meshes.new('ground')
bm = bmesh.new()
segs = 64
inner, outer = [], []
for i in range(segs):
    a = i / segs * math.pi * 2
    inner.append(bm.verts.new(U(math.cos(a) * 52, -0.02, math.sin(a) * 52)))
    outer.append(bm.verts.new(U(math.cos(a) * 300, -0.02, math.sin(a) * 300)))
for i in range(segs):
    j = (i + 1) % segs
    bm.faces.new((inner[i], inner[j], outer[j], outer[i]))
bm.to_mesh(gm_)
ground = bpy.data.objects.new('ground', gm_)
sc.collection.objects.link(ground)
ground.data.uv_layers.new()
for poly in ground.data.polygons:
    for li in poly.loop_indices:
        v = ground.data.vertices[ground.data.loops[li].vertex_index].co
        ground.data.uv_layers[0].data[li].uv = (v.x / 600 + 0.5, v.y / 600 + 0.5)

# ---- 贴图：材质名 = 贴图名 ----
for m in bpy.data.materials:
    tex = os.path.join(RES, 'Textures', m.name.split('.')[0] + '.png')
    if not os.path.exists(tex):
        continue
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes.get('Principled BSDF') or nt.nodes.new('ShaderNodeBsdfPrincipled')
    img = nt.nodes.new('ShaderNodeTexImage')
    img.image = bpy.data.images.load(tex, check_existing=True)
    img.interpolation = 'Closest'
    nt.links.new(img.outputs['Color'], bsdf.inputs['Base Color'])
    bsdf.inputs['Roughness'].default_value = 1
    if 'Specular IOR Level' in bsdf.inputs:
        bsdf.inputs['Specular IOR Level'].default_value = 0
snow = bpy.data.materials.new('ground_snow')
snow.use_nodes = True
img = snow.node_tree.nodes.new('ShaderNodeTexImage')
sp = os.path.join(RES, 'Textures', 'tex_snow.png')
if os.path.exists(sp):
    img.image = bpy.data.images.load(sp)
    img.interpolation = 'Closest'
    mapping = snow.node_tree.nodes.new('ShaderNodeMapping')
    coord = snow.node_tree.nodes.new('ShaderNodeTexCoord')
    mapping.inputs['Scale'].default_value = (150, 150, 1)
    snow.node_tree.links.new(coord.outputs['UV'], mapping.inputs['Vector'])
    snow.node_tree.links.new(mapping.outputs['Vector'], img.inputs['Vector'])
    snow.node_tree.links.new(img.outputs['Color'], snow.node_tree.nodes['Principled BSDF'].inputs['Base Color'])
ground.data.materials.append(snow)

# ---- 灯光 ----
w = bpy.data.worlds.new('w')
sc.world = w
w.use_nodes = True
w.node_tree.nodes['Background'].inputs[0].default_value = (0.55, 0.58, 0.64, 1)
w.node_tree.nodes['Background'].inputs[1].default_value = 1.2
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
sun.data.energy = 2.0
sun.rotation_euler = (math.radians(50), 0, math.radians(30))
sc.collection.objects.link(sun)
for d in (12, 40, 75, 110):
    l = bpy.data.objects.new('lamp', bpy.data.lights.new('lamp', 'POINT'))
    l.data.energy = 800
    l.location = U(0, -d + 2.5, 28)
    sc.collection.objects.link(l)

sc.render.engine = 'CYCLES'
sc.cycles.samples = 24
sc.cycles.device = 'CPU'
sc.render.resolution_x = 960
sc.render.resolution_y = 540
sc.view_settings.view_transform = 'Standard'

cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
sc.collection.objects.link(cam)
sc.camera = cam
cam.data.lens = 22
cam.data.clip_end = 2000

SHOTS = {
    'overview': ((55, 45, -50), (0, -55, 12)),
    'rim': ((3.5, 1.7, 31.2), (0, -45, 24)),
    'headframe': ((28, 9, 52), (0, 9, 30)),
    'b1': ((3.2, -38.2, 23.4), (0, -39.4, 29)),
    'up': ((-12, -105, 8), (0, -10, 27)),
    'town': ((30, 6, 30), (60, 2, 50)),
}
for v in VIEWS:
    eye, at = SHOTS[v]
    cam.location = U(*eye)
    cam.rotation_euler = (U(*at) - U(*eye)).to_track_quat('-Z', 'Y').to_euler()
    sc.render.filepath = os.path.join(OUT, v + '.png')
    bpy.ops.render.render(write_still=True)
    print('rendered', v)
