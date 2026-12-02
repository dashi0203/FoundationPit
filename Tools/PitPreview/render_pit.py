# 云端看坑壁的质感：只导入 PitPreview 的 OBJ（岩石 / 冰 / 雪），按 Unity 坐标放相机渲染几个视角。
# 用法：<bpy 的 python> render_pit.py -- <pit.obj> <输出目录> [视角,...] [宽x高] [采样数]
# 坐标换算同 render_layout.py：Unity (x, y, z) → Blender (−x, −z, y)。
# 注意：这是 Cycles 的写实预览，用来看形状和材质分布；游戏里是 PSX 着色器（顶点光照、没有高光、雾），观感会不同。
import bpy, sys, os, math
from mathutils import Vector

args = sys.argv[sys.argv.index('--') + 1:]
OBJ, OUT = args[0], args[1]
VIEWS = args[2].split(',') if len(args) > 2 and args[2] else None
RES_XY = tuple(int(v) for v in args[3].split('x')) if len(args) > 3 else (960, 540)
SAMPLES = int(args[4]) if len(args) > 4 else 24
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
TEX = os.path.join(ROOT, 'Assets', 'FoundationPit', 'Resources', 'FoundationPit', 'Textures')
os.makedirs(OUT, exist_ok=True)


def U(x, y, z):
    return Vector((-x, -z, y))


bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
bpy.ops.wm.obj_import(filepath=OBJ)
for o in bpy.context.selected_objects:
    o.scale.x = -1
# 额外的模型（比如 PitPreview --snow 导出的厚雪），环境变量 PIT_EXTRA，逗号分开
for extra in [p for p in os.environ.get('PIT_EXTRA', '').split(',') if p]:
    bpy.ops.wm.obj_import(filepath=extra)
    for o in bpy.context.selected_objects:
        o.scale.x = -1
        o.data.shade_smooth() if hasattr(o.data, 'shade_smooth') else None

# 材质：名字 = 贴图名，双线性采样，没有高光
for m in bpy.data.materials:
    base = m.name.split('.')[0]
    tex = os.path.join(TEX, base + '.png')
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes.get('Principled BSDF') or nt.nodes.new('ShaderNodeBsdfPrincipled')
    out = nt.nodes.get('Material Output')
    nt.links.new(bsdf.outputs[0], out.inputs[0])
    if os.path.exists(tex):
        img = nt.nodes.new('ShaderNodeTexImage')
        img.image = bpy.data.images.load(tex, check_existing=True)
        img.interpolation = 'Linear'
        nt.links.new(img.outputs['Color'], bsdf.inputs['Base Color'])
    bsdf.inputs['Roughness'].default_value = 1.0
    if base == 'tex_ice_wall':   # 冰：半透明（游戏里是 alpha 0.6 的混合）
        bsdf.inputs['Alpha'].default_value = 0.6
        if hasattr(m, 'surface_render_method'):
            m.surface_render_method = 'BLENDED'
    if 'Specular IOR Level' in bsdf.inputs:
        bsdf.inputs['Specular IOR Level'].default_value = 0.0

# 天光：阴天、偏冷；太阳很弱（暴风雪天）
w = bpy.data.worlds.new('w')
sc.world = w
w.use_nodes = True
bg = w.node_tree.nodes['Background']
bg.inputs[0].default_value = (0.62, 0.68, 0.78, 1)
bg.inputs[1].default_value = 1.4
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
sun.data.energy = 1.2
sun.data.angle = math.radians(12)
sun.rotation_euler = (math.radians(35), 0, math.radians(200))
sc.collection.objects.link(sun)

# 雾：体积散射太慢，用世界雾近似（Cycles 的 mist 只是通道），这里加一个很淡的体积立方体
fog_on = os.environ.get('PIT_FOG', '1') == '1'
if fog_on:
    bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, -70))
    cube = bpy.context.object
    cube.scale = (130, 130, 160)
    fm = bpy.data.materials.new('fog')
    fm.use_nodes = True
    nt = fm.node_tree
    nt.nodes.remove(nt.nodes['Principled BSDF'])
    vol = nt.nodes.new('ShaderNodeVolumePrincipled')
    vol.inputs['Color'].default_value = (0.75, 0.8, 0.88, 1)
    vol.inputs['Density'].default_value = 0.006
    nt.links.new(vol.outputs[0], nt.nodes['Material Output'].inputs['Volume'])
    cube.data.materials.append(fm)

sc.render.engine = 'CYCLES'
sc.cycles.samples = SAMPLES
sc.cycles.device = 'CPU'
sc.cycles.use_denoising = True
sc.cycles.max_bounces = 4
sc.cycles.volume_bounces = 0
sc.render.resolution_x, sc.render.resolution_y = RES_XY
sc.view_settings.view_transform = 'Standard'

cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
sc.collection.objects.link(cam)
sc.camera = cam
cam.data.clip_end = 1000

# 视角：(眼睛, 看向, 焦距 mm)，Unity 坐标
SHOTS = {
    'rim':       ((-36, 1.7, -8), (18, -22, 8), 20),       # 西沿看过去：冰檐、冰瀑、北边提升线
    'east_ice':  ((19, -20, -7), (31, -17, 2), 18),        # 东边大冰瀑旁边（冰和岩石衔接）
    'down_east': ((25.5, -5, -4), (29, -38, 3), 16),       # 从东壁上沿往下看
    'up':        ((-6, -48, -8), (12, 0, 14), 14),         # 45 m 处往上看坑口
    'melt':      ((-14, -50, 6), (-30, -52, -3), 20),      # 西壁消融带
    'deep':      ((6, -100, -10), (24, -96, -22), 20),     # 深处岩壁
    'south_rim': ((4, 1.8, -54), (0, -6, -24), 22),        # 南沿外面看雪檐
    'overview':  ((70, 60, -70), (0, -40, 0), 28),
    'north_mid': ((3, -36, 14), (0, -44, 32), 18),         # 正对北壁：B1、圈梁
    'north_deep': ((-4, -100, 16), (2, -106, 32), 18),     # 正对北壁深处：B3、圈梁、钢筋头
    'ring_west': ((-18, -90, 2), (-31, -92, -4), 22),      # 西壁深处的圈梁
    'bottom_up': ((4, -138, 6), (0, 0, 8), 16),            # 坑底往上看（收口连不连续、有没有平切口）
    'eave':      ((-20, -9, -11), (-27, 1, -14), 20),      # 冰檐下沿往上看（冰柱和老冰接得怎么样）
    'wall_up':   ((-23, -62, -13), (-28, -36, -16), 18),   # 沿西南壁往上看（岩块、冰的下沿）
    'rock_mid':  ((-20, -62, 10), (-29, -60, 14), 22),     # 西北壁 60 m 岩块近景（刺、薄板）
    'snow_trail': ((-47, 1.75, -15.5), (-36, 0.1, -6.5), 22),  # 坑口西边的厚雪 + 踩出来的路
    'rim_far':   ((-46, 2.0, -6), (30, -4, 10), 45),        # 西沿看对面的坑沿（长焦：冰檐前缘、雪翻过坑沿）
    'rim_near':  ((-38, 1.8, -20), (-26, -2.5, -18), 24),   # 站在坑沿往下看冰檐
}
# 深处加一盏"头灯"（跟着相机），不然 Cycles 里只有天光，60 m 以下全黑
lamp = bpy.data.objects.new('headlamp', bpy.data.lights.new('headlamp', 'POINT'))
lamp.data.energy = 6000
lamp.data.shadow_soft_size = 0.3
sc.collection.objects.link(lamp)
for v in (VIEWS or list(SHOTS)):
    eye, at, lens = SHOTS[v]
    cam.data.lens = lens
    cam.location = U(*eye)
    cam.rotation_euler = (U(*at) - U(*eye)).to_track_quat('-Z', 'Y').to_euler()
    lamp.location = U(eye[0], eye[1] + 0.5, eye[2])
    lamp.hide_render = eye[1] > -30
    sc.render.filepath = os.path.join(OUT, v + '.png')
    bpy.ops.render.render(write_still=True)
    print('rendered', v, flush=True)
