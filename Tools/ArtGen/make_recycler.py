"""recycler_idle：用 Art/Characters/Recycler/Recycler.blend 改出手臂垂下的站姿（直接改顶点，不用骨骼）。

用法：<blender-python> make_recycler.py -- <Models 输出目录> <Textures 目录>
做法：以肩关节为轴（绕前后方向的轴）把手臂往下转 ARM_DROP 度。手臂顶点用一个过腋窝的分割面挑出来，
分割面附近（肩膀、腋窝）的顶点按距离平滑过渡，避免撕裂。材质改名为 tex_recycler（贴图 256 px）。
"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "..", "..", "Art", "Characters", "Recycler", "Recycler.blend")
ARM_DROP = 33.0        # 原来手臂大约在水平以下 45°，再往下转 33° -> 约 78°
PIVOT = (0.19, 0.03, 1.39)     # 肩关节（Blender 坐标，右侧；左侧 x 取反）
ARMPIT = (0.235, 1.25)         # 分割面经过的点（x, z）
NORMAL = (1.0, 0.3)            # 分割面法线（xz 平面内，指向手臂一侧）


def smoothstep(a, b, x):
    t = min(1.0, max(0.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def main(out_dir, tex_dir):
    bpy.ops.wm.open_mainfile(filepath=SRC)
    obj = next(o for o in bpy.data.objects if o.type == "MESH")
    me = obj.data
    nx, nz = NORMAL
    ln = math.hypot(nx, nz)
    nx, nz = nx / ln, nz / ln
    moved = 0
    for v in me.vertices:
        p = obj.matrix_world @ v.co
        side = 1 if p.x > 0 else -1
        ax = abs(p.x)
        s = (ax - ARMPIT[0]) * nx + (p.z - ARMPIT[1]) * nz
        w = smoothstep(-0.03, 0.07, s)
        if p.z < 0.6:
            w = 0.0
        if w <= 0:
            continue
        piv = Vector((side * PIVOT[0], PIVOT[1], PIVOT[2]))
        ang = math.radians(ARM_DROP) * w * side
        R = Matrix.Rotation(ang, 4, "Y")
        q = piv + (R @ (p - piv).to_4d()).to_3d()
        v.co = obj.matrix_world.inverted() @ q
        moved += 1
    me.update()
    obj.name = "recycler_idle"
    me.name = "recycler_idle"
    mat = me.materials[0]
    mat.name = "tex_recycler"
    for n in mat.node_tree.nodes:
        if n.type == "TEX_IMAGE":
            n.image = bpy.data.images.load(os.path.join(tex_dir, "tex_recycler.png"), check_existing=True)
            n.interpolation = "Closest"
        if n.type == "BSDF_PRINCIPLED":
            n.inputs["Roughness"].default_value = 1.0
            for k in ("Specular IOR Level", "Specular"):
                if k in n.inputs:
                    n.inputs[k].default_value = 0.0
    vs = [obj.matrix_world @ v.co for v in me.vertices]
    print("[model] recycler_idle  moved %d verts  tris %d  x[%.3f, %.3f] z[%.3f, %.3f]" % (
        moved, sum(len(p.vertices) - 2 for p in me.polygons),
        min(v.x for v in vs), max(v.x for v in vs), min(v.z for v in vs), max(v.z for v in vs)))
    for o in list(bpy.data.objects):
        if o is not obj:
            bpy.data.objects.remove(o)
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(out_dir, "recycler_idle.fbx"), use_selection=False, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True,
        axis_forward="-Z", axis_up="Y", path_mode="STRIP", embed_textures=False,
        mesh_smooth_type="FACE", add_leaf_bones=False)


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:]
    main(argv[0], argv[1])
