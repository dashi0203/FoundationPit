#!/usr/bin/env python3
"""
把 SwaySim 的 CSV 画成图：python3 Tools/SwaySim/plot.py [数据目录] [输出目录]
需要 matplotlib（云端：pip install matplotlib）。中文字体用文泉驿正黑（没有就退回默认字体）。
"""
import csv, os, sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib import font_manager

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DATA = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "Docs", "SwaySim", "data")
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, "Docs", "SwaySim")

for f in ("/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",):
    if os.path.exists(f):
        font_manager.fontManager.addfont(f)
        plt.rcParams["font.family"] = font_manager.FontProperties(fname=f).get_name()
plt.rcParams["axes.unicode_minus"] = False  # 文泉驿没有 U+2212

# 颜色：有稳绳 = 蓝，无稳绳 = 橙（分类色第 1、2 位）；文字和网格用中性灰
GUIDED, FREE = "#257de0", "#f47230"
INK, INK2, GRID, SURFACE = "#191919", "#666666", "#e6e6e6", "#ffffff"
LANDINGS = [(0, "顶站"), (12, "浅层基地"), (40, "B1"), (75, "B2"), (110, "B3"), (145, "核心")]
WALL_GAP, LANDING_GAP = 1.5, 0.1

plt.rcParams.update({
    "figure.facecolor": SURFACE, "axes.facecolor": SURFACE, "axes.edgecolor": GRID,
    "axes.labelcolor": INK2, "xtick.color": INK2, "ytick.color": INK2, "text.color": INK,
    "axes.grid": True, "grid.color": GRID, "grid.linewidth": 0.8, "axes.spines.top": False,
    "axes.spines.right": False, "font.size": 10, "axes.titlesize": 11, "axes.titleweight": "bold",
})


def read(name):
    with open(os.path.join(DATA, name), encoding="utf-8") as f:
        return list(csv.DictReader(f))


def landing_lines(ax, label_x=None):
    for d, name in LANDINGS:
        ax.axhline(d, color=INK2, lw=0.6, ls=(0, (2, 3)), zorder=0)
        if label_x is not None:
            ax.text(label_x, d - 1.2, name, color=INK2, fontsize=8, ha="right", va="bottom")


def depth_axis(ax):
    ax.set_ylim(147, -3)
    ax.set_ylabel("深度（m）")


# ---- 1. 停在各个深度：最大偏移 / 固有周期 / 货感受到的横向加速度 ----
rows = [r for r in read("sweep.csv") if r["weather"] == "storm"]
g = [r for r in rows if r["guided"] == "1"]
u = [r for r in rows if r["guided"] == "0"]
dep = lambda rs: [float(r["depth"]) for r in rs]
col = lambda rs, k: [float(r[k]) for r in rs]

fig, axs = plt.subplots(1, 3, figsize=(12, 6.2), sharey=True, gridspec_kw={"width_ratios": [1.5, 1, 1]})
fig.suptitle("暴风雪（地面 14 m/s，阵风 ±40%）+ 下午风巷最强，停在各个深度 110 s", x=0.02, ha="left", fontsize=12, fontweight="bold")
ax = axs[0]
ax.plot(col(g, "max_abs_m"), dep(g), color=GUIDED, lw=2, label="有稳绳")
ax.plot(col(u, "max_abs_m"), dep(u), color=FREE, lw=2, label="无稳绳")
ax.axvline(WALL_GAP, color=INK, lw=1)
ax.text(WALL_GAP + 0.04, 125, "离坑壁 1.5 m", color=INK, fontsize=8, rotation=90, va="center")
ax.set_xlabel("最大水平偏移（m）")
ax.set_title("平台晃多远", loc="left")
xmax = 2.4
ax.set_xlim(0, xmax)
landing_lines(ax, label_x=xmax - 0.05)
peak = max(u, key=lambda r: float(r["max_abs_m"]))
ax.annotate(f"→ {float(peak['max_abs_m']):.1f} m", xy=(xmax, float(peak["depth"])), xytext=(xmax - 0.05, float(peak["depth"]) + 5), color=FREE, fontsize=8, ha="right")
depth_axis(ax)
ax.text(0.35, 27, "坑口：贴墙、井架挡风", color=INK, fontsize=9)
ax.text(0.4, 82, "↑ 风巷（50 m、63 m）", color=INK, fontsize=9, ha="left")
ax.legend(loc="center right", bbox_to_anchor=(1.0, 0.2), frameon=False)

ax = axs[1]
ax.plot(col(g, "period_s"), dep(g), color=GUIDED, lw=2, label="有稳绳")
ax.plot(col(u, "period_s"), dep(u), color=FREE, lw=2, label="无稳绳")
ax.set_xlabel("横向晃一个来回（s）")
ax.set_title("晃动周期", loc="left")
ax.set_xlim(0, 28)
landing_lines(ax)

ax = axs[2]
ax.plot(col(g, "max_cargo_g"), dep(g), color=GUIDED, lw=2, label="有稳绳")
ax.plot(col(u, "max_cargo_g"), dep(u), color=FREE, lw=2, label="无稳绳")
ax.axvline(0.3, color=INK, lw=1)
ax.text(0.29, 60, "最滑的货（铜缆盘 μ 0.30）\n超过这条线才会滑", color=INK, fontsize=8, ha="right", va="center")
ax.set_xlim(0, 0.34)
ax.set_xlabel("货感受到的横向加速度（g）")
ax.set_title("晃动能不能把货晃走", loc="left")
landing_lines(ax)
fig.tight_layout(rect=(0, 0, 1, 0.95))
fig.savefig(os.path.join(OUT, "sweep.png"), dpi=150)
plt.close(fig)

# ---- 2. 顶站：暴风雪里停 90 s，平台前边离停靠平台多远 ----
rows = read("top_station.csv")
fig, axs = plt.subplots(2, 1, figsize=(11, 5.6), sharex=True, sharey=True)
fig.suptitle("顶站，暴风雪里停着装卸货：平台前边和停靠平台之间的缝", x=0.02, ha="left", fontsize=12, fontweight="bold")
for ax, guided, color, name in ((axs[0], "1", GUIDED, "有稳绳"), (axs[1], "0", FREE, "无稳绳")):
    rs = [r for r in rows if r["guided"] == guided and r["weather"] == "storm"]
    t = [float(r["t"]) for r in rs]
    gap = [(LANDING_GAP - float(r["z"])) * 100 for r in rs]
    ax.plot(t, gap, color=color, lw=1.6)
    bt = [float(r["t"]) for r in rs if r["bump"] == "1"]
    ax.scatter(bt, [0] * len(bt), s=36, color=color, edgecolor=SURFACE, linewidth=1.5, zorder=3)
    ax.axhline(0, color=INK, lw=1)
    ax.set_title(f"{name}（圆点 = 撞上停靠平台，共 {len(bt)} 次）", loc="left")
    ax.set_ylabel("缝宽（cm）")
axs[1].set_xlabel("时间（s）")
axs[0].set_ylim(-1, 25)
fig.tight_layout(rect=(0, 0, 1, 0.94))
fig.savefig(os.path.join(OUT, "top_station.png"), dpi=150)
plt.close(fig)

# ---- 3. 从 110 m 开 2 挡回顶站：一路上往坑壁偏了多少 ----
rows = read("ascent.csv")
fig, ax = plt.subplots(figsize=(7.5, 7))
ax.set_title("从 B3（110 m）开 2 挡回顶站：平台往坑壁偏了多少（负数 = 往坑里）\n暴风雪、下午风巷最强；最后 6 m 换 1 挡靠站，到站再停 30 s", loc="left", fontsize=11)
for guided, color, name in (("1", GUIDED, "有稳绳"), ("0", FREE, "无稳绳")):
    rs = [r for r in rows if r["guided"] == guided]
    ax.plot([float(r["z"]) for r in rs], [float(r["depth"]) for r in rs], color=color, lw=1.6, label=name)
    sn = [r for r in rs if r["snag"] == "1"]
    if sn:
        ax.scatter([float(r["z"]) for r in sn], [float(r["depth"]) for r in sn], s=60, marker="X", color=color, edgecolor=SURFACE, linewidth=1, zorder=4, label=name + "：挂住停靠平台")
ax.axvline(WALL_GAP, color=INK, lw=1)
ax.text(WALL_GAP - 0.03, 60, "坑壁", color=INK, fontsize=8, ha="right")
ax.axvline(LANDING_GAP, color=INK2, lw=1, ls=(0, (4, 2)))
ax.text(LANDING_GAP + 0.03, 60, "停靠平台的边", color=INK2, fontsize=8)
ax.set_xlabel("往坑壁方向的偏移（m）")
ax.set_xlim(-1.1, 1.7)
ax.set_ylim(112, -3)
ax.set_ylabel("深度（m）")
for d, name in LANDINGS:
    if d <= 112:
        ax.axhline(d, color=INK2, lw=0.6, ls=(0, (2, 3)), zorder=0)
        ax.text(-1.05, d - 1.2, name, color=INK2, fontsize=8, ha="left", va="bottom")
ax.legend(loc="lower left", bbox_to_anchor=(0.0, 0.08), frameon=False)
fig.tight_layout()
fig.savefig(os.path.join(OUT, "ascent.png"), dpi=150)
plt.close(fig)
print("图写到", OUT)
