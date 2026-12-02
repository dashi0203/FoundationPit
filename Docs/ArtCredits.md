# 美术素材授权记录

所有第三方贴图都来自 [Poly Haven](https://polyhaven.com)，授权 **CC0**（公有领域，可商用，不需要署名；这里记录来源备查）。
下载的是 1k 的 diffuse（`api.polyhaven.com/files/{id}` → `Diffuse/1k/jpg`），在 `Tools/ArtGen/make_textures.py` 里缩小、调色、量化成 PS1 风格。
其他贴图（文字、表盘、铭牌、窗户、标志、卡车涂装）都是用 PIL 自己画的，贴图里的字用 DejaVu Sans（Bitstream Vera 授权），预览图上的中文标注用文泉驿正黑（GPL + 字体例外）——都只是把字渲染成图片，不分发字体文件。
人物 `recycler_idle` 用的是项目里已有的 `Art/Characters/Recycler`（见那里的 README）。

| Poly Haven 资产 | 链接 | 授权 | 用在 |
|---|---|---|---|
| `blue_metal_plate` | https://polyhaven.com/a/blue_metal_plate | CC0 | `tex_paint_blue`、`tex_atlas_props` |
| `brown_mud_02` | https://polyhaven.com/a/brown_mud_02 | CC0 | `tex_frozen_soil` |
| `cliff_side` | https://polyhaven.com/a/cliff_side | CC0 | `tex_rock`（2026-12-02 起坑壁改用 `tex_granite`） |
| `concrete_panels` | https://polyhaven.com/a/concrete_panels | CC0 | `tex_facade_panel` |
| `concrete_slab_wall` | https://polyhaven.com/a/concrete_slab_wall | CC0 | `tex_concrete_wall` |
| `corrugated_iron_02` | https://polyhaven.com/a/corrugated_iron_02 | CC0 | `tex_corrugated_rust`、`tex_roof_tin` |
| `dark_rock` | https://polyhaven.com/a/dark_rock | CC0 | `tex_rock_dark` |
| `dirty_concrete` | https://polyhaven.com/a/dirty_concrete | CC0 | `tex_concrete_wall`、`tex_concrete_old`、`tex_facade_panel` |
| `marble_cliff_04` | https://polyhaven.com/a/marble_cliff_04 | CC0 | `tex_granite`、`tex_rock_frost`（去色调成冷灰花岗岩） |
| `marble_cliff_05` | https://polyhaven.com/a/marble_cliff_05 | CC0 | `tex_granite_dark` |
| `factory_brick` | https://polyhaven.com/a/factory_brick | CC0 | `tex_brick` |
| `green_metal_rust` | https://polyhaven.com/a/green_metal_rust | CC0 | `tex_console_paint`、`tex_paint_green` |
| `grey_plaster` | https://polyhaven.com/a/grey_plaster | CC0 | `tex_plaster`、`tex_atlas_building` |
| `metal_plate` | https://polyhaven.com/a/metal_plate | CC0 | `tex_checker_plate`、`tex_platform_deck`、`tex_truck` |
| `old_planks_02` | https://polyhaven.com/a/old_planks_02 | CC0 | `tex_wood_old`、`tex_atlas_building` |
| `rust_coarse_01` | https://polyhaven.com/a/rust_coarse_01 | CC0 | `tex_steel_rust`、`tex_atlas_props`、`tex_slogan_board` |
| `rusty_corrugated_iron` | https://polyhaven.com/a/rusty_corrugated_iron | CC0 | `tex_corrugated_rust` |
| `rusty_metal_02` | https://polyhaven.com/a/rusty_metal_02 | CC0 | `tex_paint_white` |
| `rusty_metal_03` | https://polyhaven.com/a/rusty_metal_03 | CC0 | `tex_paint_yellow`、`tex_platform_deck` |
| `rusty_metal_04` | https://polyhaven.com/a/rusty_metal_04 | CC0 | `tex_iron_dark`、`tex_atlas_building`、`tex_slogan_board` |
| `rusty_metal_05` | https://polyhaven.com/a/rusty_metal_05 | CC0 | `tex_steel_dark` |
| `snow_02` | https://polyhaven.com/a/snow_02 | CC0 | `tex_snow` |
| `snow_03` | https://polyhaven.com/a/snow_03 | CC0 | `tex_frozen_soil` |
| `weathered_planks` | https://polyhaven.com/a/weathered_planks | CC0 | `tex_wood_planks`、`tex_atlas_building`、`tex_atlas_props` |

`tex_ice_wall`（冰壁：竖向流痕、气泡、画上去的反光条）是 `make_textures.py` 里用噪声和 PIL 画的，不用外部素材。
