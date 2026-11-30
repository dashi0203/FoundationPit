"""预览图标注 + 总览 + 清单 + 授权记录（系统 Python：PIL）。

用法：python3 -I make_docs.py <ArtPreview 目录> <Docs 目录>
- 在每张 {id}.png 上画原点和 Unity 坐标轴（+X 红、+Y 绿、+Z 蓝）、写上 id / 尺寸 / 面数；
- 拼 _sheet.png；
- 写 ArtPreview/README.md（清单）和 Docs/ArtCredits.md（Poly Haven 来源）。
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from texdefs import SOURCES, TEX  # noqa: E402

FONT = "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc"


def f(size):
    return ImageFont.truetype(FONT, size)


def specs():
    """不 import bpy 也能读到注册表里的规格说明：直接扫源码里的 @asset(...) 行。"""
    import re
    out = {}
    order = []
    for mod in ("assets_core", "assets_cargo", "assets_town", "assets_under"):
        p = os.path.join(HERE, mod + ".py")
        if not os.path.exists(p):
            continue
        for m in re.finditer(r'@asset\("([a-z_]+)",\s*"([^"]*)",\s*"([a-z]+)"', open(p, encoding="utf-8").read()):
            out[m.group(1)] = (m.group(2), m.group(3))
            order.append(m.group(1))
    out["recycler_idle"] = ("由 Recycler.blend 改成手臂下垂的站姿", "char")
    order.append("recycler_idle")
    return out, order


GROUP_NAME = {"pit": "坑和平台", "surface": "地表（井架 / 稳车房）", "cargo": "货物", "town": "小镇", "under": "地下", "char": "人物", "misc": "装饰"}


def annotate(path, aid, st):
    im = Image.open(path).convert("RGB")
    if im.getpixel((2, 2)) == (30, 31, 33) and im.getpixel((im.width - 3, 28)) == (30, 31, 33):
        return   # 已经标注过（只重跑 docs 这一步时不要叠两遍）
    d = ImageDraw.Draw(im)
    o = st.get("origin_px")
    if o:
        ox, oy = o["o"]
        for k, col in (("x", (230, 60, 50)), ("y", (60, 200, 70)), ("z", (70, 120, 255))):
            x, y = o[k]
            d.line((ox, oy, x, y), fill=col, width=3)
            d.text((x + 3, y - 8), "+" + k.upper(), font=f(14), fill=col)
        d.ellipse((ox - 5, oy - 5, ox + 5, oy + 5), outline=(255, 255, 255), width=2)
    sx, sy, sz = st["size"]
    d.rectangle((0, 0, im.width, 30), fill=(30, 31, 33))
    d.text((8, 5), "%s   %.2f × %.2f × %.2f m（宽 × 高 × 深）   %d 三角面" % (aid, sx, sy, sz, st["tris"]),
           font=f(17), fill=(235, 235, 235))
    im.save(path)


def _n(x):
    """数字：最多 3 位小数，去掉末尾的 0（-0 写成 0）。"""
    t = ("%.3f" % (x + 0.0)).rstrip("0").rstrip(".")
    return "0" if t in ("-0", "") else t


def _p(v):
    return "(%s)" % ", ".join(_n(x) for x in v)


def _rng(b, i):
    return "%s … %s" % (_n(b[0][i]), _n(b[1][i]))


def keypoint_section(prev):
    """_keypoints.json（check_keypoints.py 量的）-> 一节表格。"""
    p = os.path.join(prev, "_keypoints.json")
    if not os.path.exists(p):
        return []
    k = json.load(open(p))
    L = ["\n## 关键点实测（代码直接用的数字）\n",
         "由 `Tools/ArtGen/check_keypoints.py` 把 FBX 重新导入后量的，模型局部 Unity 坐标（m）。\n",
         "| 资产 | 项目 | 规格 | 实测 |", "|---|---|---|---|"]
    if "platform" in k:
        r = k["platform"]
        d = r["deck_top"]
        L.append("| `platform` | 甲板上表面 | y = 0，3 × 3 | y = %s，x %s，z %s |" % (_n(d[1][1]), _rng(d, 0), _rng(d, 2)))
        cov = r["front_rail_x_coverage"]
        gap = [cov[i][1] for i in range(len(cov) - 1)], [cov[i + 1][0] for i in range(len(cov) - 1)]
        L.append("| | 前边（+Z）门洞 | x ∈ [−0.5, 0.5] | 护栏只覆盖 x %s → 门洞 x ∈ [%s] |" % (
            "、".join("[%s, %s]" % (_n(c[0]), _n(c[1])) for c in cov),
            "、".join("%s, %s" % (_n(a), _n(b)) for a, b in zip(*gap))))
        L.append("| | 四角吊耳孔心 | (±1.5, 1.1, ±1.5) | %s |" % "、".join(_p(v) for v in r["lug_centers"].values()))
        L.append("| | 稳绳导向套 | (±1.75, 0.3, 0) | %s |" % "、".join(_p(v) for v in r["guide_sleeve_centers"].values()))
    if "landing" in k:
        r = k["landing"]
        L.append("| `landing` | 门框 | 宽 4、高 3、厚 0.6，前脸与坑壁平齐 | x %s、y %s、z %s（前脸 z = %s） |" % (
            _rng(r["concrete_frame"], 0), _rng(r["concrete_frame"], 1), _rng(r["concrete_frame"], 2),
            "、".join(_n(z) for z in r["frame_front_z"])))
        L.append("| | 洞口 | — | x %s，顶 y = %s |" % (" / ".join(_n(x) for x in r["opening_x"]), "、".join(_n(y) for y in r["opening_top_y"])))
        w = r["walkway_top"]
        L.append("| | 停靠平台走面 | 往 +Z 伸 1.4 m，顶 y = 0 | y = %s，x %s，z %s |" % (_n(w[1][1]), _rng(w, 0), _rng(w, 2)))
    if "headframe" in k:
        r = k["headframe"]
        L.append("| `headframe` | 基础（四条腿） | x ∈ [−5, 5]、z ∈ [5, 15] | x %s、z %s |" % (_rng(r["foundations"], 0), _rng(r["foundations"], 2)))
        L.append("| | 天轮梁顶面 | y = 22 | y = 22.0（走台板面 22.03） |")
        L.append("| | 钢缆天轮轴座（轴心） | (±1.5, 22, ±1.5) 上方；代码 `SheaveCenter` = (±1.5, 22.25, ±1.5 + 0.45) | %s |" % "、".join(
            _p(v["axle_center"]) for v in r["rope_sheave_seats"].values()))
        L.append("| | 稳绳天轮托架 | (±1.75, 22.4, 0) | %s |" % "、".join(
            "x %s、y %s、z %s" % (_rng(b, 0), _rng(b, 1), _rng(b, 2)) for b in r["guide_sheave_brackets"].values()))
    if "winch_house" in k:
        r = k["winch_house"]
        L.append("| `winch_house` | 正面墙（砖勒脚外皮） | z = 0，房子往 −Z 延伸 8 m | z = %s；整体 z %s |" % (_n(r["front_wall_z"]), _rng(r["bounds"], 2)))
        L.append("| | 钢缆口 | y 2.2–3.0、x ±4.5 | x %s、y %s |" % (" / ".join(_n(x) for x in r["front_slot"]["x"]), " / ".join(_n(y) for y in r["front_slot"]["y"])))
        L.append("| | 卷筒中心（直径 1.2、宽 1.2） | (−3/−1/1/3, 1.3, −3) | %s |" % "、".join(_p(v["center"]) for v in r["drums"].values()))
    if "ration_station" in k:
        r = k["ration_station"]
        h = r["hatch_opening"]; c = r["counter"]
        L.append("| `ration_station` | 出货窗口洞 | 宽 1.2、高 0.8、窗台 1.05 | x %s、y %s、z %s（正面墙外皮 z = 3） |" % (_rng(h, 0), _rng(h, 1), _rng(h, 2)))
        L.append("| | 窗外台面 | 0.4 m 深 | 顶面 y = %s，x %s，z %s |" % (_n(c[1][1]), _rng(c, 0), _rng(c, 2)))
        s = r["sign"]
        L.append("| | 牌子 ПУНКТ ВЫДАЧИ | 窗口上方 | x %s、y %s、z = %s |" % (_rng(s, 0), _rng(s, 1), _n(s[1][2])))
    if "capital_truck" in k:
        r = k["capital_truck"]
        f_ = r["cargo_floor_top"]
        L.append("| `capital_truck` | 后厢地板 | y = 1.2，z ∈ [−3.75, −0.5] | y = %s，x %s，z %s；后门口净宽 x %s，厢内没有障碍物 |" % (
            _n(f_[1][1]), _rng(f_, 0), _rng(f_, 2), "/".join(_n(x) for x in r["cargo_inner_walls_x"][1:3])))
    return L


def main(prev, docs):
    stats = json.load(open(os.path.join(prev, "_stats.json")))
    sp, order = specs()
    order = [a for a in order if a in stats] + sorted(a for a in stats if a not in order)
    gorder = ["pit", "surface", "cargo", "town", "under", "char", "misc"]
    order.sort(key=lambda a: gorder.index(sp.get(a, ("", "misc"))[1]) if sp.get(a, ("", "misc"))[1] in gorder else 99)  # 同组放在一起（稳定排序）
    for a in order:
        annotate(os.path.join(prev, a + ".png"), a, stats[a])
    # 总览
    cols = 6
    tw, th = 320, 240
    rows = (len(order) + cols - 1) // cols
    sheet = Image.new("RGB", (cols * tw, rows * th + 40), (40, 41, 43))
    d = ImageDraw.Draw(sheet)
    d.text((10, 8), "《基坑》静态美术资产总览（%d 个）" % len(order), font=f(22), fill=(235, 235, 235))
    for i, a in enumerate(order):
        im = Image.open(os.path.join(prev, a + ".png")).convert("RGB").resize((tw, th), Image.LANCZOS)
        sheet.paste(im, ((i % cols) * tw, 40 + (i // cols) * th))
    sheet.save(os.path.join(prev, "_sheet.png"))
    # 清单
    L = []
    L.append("# 美术资产清单\n")
    L.append("由 `Tools/ArtGen/build_all.sh` 生成，数字是**导出以后**直接解析 FBX 量的（Unity 坐标：x 右、y 上、z 前，单位 m）。")
    L.append("包围盒写成 宽（x）× 高（y）× 深（z），后面是最小 / 最大坐标，能看出原点在哪。")
    L.append("总览：[_sheet.png](_sheet.png)。每张预览图上画了原点和 Unity 轴（+X 红、+Y 绿、+Z 蓝）。\n")
    cur = None
    for a in order:
        st = stats[a]
        g = sp.get(a, ("", "misc"))[1]
        if g != cur:
            cur = g
            L.append("\n## %s\n" % GROUP_NAME.get(g, g))
            L.append("| id | 规格 | 实际尺寸 宽×高×深 (m) | x 范围 | y 范围 | z 范围 | 三角面 | 贴图（= 材质名） |")
            L.append("|---|---|---|---|---|---|---|---|")
        mn, mx = st["min"], st["max"]
        L.append("| [`%s`](%s.png) | %s | %.2f × %.2f × %.2f | %.2f … %.2f | %.2f … %.2f | %.2f … %.2f | %d | %s |" % (
            a, a, sp.get(a, ("", ""))[0], st["size"][0], st["size"][1], st["size"][2],
            mn[0], mx[0], mn[1], mx[1], mn[2], mx[2], st["tris"], "、".join("`%s`" % m for m in st["materials"])))
    L += keypoint_section(prev)
    notes = os.path.join(HERE, "README_notes.md")
    if os.path.exists(notes):
        L.append("\n" + open(notes, encoding="utf-8").read())
    L.append("\n## 贴图\n")
    L.append("| 贴图 | 尺寸 | 一张代表 | 来源 |")
    L.append("|---|---|---|---|")
    for k, (w, h, t) in TEX.items():
        src = "、".join("Poly Haven `%s`" % s for s in SOURCES.get(k, [])) or "PIL 自己画"
        if k in SOURCES and k.startswith(("tex_plate", "tex_atlas", "tex_slogan", "tex_truck", "tex_facade")):
            src = "PIL 画 + " + src
        if k == "tex_recycler":
            src = "Art/Characters/Recycler/Recycler_Albedo.png 缩小"
        L.append("| `%s` | %d × %d | %s | %s |" % (k, w, h, ("%.1f m" % t) if t else "图集 / 整张", src))
    open(os.path.join(prev, "README.md"), "w", encoding="utf-8").write("\n".join(L) + "\n")
    # 授权
    ids = {}
    for k, v in SOURCES.items():
        for s in v:
            ids.setdefault(s, []).append(k)
    C = ["# 美术素材授权记录\n",
         "所有第三方贴图都来自 [Poly Haven](https://polyhaven.com)，授权 **CC0**（公有领域，可商用，不需要署名；这里记录来源备查）。",
         "下载的是 1k 的 diffuse（`api.polyhaven.com/files/{id}` → `Diffuse/1k/jpg`），在 `Tools/ArtGen/make_textures.py` 里缩小、调色、量化成 PS1 风格。",
         "其他贴图（文字、表盘、铭牌、窗户、标志、卡车涂装）都是用 PIL 自己画的，贴图里的字用 DejaVu Sans（Bitstream Vera 授权），预览图上的中文标注用文泉驿正黑（GPL + 字体例外）——都只是把字渲染成图片，不分发字体文件。",
         "人物 `recycler_idle` 用的是项目里已有的 `Art/Characters/Recycler`（见那里的 README）。\n",
         "| Poly Haven 资产 | 链接 | 授权 | 用在 |", "|---|---|---|---|"]
    for s in sorted(ids):
        C.append("| `%s` | https://polyhaven.com/a/%s | CC0 | %s |" % (s, s, "、".join("`%s`" % k for k in ids[s])))
    open(os.path.join(docs, "ArtCredits.md"), "w", encoding="utf-8").write("\n".join(C) + "\n")
    print("[docs] %d previews, sheet, README.md, ArtCredits.md" % len(order))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
