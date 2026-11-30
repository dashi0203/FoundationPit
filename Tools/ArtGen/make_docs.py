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


def main(prev, docs):
    stats = json.load(open(os.path.join(prev, "_stats.json")))
    sp, order = specs()
    order = [a for a in order if a in stats] + sorted(a for a in stats if a not in order)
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
         "其他贴图（文字、表盘、铭牌、窗户、标志、卡车涂装）都是用 PIL 自己画的，字体：DejaVu Sans（Bitstream Vera 授权）、文泉驿正黑（GPL + 字体例外）——只是把字渲染成图片，不分发字体文件。",
         "人物 `recycler_idle` 用的是项目里已有的 `Art/Characters/Recycler`（见那里的 README）。\n",
         "| Poly Haven 资产 | 链接 | 授权 | 用在 |", "|---|---|---|---|"]
    for s in sorted(ids):
        C.append("| `%s` | https://polyhaven.com/a/%s | CC0 | %s |" % (s, s, "、".join("`%s`" % k for k in ids[s])))
    open(os.path.join(docs, "ArtCredits.md"), "w", encoding="utf-8").write("\n".join(C) + "\n")
    print("[docs] %d previews, sheet, README.md, ArtCredits.md" % len(order))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
