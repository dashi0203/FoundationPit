# ArtGen：《基坑》静态美术资产生成脚本

这个目录里的脚本能从头重新生成全部静态美术资产：贴图（PNG）、模型（FBX）、预览图和清单。
约定（坐标、导出设置、每个资产的尺寸 / 原点 / 关键点）以 [`Docs/Prototype/Spec.md`](../../Docs/Prototype/Spec.md) 为准。

产出位置：

| 产出 | 位置 |
|---|---|
| 贴图 | `Assets/FoundationPit/Resources/FoundationPit/Textures/{tex}.png` |
| 模型 | `Assets/FoundationPit/Resources/FoundationPit/Models/{id}.fbx` |
| 预览图、总览、清单 | `Docs/ArtPreview/{id}.png`、`_sheet.png`、`README.md`、`_stats.json`、`_keypoints.json` |
| 授权记录 | `Docs/ArtCredits.md` |

## 需要什么

- **带 `bpy` 的 Python**（Blender 5.x 当 Python 模块用，无界面即可），记作 `BLENDER_PY`。建模、导出、渲染预览都用它。
  例如 `python -m venv venv && venv/bin/pip install bpy`（bpy 的版本要和 Python 版本匹配）。
- **系统 Python 3**，装了 Pillow 和 numpy（贴图、预览标注、清单）。
- 字体：DejaVu Sans（俄文、数字）和文泉驿正黑（`/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc`，预览图上的中文标注）。
  Debian / Ubuntu：`apt-get install fonts-dejavu-core fonts-wqy-zenhei`。
- 网络：只需要能访问 `api.polyhaven.com` 和 `dl.polyhaven.org`（第一次下载贴图源图）。下载过的放在缓存目录里，之后离线也能跑。
- 人物 `recycler_idle` 需要仓库里的 `Art/Characters/Recycler/Recycler.blend` 和 `Recycler_Albedo.png`。

## 一键重新生成

```bash
cd Tools/ArtGen
BLENDER_PY=/path/to/venv/bin/python \
PH_CACHE=$HOME/.cache/foundationpit-polyhaven \
./build_all.sh
```

步骤依次是：

1. `textures`：`make_textures.py` 生成全部贴图（Poly Haven 源图缩小、调色、15 位色 + Bayer 抖动；文字、表盘、铭牌、图集用 PIL 画）。
2. `models`：`build_models.py` 建模并导出 FBX；`make_recycler.py` 从 `Recycler.blend` 改出 `recycler_idle`。
3. `previews`：`render_previews.py` 解析 FBX（包围盒、三角面、材质、变换是否为单位变换）并用 Cycles CPU 渲染 3/4 视角预览；
   `check_keypoints.py` 把 FBX 重新导入，量出代码直接用到的关键点（平台吊耳、门洞、天轮轴座、卷筒、出货窗口、后厢地板……）。
4. `docs`：`make_docs.py` 在预览图上画原点和 Unity 坐标轴、拼 `_sheet.png`、写 `Docs/ArtPreview/README.md` 和 `Docs/ArtCredits.md`。

也可以只跑一步：`./build_all.sh textures | models | previews | docs`（`previews` 会顺带跑 `docs`）。

### 只重做某几个

```bash
# 只重新导出几个模型
$BLENDER_PY build_models.py -- ../../Assets/FoundationPit/Resources/FoundationPit/Models \
    ../../Assets/FoundationPit/Resources/FoundationPit/Textures platform headframe
# 只重新生成一组贴图：tileables | console | building | props | truck | slogans | recycler
python3 -I make_textures.py "$PH_CACHE" ../../Assets/FoundationPit/Resources/FoundationPit/Textures props
# 只重新渲染几张预览（_stats.json 里其他资产的数据会保留），再重写清单
$BLENDER_PY render_previews.py -- <Models> <Textures> ../../Docs/ArtPreview platform headframe
python3 -I make_docs.py ../../Docs/ArtPreview ../../Docs
```

注意：

- **控制台贴图**（`tex_gauge_face`、`tex_digits*`、`tex_column_scale`、`tex_plate_*`）已经和代码对过，跑 `console` 这一组会覆盖它们，改之前先确认。
- Poly Haven 缓存目录不要放在这个目录里（下载的东西只当数据读）。
- 查翻面：`FP_BACKFACE=magenta $BLENDER_PY render_previews.py -- ...`，背面会涂成品红（默认按 Unity 的背面剔除画成透明）。
  品红也会出现在**重叠的共面面**上（Unity 里会闪），一样要修。
- 预览标注只画一遍：`make_docs.py` 认出已经标注过的图就跳过，想重画就先重新渲染。

## 文件

| 文件 | 作用 |
|---|---|
| `build_all.sh` | 入口，按顺序跑下面这些 |
| `texdefs.py` | 贴图清单：尺寸、一张代表多少米、图集里每块的像素矩形、Poly Haven 来源（建模和贴图共用，不依赖 bpy / PIL） |
| `ph_fetch.py` | Poly Haven 下载器（只下 1k diffuse jpg，md5 校验 + 缓存） |
| `make_textures.py` | 生成全部贴图 |
| `fpmesh.py` | 网格构建库：所有坐标都用 **Unity 坐标**写（直接照抄 Spec 里的数字），写进 Blender 时换算成 Blender 坐标并反转顶点顺序；UV 按真实尺寸平面投影 |
| `parts.py` | 常用部件：栏杆、爬梯、铆钉板、积雪、窗洞、雨水管、带洞口的墙、人字屋顶 |
| `registry.py`、`assets.py` | `@asset(id, 规格说明, 分组, view=预览方向)` 注册表 |
| `assets_core.py` | 玩法必需：`platform`、`landing`、`headframe`、`winch_house` |
| `assets_cargo.py` | 货物（底面封闭，可以搬、可以翻倒） |
| `assets_town.py` | 小镇：配给站、收购车、楼、锅炉房、小屋、标语牌、路灯、电线杆、公交站、栅栏、雪堆 |
| `assets_under.py` | 坑里和地下的道具：脚手架、冰、床、柜子、工作台、防爆门、壁灯、管道、标语 |
| `build_models.py` | 建模 + 导出 FBX（每个资产一个对象，材质名 = 贴图文件名，不嵌贴图） |
| `make_skinned_body.py` | `recycler_skinned`：带骨骼的蒙皮第一人称身体（骨架、关节补切线、按部位算权重、导出 FBX；`-- src.blend out.fbx 预览目录` 会摆姿势渲染检查） |
| `make_recycler.py` | `recycler_idle`：以肩关节为轴把手臂往下转（直接改顶点） |
| `render_previews.py` | FBX 统计 + 预览渲染 |
| `check_keypoints.py` | 关键点实测 |
| `make_docs.py` | 预览标注、总览、清单、授权记录 |

## 导出约定（和 Spec 一致）

- Blender 里模型正面朝 −Y，导出 `axis_forward='-Z', axis_up='Y', bake_space_transform=True, apply_unit_scale=True,
  apply_scale_options='FBX_SCALE_UNITS', mesh_smooth_type='FACE'`；Unity 坐标 = (−x, z, −y)，正面朝 Unity +Z。
- FBX 里的材质名 = `Textures/` 里的贴图名（不含扩展名），Unity 代码按名字找贴图换成 PSX 材质；FBX 不嵌贴图。
- 加新资产：在对应的 `assets_*.py` 里写一个 `@asset(...)` 函数（坐标按 Unity 写），用到的贴图要先在 `texdefs.TEX` 里登记，
  否则 `build_models.py` 会报错。
