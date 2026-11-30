"""建模 + 导出 FBX（Blender Python）。

用法：<blender-python> build_models.py -- <Models 输出目录> <Textures 目录> [id ...]
不给 id 就导出全部。每个资产一个对象，材质名 = 贴图文件名（不含 .png），不嵌贴图。
"""
import os
import sys

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import fpmesh  # noqa: E402
from texdefs import TEX  # noqa: E402
import assets  # noqa: E402

for k, (w, h, t) in TEX.items():
    if t:
        fpmesh.TILE[k] = t


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_material(name, tex_dir):
    if name not in TEX:
        raise KeyError("材质 %s 没有对应的贴图（texdefs.TEX）" % name)
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Roughness"].default_value = 1.0
    for k in ("Specular IOR Level", "Specular"):
        if k in bsdf.inputs:
            bsdf.inputs[k].default_value = 0.0
    p = os.path.join(tex_dir, name + ".png")
    if os.path.exists(p):
        img = bpy.data.images.load(p, check_existing=True)
        tn = nt.nodes.new("ShaderNodeTexImage")
        tn.image = img
        tn.interpolation = "Closest"
        nt.links.new(tn.outputs["Color"], bsdf.inputs["Base Color"])
    return m


def export(asset_id, out_dir, tex_dir):
    reset_scene()
    mesh = assets.build(asset_id)
    obj = fpmesh.to_blender(mesh, bpy, lambda n: make_material(n, tex_dir))
    obj.name = asset_id
    obj.data.name = asset_id
    bpy.context.scene.collection.objects.link(obj)
    path = os.path.join(out_dir, asset_id + ".fbx")
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=False, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True,
        axis_forward="-Z", axis_up="Y", path_mode="STRIP", embed_textures=False,
        mesh_smooth_type="FACE", use_mesh_modifiers=False, add_leaf_bones=False, use_custom_props=False)
    lo, hi = mesh.bounds()
    print("[model] %-24s tris %5d  mats %s  bounds x[%.3f, %.3f] y[%.3f, %.3f] z[%.3f, %.3f]" % (
        asset_id, mesh.tris(), sorted(set(f[2] for f in mesh.faces)), lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:]
    out_dir, tex_dir = argv[0], argv[1]
    ids = argv[2:] or list(assets.ASSETS)
    os.makedirs(out_dir, exist_ok=True)
    for a in ids:
        export(a, out_dir, tex_dir)
