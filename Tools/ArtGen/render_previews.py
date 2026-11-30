"""检查 + 预览（Blender Python）。

用法：<blender-python> render_previews.py -- <Models 目录> <Textures 目录> <预览输出目录> [id ...]
1. 直接解析 FBX 二进制：顶点按 Unity 的读法换算（Unity = (-X, Y, Z)），量包围盒、数三角面、列材质；
   同时检查对象变换是不是单位变换（bake_space_transform 生效）。
2. 把 FBX 导回 Blender，按材质名去 Textures/ 找同名贴图（和 Unity 代码一样），Cycles 渲染 3/4 视角。
   背面按 Unity 的默认剔除处理成透明；环境变量 FP_BACKFACE=magenta 时背面涂成品红，用来查翻面。
结果写到 <预览目录>/{id}.png 和 _stats.json（原点投影位置给 make_docs.py 画标记用）。
"""
import json
import math
import os
import sys

import bpy
from bpy_extras.object_utils import world_to_camera_view
from mathutils import Vector

from io_scene_fbx import parse_fbx

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)


def fbx_stats(path):
    root, _ = parse_fbx.parse(path)
    objs = next(e for e in root.elems if e.id == b"Objects")
    xs, ys, zs = [], [], []
    tris = 0
    mats = []
    transforms = []
    for e in objs.elems:
        if e.id == b"Geometry":
            for c in e.elems:
                if c.id == b"Vertices":
                    v = c.props[0]
                    for i in range(0, len(v), 3):
                        xs.append(-v[i]); ys.append(v[i + 1]); zs.append(v[i + 2])
                if c.id == b"PolygonVertexIndex":
                    n = 0
                    for idx in c.props[0]:
                        n += 1
                        if idx < 0:
                            tris += n - 2
                            n = 0
        elif e.id == b"Material":
            mats.append(e.props[1].split(b"\x00")[0].decode())
        elif e.id == b"Model":
            for c in e.elems:
                if c.id == b"Properties70":
                    for p in c.elems:
                        name = p.props[0].decode()
                        if name in ("Lcl Translation", "Lcl Rotation", "Lcl Scaling"):
                            transforms.append((name, [round(float(x), 5) for x in p.props[4:7]]))
    ident = all((n == "Lcl Scaling" and v == [1, 1, 1]) or (n != "Lcl Scaling" and v == [0, 0, 0])
                for n, v in transforms)
    return {
        "min": [min(xs), min(ys), min(zs)], "max": [max(xs), max(ys), max(zs)],
        "size": [max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)],
        "tris": tris, "materials": sorted(set(mats)), "identity_transform": ident,
        "transforms": transforms,
    }


def setup_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 16
    try:
        sc.cycles.use_denoising = True
    except Exception:
        pass
    sc.render.resolution_x = 800
    sc.render.resolution_y = 600
    sc.render.film_transparent = False
    sc.view_settings.view_transform = "Standard"
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.30, 0.31, 0.33, 1)
    bg.inputs[1].default_value = 1.0
    return sc


def fix_materials(obj, tex_dir, backface):
    for slot in obj.material_slots:
        m = slot.material
        if m is None:
            continue
        m.use_nodes = True
        nt = m.node_tree
        for n in list(nt.nodes):
            nt.nodes.remove(n)
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        bsdf.inputs["Roughness"].default_value = 1.0
        for k in ("Specular IOR Level", "Specular"):
            if k in bsdf.inputs:
                bsdf.inputs[k].default_value = 0.0
        p = os.path.join(tex_dir, m.name + ".png")
        if os.path.exists(p):
            tn = nt.nodes.new("ShaderNodeTexImage")
            tn.image = bpy.data.images.load(p, check_existing=True)
            tn.interpolation = "Closest"
            nt.links.new(tn.outputs["Color"], bsdf.inputs["Base Color"])
        else:
            bsdf.inputs["Base Color"].default_value = (1, 0, 1, 1)
            print("!! 找不到贴图", m.name)
        geo = nt.nodes.new("ShaderNodeNewGeometry")
        mix = nt.nodes.new("ShaderNodeMixShader")
        if backface == "magenta":
            bk = nt.nodes.new("ShaderNodeEmission")
            bk.inputs["Color"].default_value = (1, 0, 1, 1)
        else:
            bk = nt.nodes.new("ShaderNodeBsdfTransparent")
        nt.links.new(geo.outputs["Backfacing"], mix.inputs[0])
        nt.links.new(bsdf.outputs[0], mix.inputs[1])
        nt.links.new(bk.outputs[0], mix.inputs[2])
        nt.links.new(mix.outputs[0], out.inputs["Surface"])


def U2B(x, y, z):
    return Vector((-x, -z, y))


def render(asset_id, fbx, tex_dir, out_dir, view=None, backface="cull"):
    sc = setup_scene()
    st = fbx_stats(fbx)
    bpy.ops.import_scene.fbx(filepath=fbx)
    objs = [o for o in sc.objects if o.type == "MESH"]
    for o in objs:
        fix_materials(o, tex_dir, backface)
    lo = Vector(st["min"]); hi = Vector(st["max"])
    cen_u = (lo + hi) / 2
    size = hi - lo
    rad = max(size.length / 2, 0.15)
    # 地面（灰色，略低于模型最低点）
    me = bpy.data.meshes.new("ground")
    g = max(rad * 6, 4)
    zb = lo.y - 0.002
    me.from_pydata([(-g, -g, zb), (g, -g, zb), (g, g, zb), (-g, g, zb)], [], [(0, 1, 2, 3)])
    gm = bpy.data.materials.new("ground")
    gm.use_nodes = True
    gb = next(n for n in gm.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    gb.inputs["Base Color"].default_value = (0.25, 0.26, 0.27, 1)
    gb.inputs["Roughness"].default_value = 1.0
    me.materials.append(gm)
    go = bpy.data.objects.new("ground", me)
    sc.collection.objects.link(go)
    # 灯：主光从左前上方，补光从右后
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 3.2
    sun.data.angle = math.radians(8)
    sun.rotation_euler = (math.radians(50), 0, math.radians(-35))
    sc.collection.objects.link(sun)
    fill = bpy.data.objects.new("fill", bpy.data.lights.new("fill", "SUN"))
    fill.data.energy = 0.8
    fill.rotation_euler = (math.radians(65), 0, math.radians(150))
    sc.collection.objects.link(fill)
    # 相机：3/4 视角，从模型右前上方看（Unity 方向 (0.8, 0.55, 1)）
    vdir = view or (0.8, 0.55, 1.0)
    d = U2B(*vdir).normalized()
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.lens = 50
    cam.data.sensor_width = 36
    sc.collection.objects.link(cam)
    sc.camera = cam
    c_b = U2B(cen_u.x, cen_u.y, cen_u.z)
    fov = 2 * math.atan(18 / 50 * 0.75)  # 竖直视角（4:3）
    dist = rad / math.sin(fov / 2) * 1.05
    cam.location = c_b + d * dist
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    cam.data.clip_start = max(0.01, dist * 0.01)
    cam.data.clip_end = dist * 10
    sc.render.filepath = os.path.join(out_dir, asset_id + ".png")
    bpy.ops.render.render(write_still=True)
    # 原点和三个轴（Unity +X 红、+Y 绿、+Z 蓝）在图上的位置
    L = max(0.25, rad * 0.25)
    pts = {}
    for k, p in (("o", (0, 0, 0)), ("x", (L, 0, 0)), ("y", (0, L, 0)), ("z", (0, 0, L))):
        q = world_to_camera_view(sc, cam, U2B(*p))
        pts[k] = [q.x * sc.render.resolution_x, (1 - q.y) * sc.render.resolution_y]
    st["origin_px"] = pts
    return st


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:]
    mdir, tdir, odir = argv[:3]
    ids = argv[3:]
    if not ids:
        ids = sorted(f[:-4] for f in os.listdir(mdir) if f.endswith(".fbx"))
    os.makedirs(odir, exist_ok=True)
    sp = os.path.join(odir, "_stats.json")
    stats = json.load(open(sp)) if os.path.exists(sp) else {}
    bf = os.environ.get("FP_BACKFACE", "cull")
    views = {}
    try:
        import assets
        from registry import ASSETS
        views = {k: v.get("view") for k, v in ASSETS.items()}
    except Exception:
        pass
    for a in ids:
        st = render(a, os.path.join(mdir, a + ".fbx"), tdir, odir, view=views.get(a), backface=bf)
        stats[a] = st
        print("[preview] %-22s size %.3f x %.3f x %.3f  min (%.3f, %.3f, %.3f)  tris %d  mats %s  ident %s" % (
            a, *st["size"], *st["min"], st["tris"], st["materials"], st["identity_transform"]))
    json.dump(stats, open(sp, "w"), indent=1, ensure_ascii=False)
