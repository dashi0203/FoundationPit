"""贴图清单（贴图生成脚本和建模脚本共用，不依赖 bpy / PIL）。

TEX[name] = (宽, 高, 平铺尺寸 m)。平铺尺寸 = 一张贴图在模型上代表多少米（UV 按它展开）；
图集 / 铭牌类贴图写 None，UV 用 ATLAS 里的像素矩形。
"""

TEX = {
    # ---- 代码要用的平铺贴图 ----
    "tex_rock": (128, 128, 2.0),
    "tex_rock_dark": (128, 128, 2.0),
    "tex_concrete_wall": (128, 128, 2.0),
    "tex_snow": (256, 256, 2.0),            # 2026-12-02 起自己生成（干净的雪面）
    "tex_frozen_soil": (128, 128, 2.0),
    # ---- 大坑（2026-12-02，PitShape 的岩块 / 冰）----
    "tex_granite": (256, 256, 2.0),         # 冷灰花岗岩（竖向裂纹）
    "tex_granite_dark": (256, 256, 2.0),    # 深处湿的暗岩
    "tex_rock_frost": (256, 256, 2.0),      # 带霜的岩面（斜面）
    "tex_ice_wall": (256, 256, 2.0),        # 冰壁 / 冰瀑：竖向流痕、气泡、画上去的反光
    # ---- 控制台 ----
    "tex_console_paint": (128, 128, 1.0),
    "tex_gauge_face": (128, 128, None),
    "tex_digits": (40, 528, None),
    "tex_digits_red": (40, 528, None),
    "tex_column_scale": (64, 512, None),
    "tex_plate_plan": (256, 227, None),
    "tex_plate_title": (512, 64, None),
    "tex_plate_vkl": (128, 32, None),
    "tex_plate_khod": (64, 320, None),
    "tex_plate_tochno": (128, 32, None),
    "tex_plate_stop": (128, 32, None),
    "tex_plate_pitanie": (128, 32, None),
    "tex_plate_glubina": (128, 32, None),
    # ---- 模型用的平铺贴图 ----
    "tex_steel_dark": (128, 128, 1.0),      # 井架、脚手架：旧黑漆 + 锈
    "tex_steel_rust": (128, 128, 2.0),      # 锈铁皮、管子
    "tex_paint_yellow": (128, 128, 1.0),    # 平台护栏：黄漆掉漆
    "tex_checker_plate": (128, 128, 1.0),   # 花纹钢板
    "tex_platform_deck": (256, 256, 3.0),   # 平台甲板（带 0.5 m 黄色网格，整张 = 3 m）
    "tex_concrete_old": (128, 128, 2.0),    # 旧混凝土（门框、公交站、基座）
    "tex_brick": (128, 128, 1.5),           # 红砖
    "tex_corrugated_rust": (128, 128, 2.0), # 锈瓦楞铁皮（墙，波纹竖向）
    "tex_roof_tin": (128, 128, 2.0),        # 灰色瓦楞屋面
    "tex_wood_planks": (128, 128, 2.0),     # 风化木板（竖纹）
    "tex_wood_old": (128, 128, 2.0),        # 旧木板（深色）
    "tex_plaster": (128, 128, 2.0),         # 灰抹灰墙
    "tex_iron_dark": (128, 128, 1.0),       # 铸铁 / 深灰漆铁件
    "tex_paint_white": (128, 128, 1.0),     # 白漆铁皮（医疗）
    "tex_paint_green": (128, 128, 1.0),     # 机床绿锤纹漆
    "tex_paint_blue": (128, 128, 1.0),      # 灰蓝漆铁皮（更衣柜、床架）
    "tex_fabric": (128, 128, 1.0),          # 条纹床垫布
    "tex_ice": (128, 128, 1.0),             # 冰
    "tex_facade_panel": (256, 256, None),   # 赫鲁晓夫楼立面（4 个开间 x 4 层的图集）
    # ---- 图集 ----
    "tex_atlas_building": (256, 256, None),
    "tex_atlas_props": (256, 256, None),
    "tex_truck": (256, 256, None),
    "tex_slogan_board": (256, 86, None),     # 12 x 4 m 的牌面（3:1）
    "tex_slogan_banner": (256, 64, None),
    # ---- 人物 ----
    "tex_recycler": (256, 256, None),       # 回收者：Art/Characters/Recycler/Recycler_Albedo.png 缩到 256
}

# 图集里的区域：像素矩形 (x, y, w, h)，原点在图片左上角。
ATLAS = {
    "tex_atlas_building": {
        "win_dark": (0, 0, 64, 80),        # 1.2 x 1.5 m 双层木窗
        "win_lit": (64, 0, 64, 80),        # 亮灯
        "win_frost": (128, 0, 64, 80),     # 结霜
        "win_boarded": (192, 0, 64, 80),   # 钉了木板
        "door_metal": (0, 80, 64, 128),    # 1 x 2 m 铁门
        "door_wood": (64, 80, 64, 128),    # 1 x 2 m 木门
        "hatch_lit": (128, 80, 96, 64),    # 1.2 x 0.8 m 出货窗口（暖光）
        "vent": (224, 80, 32, 32),         # 百叶
        "plaque": (224, 112, 32, 32),      # 门牌
        "sign_punkt": (128, 144, 128, 32), # ПУНКТ ВЫДАЧИ
        "door_big": (128, 176, 80, 80),    # 2.5 x 2.5 m 大铁门
        "win_small": (208, 176, 48, 48),   # 小方窗
        "sign_danger": (0, 208, 64, 48),   # 高压危险
        "sign_bus": (64, 208, 64, 48),     # 公交站牌
    },
    "tex_atlas_props": {
        "red_cross": (0, 0, 64, 64),
        "label_parts": (64, 0, 64, 32),
        "label_ration": (64, 32, 64, 32),
        "label_fragile": (128, 0, 64, 32),
        "label_cable": (128, 32, 64, 32),
        "scope_front": (192, 0, 64, 64),
        "door_glow": (0, 64, 64, 64),
        "hazard": (64, 64, 128, 32),
        "nameplate": (64, 96, 64, 32),
        "lamp_glass": (128, 96, 32, 32),
        "chuck": (160, 96, 32, 32),
        "copper": (192, 64, 64, 64),
        "med_glass": (0, 128, 64, 128),
        "locker_door": (64, 128, 32, 128),
        "handwheel": (96, 128, 32, 32),
        "gauge_small": (96, 160, 32, 32),
        "pillow": (128, 128, 64, 32),
        "sheet": (128, 160, 64, 64),
        "vise_jaw": (96, 192, 32, 32),
        "spool_face": (192, 128, 64, 64),
        "bolt_head": (96, 224, 32, 32),
        "rust_streak": (192, 192, 64, 64),
        "dirt_black": (128, 224, 32, 32),
    },
    "tex_truck": {
        "box_side": (0, 0, 256, 96),      # 车厢侧面（3.25 m x 2.2 m）
        "box_back_in": (0, 96, 96, 64),   # 车厢内壁
        "cab_front": (96, 96, 96, 80),    # 车头正面：格栅 + 车灯
        "cab_side": (192, 96, 64, 80),    # 车门 + 侧窗
        "windshield": (0, 160, 96, 48),
        "tire": (96, 176, 48, 48),
        "hub": (144, 176, 48, 48),
        "box_front": (192, 176, 64, 80),
        "paint": (0, 208, 32, 32),        # 纯车漆
        "chrome": (32, 208, 32, 32),
        "black": (64, 208, 32, 32),
        "taillight": (0, 240, 32, 16),
        "plate": (32, 240, 32, 16),
        "floor": (96, 224, 96, 32),
    },
}


def rect_uv(tex, key, inset=0.5):
    """像素矩形 -> UV (u0, v0, u1, v1)。v 朝上（图片底边 v = 0）。inset：往里缩的像素数，防止串色。"""
    W, H, _ = TEX[tex]
    x, y, w, h = ATLAS[tex][key]
    return ((x + inset) / W, 1 - (y + h - inset) / H, (x + w - inset) / W, 1 - (y + inset) / H)


def full_uv(tex, inset=0.5):
    W, H, _ = TEX[tex]
    return (inset / W, inset / H, 1 - inset / W, 1 - inset / H)


def sub_uv(rect, fx0, fy0, fx1, fy1):
    """在 UV 矩形里再取一部分（0..1 比例，fy 从下往上）。"""
    u0, v0, u1, v1 = rect
    return (u0 + (u1 - u0) * fx0, v0 + (v1 - v0) * fy0, u0 + (u1 - u0) * fx1, v0 + (v1 - v0) * fy1)


# Poly Haven 来源（贴图名 -> Poly Haven 资产 id）。写进 ArtCredits.md。
SOURCES = {
    "tex_rock": ["cliff_side"],
    "tex_rock_dark": ["dark_rock"],
    "tex_concrete_wall": ["concrete_slab_wall", "dirty_concrete"],
    "tex_snow": ["snow_02"],
    "tex_frozen_soil": ["brown_mud_02", "snow_03"],
    "tex_console_paint": ["green_metal_rust"],
    "tex_steel_dark": ["rusty_metal_05"],
    "tex_steel_rust": ["rust_coarse_01"],
    "tex_paint_yellow": ["rusty_metal_03"],
    "tex_checker_plate": ["metal_plate"],
    "tex_platform_deck": ["metal_plate", "rusty_metal_03"],
    "tex_concrete_old": ["dirty_concrete"],
    "tex_brick": ["factory_brick"],
    "tex_corrugated_rust": ["rusty_corrugated_iron", "corrugated_iron_02"],
    "tex_roof_tin": ["corrugated_iron_02"],
    "tex_wood_planks": ["weathered_planks"],
    "tex_wood_old": ["old_planks_02"],
    "tex_plaster": ["grey_plaster"],
    "tex_iron_dark": ["rusty_metal_04"],
    "tex_paint_white": ["rusty_metal_02"],
    "tex_paint_green": ["green_metal_rust"],
    "tex_paint_blue": ["blue_metal_plate"],
    "tex_facade_panel": ["concrete_panels", "dirty_concrete"],
    "tex_atlas_building": ["grey_plaster", "weathered_planks", "rusty_metal_04", "old_planks_02"],
    "tex_atlas_props": ["rust_coarse_01", "blue_metal_plate", "weathered_planks"],
    "tex_truck": ["metal_plate"],
    "tex_slogan_board": ["rusty_metal_04", "rust_coarse_01"],
}
