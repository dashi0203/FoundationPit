# 基坑（The Foundation Pit）— 原型

第一人称 PSX 风格的地下垂直探索 + 实体物流原型。Unity 6 + URP。场景全部由代码搭建：**打开任意场景点 Play 就能玩**。

**怎么玩：看 `Docs/Manual.md`（说明书）和 `Docs/PlatformManual.md`（升降平台操作手册）。**

设计讨论和示意图见 `Docs/`：
- `Docs/GDD.md`：游戏设计文档（设计讨论的结论）
- `Docs/DevLog.md`：开发日志（进度、待验证、下一步）
- `Docs/Prototype/Spec.md`：世界布局、坐标约定、美术资产清单（美术和代码之间的约定）
- `Docs/Diagrams/`：竖井剖面、平台俯视、控制台布局
- `Docs/Prototype/TestChecklist.md`：在 Unity 里逐项验证的清单

## 在 Unity 里打开

1. Unity Hub → **New project** → 模板选 **Universal 3D**，版本用 6000.3.x（和 fishshop 一样），建在一个新文件夹里。建好以后先关掉 Unity。
2. 在这个新工程的文件夹里打开终端，把仓库的内容覆盖进去（不会动工程自己的 `ProjectSettings`、`Packages`）：

   ```bash
   git init
   ```

   ```bash
   git remote add origin https://github.com/dashi0203/FoundationPit.git
   ```

   ```bash
   git fetch origin claude/clever-mendel-pzrqic
   ```

   ```bash
   git checkout -f -B claude/clever-mendel-pzrqic FETCH_HEAD
   ```

3. 打开工程，等导入完成。
4. PSX 后处理会在打开工程时自动加到 URP 渲染器上。参数在菜单 **FoundationPit → PSX Settings**（选中渲染器，Inspector 里的 *Psx Post Feature*）。
5. 打开 `SampleScene`（或任意场景）→ **Play**。开头会显示 “Digging the pit…”，体素大坑生成完（几秒）就能动。

模板场景里自带的相机、灯会被自动关掉。

## 操作

| 按键 | 作用 |
|---|---|
| WASD / 鼠标 | 走 / 看 |
| Shift / Ctrl / 空格 | 跑 / 蹲 / 跳 |
| 左键 | 拿起货物；拿着时放下（对着平台 = 吸附到 0.5 m 网格） |
| R | 拿着时转 90° |
| 右键 | 扔在脚边 |
| F | 给平台上的货绑带 / 解带（一共 6 条） |
| E | 开关护栏门 |
| Tab | 背包（塔科夫式网格，平台操作手册在里面，双击打开） |
| L | 头灯 |
| 按住 T | 时间快进（调试） |
| F1 / F2 / F3 / F4 | 操作说明 / 开发者菜单（语言：English · 简体中文 · Русский）/ 调试数字 / PSX 开关 |

**控制台**（直接对着机器操作：准星对准控件，手够得着就按住左键拖；够不着会提示走近一点）：
- ① 电源闸刀：往上拖合闸
- ② 主令手柄：上下拖，上 3 挡、下 3 挡，0 挡抱闸；滚轮一格一挡
- ③ 限位夹（右边立柱）：红色管下行、蓝色管上行，拖到目标深度，滚轮 0.5 m 一格；碰到就断电停车，前 10 m 敲铃
- ④ 微调手轮：绕圈摇，顺时针往上，一圈 0.5 m，平台连续跟着走（手柄在 0 挡时，否则锁死）
- ⑤ STOP：点一下急停；急停或跳闸以后再点一下 = 拧开复位
- 2 × 2 表盘：四台稳车的负荷（左后 4 / 右后 3 / 左前 1 / 右前 2），下面的灯越亮越热

## 原型里有什么

- **大坑**：半径 30 m、深 150 m 的体素坑（0.5 m 一格，相邻面合并），北边是提升线的混凝土衬砌墙。
- **停靠层**：浅层基地 12 m、B1 宿舍 40 m、B2 医院 75 m（东边有一段破脚手架通到壁龛）、B3 车间 110 m、核心居住区大门 145 m（打不开，门缝透出暖光）。
- **平台**：四根钢缆吊着、两根稳绳导向。四角张力按质心算，钢缆越深越软 → 越深越斜、装重货沉得越多；起停和急停会让平台弹跳；货物在网格上按规则滑动、倒下、从开着的门洞掉下去。
- **四台稳车**：每台各自积热，偏心的平台跑不快；进红区跳闸并损伤钢缆，伤多了会断。
- **一天 24 分钟**：温度驱动毒气潮汐（凌晨退到 140 m，下午涨到 70 m）、风层（北壁 50 m、63 m 两条风巷吹出来的风，越暖越强；平台会横着晃）、落冰（早上回暖时，55 m 渗水点以下）。
- **地表**：永久雪天和暴风雪；小镇里有配给站（配给券）和每三天来一次的收购车（现金）。
- **身体**：毒气里滤毒罐会耗尽；被冰砸、摔落会受伤；倒下会在自己家门口醒来，手上的东西没了。

## 开发

- 规则（纯 C#，不引用 UnityEngine）：`Assets/FoundationPit/Scripts/Sim`，测试 `dotnet run --project Tools/SimTests`
- 表现层：`Assets/FoundationPit/Scripts/Game`；编译检查 `python3 Tools/UnityCompileCheck/check.py`
- 美术：`Tools/ArtGen/`（Blender 脚本，生成 `Resources/FoundationPit/Models` 和 `Textures`），预览图在 `Docs/ArtPreview/`
- 云端布局预览：`Tools/PitPreview/`（把体素坑和模型按代码坐标摆进 Blender 渲染）
