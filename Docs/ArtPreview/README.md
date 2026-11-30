# 美术资产清单

由 `Tools/ArtGen/build_all.sh` 生成，数字是**导出以后**直接解析 FBX 量的（Unity 坐标：x 右、y 上、z 前，单位 m）。
包围盒写成 宽（x）× 高（y）× 深（z），后面是最小 / 最大坐标，能看出原点在哪。
总览：[_sheet.png](_sheet.png)。每张预览图上画了原点和 Unity 轴（+X 红、+Y 绿、+Z 蓝）。


## 坑和平台

| id | 规格 | 实际尺寸 宽×高×深 (m) | x 范围 | y 范围 | z 范围 | 三角面 | 贴图（= 材质名） |
|---|---|---|---|---|---|---|---|
| [`platform`](platform.png) | 3 × 3，原点 = 甲板上表面中心 | 3.67 × 1.41 × 3.10 | -1.84 … 1.84 | -0.25 … 1.16 | -1.55 … 1.55 | 928 | `tex_paint_yellow`、`tex_platform_deck`、`tex_steel_dark` |
| [`landing`](landing.png) | 4 × 1.4 × 3，原点 = 门框底边中心、与坑壁平齐 | 4.00 × 3.22 × 2.00 | -2.00 … 2.00 | -0.22 … 3.00 | -0.60 … 1.40 | 272 | `tex_checker_plate`、`tex_concrete_old`、`tex_paint_yellow`、`tex_steel_dark` |
| [`scaffold_frame`](scaffold_frame.png) | 2 × 1 × 2 锈蚀钢管脚手架一节 | 2.02 × 2.02 × 1.04 | -1.01 … 1.01 | 0.00 … 2.02 | -0.52 … 0.52 | 528 | `tex_iron_dark`、`tex_steel_rust` |
| [`scaffold_plank`](scaffold_plank.png) | 2 × 0.25 × 0.05 旧木跳板 | 2.00 × 0.05 × 0.25 | -1.00 … 1.00 | -0.00 … 0.05 | -0.13 … 0.13 | 36 | `tex_iron_dark`、`tex_wood_old` |
| [`scaffold_plank_broken`](scaffold_plank_broken.png) | 2 × 0.25 × 0.05 断裂、开裂的跳板 | 2.00 × 0.15 × 0.25 | -1.00 … 1.00 | -0.02 … 0.13 | -0.13 … 0.13 | 130 | `tex_atlas_props`、`tex_iron_dark`、`tex_wood_old` |
| [`icicles`](icicles.png) | 2 × 0.5 × 1.5 一簇冰挂，原点在顶部中心，往下挂 | 2.00 × 1.50 × 0.50 | -1.00 … 1.00 | -1.50 … 0.00 | -0.25 … 0.25 | 332 | `tex_ice` |
| [`ice_chunk`](ice_chunk.png) | 0.4 m 掉下来的冰块 | 0.40 × 0.30 × 0.34 | -0.20 … 0.20 | 0.00 … 0.30 | -0.17 … 0.17 | 32 | `tex_ice` |

## 地表（井架 / 稳车房）

| id | 规格 | 实际尺寸 宽×高×深 (m) | x 范围 | y 范围 | z 范围 | 三角面 | 贴图（= 材质名） |
|---|---|---|---|---|---|---|---|
| [`headframe`](headframe.png) | 原点 = 提升线在地面上的点；腿 x∈[-5,5] z∈[5,15]；悬臂 z∈[-2,3]；天轮梁 y = 22 | 10.00 × 23.53 × 17.17 | -5.00 … 5.00 | -0.40 … 23.13 | -2.17 … 15.00 | 3498 | `tex_concrete_old`、`tex_paint_yellow`、`tex_steel_dark` |
| [`winch_house`](winch_house.png) | 12 × 8 × 6，原点 = 正面墙底边中心，往 -Z 延伸 8 m；正面 y 2.2–3.0、x ±4.5 钢缆口；卷筒 (±1/±3, 1.3, -3) | 12.75 × 6.01 × 8.82 | -6.05 … 6.70 | -0.05 … 5.96 | -8.24 … 0.58 | 1640 | `tex_atlas_building`、`tex_brick`、`tex_corrugated_rust`、`tex_snow`、`tex_steel_dark` |

## 货物

| id | 规格 | 实际尺寸 宽×高×深 (m) | x 范围 | y 范围 | z 范围 | 三角面 | 贴图（= 材质名） |
|---|---|---|---|---|---|---|---|
| [`crate`](crate.png) | 1 × 1 格（0.5 × 0.5），高 0.45 | 0.50 × 0.45 × 0.50 | -0.25 … 0.25 | 0.00 … 0.45 | -0.25 … 0.25 | 316 | `tex_atlas_props`、`tex_iron_dark`、`tex_paint_blue` |
| [`lathe`](lathe.png) | 2 × 1 格（1.0 × 0.5），高 1.1 | 0.98 × 1.10 × 0.46 | -0.49 … 0.49 | 0.00 … 1.10 | -0.24 … 0.22 | 470 | `tex_atlas_props`、`tex_iron_dark`、`tex_paint_green` |
| [`radiator`](radiator.png) | 2 × 1 格（1.0 × 0.5），高 0.6 | 0.98 × 0.61 × 0.48 | -0.49 … 0.49 | 0.00 … 0.61 | -0.24 … 0.24 | 616 | `tex_iron_dark`、`tex_steel_rust`、`tex_wood_old` |
| [`instrument`](instrument.png) | 1 × 1 格（0.5 × 0.5），高 0.4，易碎 | 0.46 × 0.41 × 0.45 | -0.23 … 0.23 | 0.00 … 0.41 | -0.20 … 0.25 | 326 | `tex_atlas_props`、`tex_console_paint`、`tex_iron_dark` |
| [`cable_spool`](cable_spool.png) | 1 × 1 格（0.5 × 0.5），高 0.5 | 0.50 × 0.49 × 0.49 | -0.25 … 0.25 | 0.00 … 0.49 | -0.25 … 0.25 | 137 | `tex_atlas_props`、`tex_wood_planks` |
| [`ration_crate`](ration_crate.png) | 1 × 1 格（0.5 × 0.5），高 0.3 | 0.50 × 0.31 × 0.48 | -0.25 … 0.25 | 0.00 … 0.31 | -0.24 … 0.24 | 232 | `tex_atlas_props`、`tex_wood_old`、`tex_wood_planks` |
| [`med_box`](med_box.png) | 1 × 1 格（0.5 × 0.5），高 0.25 | 0.48 × 0.25 × 0.42 | -0.24 … 0.24 | 0.00 … 0.25 | -0.21 … 0.21 | 160 | `tex_atlas_props`、`tex_iron_dark`、`tex_paint_white` |
| [`child_bed`](child_bed.png) | 2 × 1 格（1.0 × 0.5），高 0.8，高瘦易倒 | 0.99 × 0.80 × 0.49 | -0.49 … 0.49 | 0.00 … 0.80 | -0.25 … 0.25 | 390 | `tex_atlas_props`、`tex_fabric`、`tex_paint_white` |

## 小镇

| id | 规格 | 实际尺寸 宽×高×深 (m) | x 范围 | y 范围 | z 范围 | 三角面 | 贴图（= 材质名） |
|---|---|---|---|---|---|---|---|
| [`ration_station`](ration_station.png) | 8 × 6 × 4；正面出货窗口 1.2 × 0.8，窗台 1.05 m，外面 0.4 m 台面；ПУНКТ ВЫДАЧИ | 8.62 × 4.38 × 6.55 | -4.50 … 4.12 | 0.00 … 4.38 | -3.12 … 3.43 | 478 | `tex_atlas_building`、`tex_concrete_old`、`tex_plaster`、`tex_snow`、`tex_steel_dark` |
| [`capital_truck`](capital_truck.png) | 2.5 × 7.5 × 3.4；车头 +Z；后门打开；后厢地板 1.2 m，后厢 z ∈ [-3.75, -0.5] | 2.66 × 3.41 × 7.55 | -1.33 … 1.33 | 0.00 … 3.41 | -3.80 … 3.75 | 566 | `tex_truck` |
| [`apartment_block`](apartment_block.png) | 40 × 12 × 15，五层赫鲁晓夫楼（背景），窗户靠贴图 | 40.20 × 17.30 × 13.30 | -20.10 … 20.10 | 0.00 … 17.30 | -6.10 … 7.20 | 354 | `tex_atlas_building`、`tex_concrete_old`、`tex_facade_panel`、`tex_plaster`、`tex_snow`、`tex_steel_dark` |
| [`boiler_house`](boiler_house.png) | 10 × 8 × 6 砖砌锅炉房 + 25 m 砖烟囱 | 10.24 × 25.00 × 11.38 | -5.12 … 5.12 | 0.00 … 25.00 | -4.42 … 6.96 | 1011 | `tex_atlas_building`、`tex_atlas_props`、`tex_brick`、`tex_concrete_old`、`tex_roof_tin`、`tex_snow`、`tex_steel_dark` |
| [`player_house`](player_house.png) | 6 × 5 × 4.5 木屋 + 砖勒脚，坡屋顶积雪 | 6.55 × 4.50 × 5.40 | -3.45 … 3.10 | 0.00 … 4.50 | -2.55 … 2.85 | 606 | `tex_atlas_building`、`tex_brick`、`tex_concrete_old`、`tex_roof_tin`、`tex_snow`、`tex_wood_old`、`tex_wood_planks` |
| [`slogan_board`](slogan_board.png) | 牌面 12 × 0.3 × 4，立在 3 m 高的支架上（总高 7 m） | 12.16 × 7.40 × 1.70 | -6.08 … 6.08 | -0.20 … 7.20 | -1.40 … 0.30 | 352 | `tex_concrete_old`、`tex_slogan_board`、`tex_snow`、`tex_steel_dark` |
| [`lamp_post`](lamp_post.png) | 高 6，苏式弯臂路灯 | 0.56 × 6.06 × 2.20 | -0.28 … 0.28 | 0.00 … 6.06 | -0.17 … 2.03 | 208 | `tex_atlas_props`、`tex_concrete_old`、`tex_snow`、`tex_steel_dark` |
| [`power_pole`](power_pole.png) | 高 9，木电线杆 + 横担 + 瓷瓶 | 2.40 × 8.98 × 0.60 | -1.20 … 1.20 | 0.00 … 8.98 | -0.30 … 0.30 | 700 | `tex_iron_dark`、`tex_paint_white`、`tex_wood_old` |
| [`bus_stop`](bus_stop.png) | 4 × 1.5 × 2.6 混凝土公交站棚 | 4.33 × 2.65 × 1.65 | -2.10 … 2.23 | -0.05 … 2.60 | -0.85 … 0.80 | 160 | `tex_atlas_building`、`tex_concrete_old`、`tex_paint_blue`、`tex_snow`、`tex_steel_dark`、`tex_wood_planks` |
| [`fence`](fence.png) | 2 × 0.1 × 1.2 一段木栅栏 | 2.00 × 1.20 × 0.08 | -1.00 … 1.00 | 0.00 … 1.20 | -0.05 … 0.03 | 174 | `tex_snow`、`tex_wood_old`、`tex_wood_planks` |
| [`snowbank`](snowbank.png) | 4 × 2 × 1 雪堆 | 4.00 × 1.00 × 2.00 | -2.00 … 2.00 | 0.00 … 1.00 | -1.00 … 1.00 | 80 | `tex_snow` |

## 地下

| id | 规格 | 实际尺寸 宽×高×深 (m) | x 范围 | y 范围 | z 范围 | 三角面 | 贴图（= 材质名） |
|---|---|---|---|---|---|---|---|
| [`bunk_bed`](bunk_bed.png) | 2 × 0.9 × 1.6 铁架双层床 | 2.00 × 1.60 × 0.90 | -1.00 … 1.00 | 0.00 … 1.60 | -0.45 … 0.45 | 332 | `tex_atlas_props`、`tex_fabric`、`tex_paint_blue`、`tex_plaster` |
| [`hospital_bed`](hospital_bed.png) | 2 × 0.9 × 0.9 医院病床 | 1.98 × 0.90 × 0.93 | -0.99 … 0.99 | 0.00 … 0.90 | -0.46 … 0.46 | 322 | `tex_atlas_props`、`tex_fabric`、`tex_iron_dark`、`tex_paint_white`、`tex_wood_planks` |
| [`med_cabinet`](med_cabinet.png) | 0.8 × 0.4 × 1.8 玻璃门药品柜 | 0.80 × 1.80 × 0.42 | -0.40 … 0.40 | 0.00 … 1.80 | -0.20 … 0.22 | 156 | `tex_atlas_props`、`tex_iron_dark`、`tex_paint_white` |
| [`workbench`](workbench.png) | 2 × 0.8 × 0.9 车间工作台 + 台虎钳 | 2.00 × 0.90 × 0.83 | -1.00 … 1.00 | 0.00 … 0.90 | -0.40 … 0.43 | 272 | `tex_atlas_props`、`tex_iron_dark`、`tex_steel_rust`、`tex_wood_old`、`tex_wood_planks` |
| [`locker`](locker.png) | 0.5 × 0.5 × 1.8 铁皮更衣柜 | 0.48 × 1.80 × 0.48 | -0.24 … 0.24 | 0.00 … 1.80 | -0.22 … 0.26 | 86 | `tex_atlas_props`、`tex_iron_dark`、`tex_paint_blue` |
| [`core_door`](core_door.png) | 3 × 0.5 × 3 防爆门，圆形手轮，门缝透暖光 | 3.00 × 3.00 × 0.50 | -1.50 … 1.50 | 0.00 … 3.00 | -0.25 … 0.25 | 350 | `tex_atlas_props`、`tex_steel_dark` |
| [`wall_lamp`](wall_lamp.png) | 0.25 × 0.15 × 0.25 带铁丝罩的防爆壁灯（背板在 z = -0.075） | 0.25 × 0.25 × 0.15 | -0.12 … 0.12 | 0.00 … 0.25 | -0.08 … 0.08 | 396 | `tex_atlas_props`、`tex_iron_dark` |
| [`pipe_run`](pipe_run.png) | 4 × 0.25 × 0.25 沿墙管道（带法兰），管中心 (y 0.125, z 0) | 4.00 × 0.24 × 0.25 | -2.00 … 2.00 | 0.00 … 0.25 | -0.12 … 0.12 | 316 | `tex_iron_dark`、`tex_steel_rust` |
| [`slogan_banner`](slogan_banner.png) | 3 × 0.05 × 0.8 隧道墙上的标语：ЗА ОБЩИЙ ДОМ ПРОЛЕТАРИАТА | 3.10 × 0.80 × 0.04 | -1.55 … 1.55 | 0.00 … 0.80 | -0.03 … 0.01 | 56 | `tex_iron_dark`、`tex_slogan_banner` |

## 人物

| id | 规格 | 实际尺寸 宽×高×深 (m) | x 范围 | y 范围 | z 范围 | 三角面 | 贴图（= 材质名） |
|---|---|---|---|---|---|---|---|
| [`recycler_idle`](recycler_idle.png) | 由 Recycler.blend 改成手臂下垂的站姿 | 0.76 × 1.80 × 0.36 | -0.38 … 0.38 | 0.00 … 1.80 | -0.23 … 0.13 | 520 | `tex_recycler` |

## 关键点实测（代码直接用的数字）

由 `Tools/ArtGen/check_keypoints.py` 把 FBX 重新导入后量的，模型局部 Unity 坐标（m）。

| 资产 | 项目 | 规格 | 实测 |
|---|---|---|---|
| `platform` | 甲板上表面 | y = 0，3 × 3 | y = 0，x -1.5 … 1.5，z -1.5 … 1.5 |
| | 前边（+Z）门洞 | x ∈ [−0.5, 0.5] | 护栏只覆盖 x [-1.55, -0.5]、[0.5, 1.55] → 门洞 x ∈ [-0.5, 0.5] |
| | 四角吊耳孔心 | (±1.5, 1.1, ±1.5) | (-1.5, 1.105, -1.5)、(-1.5, 1.105, 1.5)、(1.5, 1.105, -1.5)、(1.5, 1.105, 1.5) |
| | 稳绳导向套 | (±1.75, 0.3, 0) | (-1.75, 0.3, 0)、(1.75, 0.3, 0) |
| `landing` | 门框 | 宽 4、高 3、厚 0.6，前脸与坑壁平齐 | x -2 … 2、y 0 … 3、z -0.6 … 0（前脸 z = 0） |
| | 洞口 | — | x -1.5 / 1.5，顶 y = 2.6 |
| | 停靠平台走面 | 往 +Z 伸 1.4 m，顶 y = 0 | y = 0，x -1.5 … 1.5，z 0 … 1.4 |
| `headframe` | 基础（四条腿） | x ∈ [−5, 5]、z ∈ [5, 15] | x -5 … 5、z 5 … 15 |
| | 天轮梁顶面 | y = 22 | y = 22.0（走台板面 22.03） |
| | 钢缆天轮轴座（轴心） | (±1.5, 22, ±1.5) 上方；代码 `SheaveCenter` = (±1.5, 22.25, ±1.5 + 0.45) | (-1.5, 22.25, -1.05)、(1.5, 22.25, -1.05)、(-1.5, 22.25, 1.95)、(1.5, 22.25, 1.95) |
| | 稳绳天轮托架 | (±1.75, 22.4, 0) | x -2.2 … -1.65、y 22.34 … 22.46、z -0.1 … 0.1、x 1.65 … 2.2、y 22.34 … 22.46、z -0.1 … 0.1 |
| `winch_house` | 正面墙（砖勒脚外皮） | z = 0，房子往 −Z 延伸 8 m | z = 0；整体 z -8.24 … 0.582 |
| | 钢缆口 | y 2.2–3.0、x ±4.5 | x -4.5 / 4.5、y 2.2 / 3 |
| | 卷筒中心（直径 1.2、宽 1.2） | (−3/−1/1/3, 1.3, −3) | (-3, 1.3, -3)、(-1, 1.3, -3)、(1, 1.3, -3)、(3, 1.3, -3) |
| `ration_station` | 出货窗口洞 | 宽 1.2、高 0.8、窗台 1.05 | x -0.6 … 0.6、y 1.05 … 1.85、z 2.7 … 3（正面墙外皮 z = 3） |
| | 窗外台面 | 0.4 m 深 | 顶面 y = 1.05，x -0.9 … 0.9，z 2.98 … 3.4 |
| | 牌子 ПУНКТ ВЫДАЧИ | 窗口上方 | x -1.3 … 1.3、y 2.325 … 2.975、z = 3.063 |
| `capital_truck` | 后厢地板 | y = 1.2，z ∈ [−3.75, −0.5] | y = 1.2，x -1.25 … 1.25，z -3.75 … -0.5；后门口净宽 x -1.15/1.15，厢内没有障碍物 |

## 说明和已知偏差

- **包围盒包括所有附属件**，所以有几个比规格尺寸大，主体是对的：
  - `boiler_house`：深度里算上了门前地上的煤堆（z 4.2–7.0）和屋顶挑檐；房子本身 10.2 × 6.0 × 8.8（含挑檐），烟囱顶 25 m。
  - `apartment_block`：高度里算上了屋顶的电视天线（到 17.3 m），深度里算上了单元门雨棚和台阶（+1.2 m）；楼身 40 × 15 × 12。
  - `winch_house`：x 到 +6.7 是侧门的台阶和雨棚；砖墙外皮 x ±6、z 0 … −8。
  - `ration_station`：x 到 −4.5 是侧门的台阶和雨棚，z 到 3.43 是窗外台面和牌子，高 4.38 是屋顶通风管；墙身 8 × 3.6（+女儿墙）× 6。
  - `capital_truck`：宽 2.66 是两扇打开贴在车厢两侧的后门；车厢本身宽 2.5。
  - `platform`：宽 3.67 是左右两个稳绳导向套（x ±1.75）。
  - `core_door`：门扇整体缩进门框里，手轮外沿正好到 z = 0.25（总深 0.5）。门的背面（−Z）没做，是贴着岩壁装的。
- **井架天轮**：规格写的是"钢缆天轮在 (±1.5, 22, ±1.5) 上方"。模型里的轴座按 `HoistView.SheaveCenter` 放：轮心 (±1.5, 22.25, ±1.5 + 0.45)、
  轮半径 0.45，提升缆从轮子 −Z 一侧竖直垂到 (±1.5, ·, ±1.5)。轴座下面的短横梁在轮心前后 0.62 m，轮缘和钢缆都碰不到；
  稳绳天轮 (±1.75, 22.4, 0) 只在外侧做托架（后面两根提升缆从旁边斜着穿过去）。
- `landing`：停靠平台甲板宽 3 m（x ±1.5，栏杆在 x ±1.47），代码里的走面碰撞体是 3.9 m 宽。门框后面埋进岩壁的悬臂梁端头没封（看不见）。
- `ration_station`：出货窗口的混凝土洞口是 x ±0.6、y 1.05–1.85；洞口里有一圈 1 cm 的铁皮窗框，净空 x ±0.59、y 1.05–1.845。
  窗外台面顶 y = 1.05，外沿 z = 3.4，台面外半边（z 3.2–3.4）上有一层 3 cm 的积雪。


## 贴图

| 贴图 | 尺寸 | 一张代表 | 来源 |
|---|---|---|---|
| `tex_rock` | 128 × 128 | 2.0 m | Poly Haven `cliff_side` |
| `tex_rock_dark` | 128 × 128 | 2.0 m | Poly Haven `dark_rock` |
| `tex_concrete_wall` | 128 × 128 | 2.0 m | Poly Haven `concrete_slab_wall`、Poly Haven `dirty_concrete` |
| `tex_snow` | 128 × 128 | 2.0 m | Poly Haven `snow_02` |
| `tex_frozen_soil` | 128 × 128 | 2.0 m | Poly Haven `brown_mud_02`、Poly Haven `snow_03` |
| `tex_console_paint` | 128 × 128 | 1.0 m | Poly Haven `green_metal_rust` |
| `tex_gauge_face` | 128 × 128 | 图集 / 整张 | PIL 自己画 |
| `tex_digits` | 40 × 528 | 图集 / 整张 | PIL 自己画 |
| `tex_digits_red` | 40 × 528 | 图集 / 整张 | PIL 自己画 |
| `tex_column_scale` | 64 × 512 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_plan` | 256 × 227 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_title` | 512 × 64 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_vkl` | 128 × 32 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_khod` | 64 × 320 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_tochno` | 128 × 32 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_stop` | 128 × 32 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_pitanie` | 128 × 32 | 图集 / 整张 | PIL 自己画 |
| `tex_plate_glubina` | 128 × 32 | 图集 / 整张 | PIL 自己画 |
| `tex_steel_dark` | 128 × 128 | 1.0 m | Poly Haven `rusty_metal_05` |
| `tex_steel_rust` | 128 × 128 | 2.0 m | Poly Haven `rust_coarse_01` |
| `tex_paint_yellow` | 128 × 128 | 1.0 m | Poly Haven `rusty_metal_03` |
| `tex_checker_plate` | 128 × 128 | 1.0 m | Poly Haven `metal_plate` |
| `tex_platform_deck` | 256 × 256 | 3.0 m | Poly Haven `metal_plate`、Poly Haven `rusty_metal_03` |
| `tex_concrete_old` | 128 × 128 | 2.0 m | Poly Haven `dirty_concrete` |
| `tex_brick` | 128 × 128 | 1.5 m | Poly Haven `factory_brick` |
| `tex_corrugated_rust` | 128 × 128 | 2.0 m | Poly Haven `rusty_corrugated_iron`、Poly Haven `corrugated_iron_02` |
| `tex_roof_tin` | 128 × 128 | 2.0 m | Poly Haven `corrugated_iron_02` |
| `tex_wood_planks` | 128 × 128 | 2.0 m | Poly Haven `weathered_planks` |
| `tex_wood_old` | 128 × 128 | 2.0 m | Poly Haven `old_planks_02` |
| `tex_plaster` | 128 × 128 | 2.0 m | Poly Haven `grey_plaster` |
| `tex_iron_dark` | 128 × 128 | 1.0 m | Poly Haven `rusty_metal_04` |
| `tex_paint_white` | 128 × 128 | 1.0 m | Poly Haven `rusty_metal_02` |
| `tex_paint_green` | 128 × 128 | 1.0 m | Poly Haven `green_metal_rust` |
| `tex_paint_blue` | 128 × 128 | 1.0 m | Poly Haven `blue_metal_plate` |
| `tex_fabric` | 128 × 128 | 1.0 m | PIL 自己画 |
| `tex_ice` | 128 × 128 | 1.0 m | PIL 自己画 |
| `tex_facade_panel` | 256 × 256 | 图集 / 整张 | PIL 画 + Poly Haven `concrete_panels`、Poly Haven `dirty_concrete` |
| `tex_atlas_building` | 256 × 256 | 图集 / 整张 | PIL 画 + Poly Haven `grey_plaster`、Poly Haven `weathered_planks`、Poly Haven `rusty_metal_04`、Poly Haven `old_planks_02` |
| `tex_atlas_props` | 256 × 256 | 图集 / 整张 | PIL 画 + Poly Haven `rust_coarse_01`、Poly Haven `blue_metal_plate`、Poly Haven `weathered_planks` |
| `tex_truck` | 256 × 256 | 图集 / 整张 | PIL 画 + Poly Haven `metal_plate` |
| `tex_slogan_board` | 256 × 86 | 图集 / 整张 | PIL 画 + Poly Haven `rusty_metal_04`、Poly Haven `rust_coarse_01` |
| `tex_slogan_banner` | 256 × 64 | 图集 / 整张 | PIL 自己画 |
| `tex_recycler` | 256 × 256 | 图集 / 整张 | Art/Characters/Recycler/Recycler_Albedo.png 缩小 |
