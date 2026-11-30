"""量关键点（Blender Python）：把导出的 FBX 重新导入，按 Unity 坐标量出代码直接用到的那些位置。

用法：<blender-python> check_keypoints.py -- <Models 目录> <预览输出目录>
结果打印出来，同时写到 <预览目录>/_keypoints.json（make_docs.py 把它写进 ArtPreview/README.md）。
坐标一律是模型局部的 Unity 坐标（x 右、y 上、z 前，m），由 Blender 坐标换算：Unity = (-x, z, -y)。
"""
import json
import os
import sys

import bpy


def load(path):
    """FBX -> [(Unity 顶点列表, 材质名, Unity 法线)]。"""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    out = []
    for o in bpy.context.scene.objects:
        if o.type != "MESH":
            continue
        M = o.matrix_world
        N = M.to_3x3()
        me = o.data
        for p in me.polygons:
            pts = [M @ me.vertices[i].co for i in p.vertices]
            n = (N @ p.normal).normalized()
            mat = o.material_slots[p.material_index].material.name if o.material_slots else None
            out.append(([(-q.x, q.z, -q.y) for q in pts], mat, (-n.x, n.z, -n.y)))
    return out


def bbox(F):
    P = [p for f in F for p in f[0]]
    if not P:
        return None
    return [[round(min(p[i] for p in P), 3) for i in range(3)], [round(max(p[i] for p in P), 3) for i in range(3)]]


def center(b):
    return [round((b[0][i] + b[1][i]) / 2, 3) for i in range(3)]


def inside(f, lo, hi):
    return all(all(lo[i] - 1e-6 <= p[i] <= hi[i] + 1e-6 for i in range(3)) for p in f[0])


def fcen(f):
    n = len(f[0])
    return [sum(p[i] for p in f[0]) / n for i in range(3)]


def coverage(F, axis):
    """一组面在某个轴上覆盖的区间（合并相邻的）。"""
    iv = sorted((min(p[axis] for p in f[0]), max(p[axis] for p in f[0])) for f in F)
    mg = []
    for a, b in iv:
        if mg and a <= mg[-1][1] + 1e-4:
            mg[-1][1] = max(mg[-1][1], b)
        else:
            mg.append([a, b])
    return [[round(a, 3), round(b, 3)] for a, b in mg]


def platform(F):
    r = {"bounds": bbox(F)}
    deck = [f for f in F if f[1] == "tex_platform_deck"]
    r["deck_top"] = bbox(deck)
    front = [f for f in F if inside(f, (-2, -0.001, 1.4), (2, 1.2, 1.6))]
    r["front_rail_x_coverage"] = coverage(front, 0)
    lugs = {}
    for sx in (-1, 1):
        for sz in (-1, 1):
            L = [f for f in F if f[1] == "tex_steel_dark" and
                 inside(f, (sx * 1.5 - 0.09, 1.045, sz * 1.5 - 0.09), (sx * 1.5 + 0.09, 1.2, sz * 1.5 + 0.09))]
            lugs["%+d,%+d" % (sx, sz)] = center(bbox(L))
    r["lug_centers"] = lugs
    g = {}
    for sx in (-1, 1):
        G = [f for f in F if inside(f, (sx * 1.75 - 0.2, 0.0, -0.2), (sx * 1.75 + 0.2, 0.6, 0.2)) and abs(fcen(f)[0]) > 1.6]
        g["%+d" % sx] = center(bbox(G))
    r["guide_sleeve_centers"] = g
    return r


def landing(F):
    r = {"bounds": bbox(F)}
    r["concrete_frame"] = bbox([f for f in F if f[1] == "tex_concrete_old"])
    walk = [f for f in F if f[2][1] > 0.9 and inside(f, (-1.6, -0.3, 0.0), (1.6, 0.05, 1.5))]
    r["walkway_top"] = bbox(walk)
    r["frame_front_z"] = sorted(set(round(p[2], 3) for f in F if f[1] == "tex_concrete_old" and f[2][2] > 0.9 for p in f[0]))
    op = [f for f in F if f[1] == "tex_concrete_old" and abs(f[2][0]) > 0.9 and abs(fcen(f)[0]) < 1.6]
    r["opening_x"] = sorted(set(round(p[0], 3) for f in op for p in f[0]))
    top = [f for f in F if f[1] == "tex_concrete_old" and f[2][1] < -0.9 and abs(fcen(f)[0]) < 1.6]
    r["opening_top_y"] = sorted(set(round(p[1], 3) for f in top for p in f[0]))
    return r


def headframe(F):
    r = {"bounds": bbox(F)}
    seats = {}
    for zc in (-1.05, 1.95):
        for sx in (-1, 1):
            # 轴承座 = y 22.19–22.31 的小块，两块中点就是轮轴中心
            B = [f for f in F if all(min(sx * 1.0, sx * 2.0) <= p[0] <= max(sx * 1.0, sx * 2.0) and 22.18 <= p[1] <= 22.32
                                     and zc - 0.2 <= p[2] <= zc + 0.2 for p in f[0])]
            seats["%+.1f,%+.2f" % (sx * 1.5, zc)] = {"bearing_bbox": bbox(B), "axle_center": center(bbox(B))}
    r["rope_sheave_seats"] = seats
    gs = {}
    for sx in (-1, 1):
        B = [f for f in F if all(min(sx * 1.6, sx * 2.25) <= p[0] <= max(sx * 1.6, sx * 2.25) and 22.33 <= p[1] <= 22.47
                                 and -0.15 <= p[2] <= 0.15 for p in f[0])]
        gs["%+d" % sx] = bbox(B)
    r["guide_sheave_brackets"] = gs
    tops = [f for f in F if f[2][1] > 0.9 and abs(fcen(f)[0]) < 2.5 and -2.2 < fcen(f)[2] < 2.8 and 21.0 < fcen(f)[1] < 22.1]
    r["sheave_beam_top_y"] = sorted(set(round(fcen(f)[1], 3) for f in tops))
    r["foundations"] = bbox([f for f in F if f[1] == "tex_concrete_old"])
    return r


def winch_house(F):
    r = {"bounds": bbox(F)}
    br = [f for f in F if f[1] == "tex_brick" and f[2][2] > 0.9]
    r["front_wall_z"] = round(max(p[2] for f in br for p in f[0]), 3)
    d = {}
    for x in (-3, -1, 1, 3):
        D = [f for f in F if inside(f, (x - 0.62, 0.6, -3.75), (x + 0.62, 2.05, -2.25)) and f[1] == "tex_steel_dark"]
        b = bbox(D)
        d["%+d" % x] = {"bbox": b, "center": center(b)}
    r["drums"] = d
    sl = [f for f in F if f[1] == "tex_corrugated_rust" and f[2][2] > 0.9 and abs(fcen(f)[0]) < 5 and 1.5 < fcen(f)[1] < 4.0]
    ys = sorted(set(round(p[1], 3) for f in sl for p in f[0]))
    xs = sorted(set(round(p[0], 3) for f in sl for p in f[0]))
    r["front_slot"] = {"x": [x for x in xs if abs(abs(x) - 4.5) < 0.01], "y": [y for y in ys if 2.1 < y < 3.1]}
    return r


def ration_station(F):
    r = {"bounds": bbox(F)}
    rv = [f for f in F if f[1] == "tex_concrete_old" and abs(fcen(f)[0]) < 0.7 and 0.9 < fcen(f)[1] < 2.0 and fcen(f)[2] > 2.6]
    r["hatch_opening"] = bbox(rv)
    h = [f for f in F if f[1] == "tex_atlas_building" and f[2][2] > 0.9 and abs(fcen(f)[0]) < 0.7 and fcen(f)[1] < 2.0]
    r["hatch_glow_quad"] = bbox(h)
    r["counter"] = bbox([f for f in F if inside(f, (-1, 0.95, 2.95), (1, 1.1, 3.5)) and f[1] == "tex_steel_dark"])
    r["counter_snow"] = bbox([f for f in F if inside(f, (-1, 1.0, 2.95), (1, 1.1, 3.5)) and f[1] == "tex_snow"])
    r["sign"] = bbox([f for f in F if f[1] == "tex_atlas_building" and f[2][2] > 0.9 and fcen(f)[1] > 2.0])
    r["front_wall_z"] = 3.0 if any(abs(p[2] - 3.0) < 1e-3 for f in F if f[1] == "tex_plaster" and f[2][2] > 0.9 for p in f[0]) else None
    return r


def capital_truck(F):
    r = {"bounds": bbox(F)}
    fl = [f for f in F if f[2][1] > 0.9 and inside(f, (-1.3, 1.1, -3.9), (1.3, 1.3, -0.4))]
    r["cargo_floor_top"] = bbox(fl)
    inner = [f for f in F if inside(f, (-1.2, 1.21, -3.7), (1.2, 3.34, -0.56))]
    r["obstacles_inside_cargo_box"] = len(inner)
    walls = [f for f in F if abs(f[2][0]) > 0.9 and inside(f, (-1.21, 1.19, -3.8), (1.21, 3.4, -0.4))]
    r["cargo_inner_walls_x"] = sorted(set(round(p[0], 3) for f in walls for p in f[0]))
    return r


CHECKS = {"platform": platform, "landing": landing, "headframe": headframe, "winch_house": winch_house,
          "ration_station": ration_station, "capital_truck": capital_truck}

if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:]
    mdir, odir = argv[:2]
    res = {}
    for a, fn in CHECKS.items():
        res[a] = fn(load(os.path.join(mdir, a + ".fbx")))
        print("[keypoints]", a, json.dumps(res[a], ensure_ascii=False))
    os.makedirs(odir, exist_ok=True)
    json.dump(res, open(os.path.join(odir, "_keypoints.json"), "w"), indent=1, ensure_ascii=False)
