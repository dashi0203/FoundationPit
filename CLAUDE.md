# FoundationPit — 给 Claude 的项目说明

- 第一人称 PSX 风格的垂直攀爬求生 + 实体物流 + 拆解造车游戏原型（2026-12-07 转向：没有地表小镇和经济，主角在坑底避难所醒来，往上爬、把车间一层层搬上去、最后造车离开），Unity 6（6000.3.x）+ URP。**设计见 `Docs/GDD.md`（每条标了 定 / 原型 / 待测 / 未做），进度和待办见 `Docs/DevLog.md`（每次会话结束前追加一节）**；`Prototype/Spec.md` 是美术和代码的约定，`Diagrams/` 是平台和控制台的示意图。设计有了新结论要同步 GDD。
- 用户是一个人开发。回复、文档、代码注释用中文；**游戏内文字（界面、提示、物品名）在代码里一律写英文**；场景里的招牌 / 铭牌是俄文（贴图）。
- **三种语言**（English / 简体中文 / Русский，F2 开发者菜单切换）：代码里的游戏文字一律经过 `Loc.T("...")` / `Loc.F("模板 {0}", …)`，英文本身就是键；译文在 `Resources/FoundationPit/Lang/{zh-Hans,ru}.txt`。**加了或改了游戏文字，跑 `python3 Tools/Loc/extract.py` 补表并把译文填上，`--check` 必须通过。**游戏里的实体手册（Tab 背包里那本）正文在 `Resources/FoundationPit/Manual/platform_{en,zh-Hans,ru}.txt`（页之间用单独一行 `---` 分开），改了三份一起改，并同步 `Docs/PlatformManual.md`。
- 尺度：1 单位 = 1 m。平台网格 1 大格 = 0.5 m，体素也是 0.5 m。说长度写 m。
- **规则全部在 `Assets/FoundationPit/Scripts/Sim`**（纯 C#，asmdef `noEngineReferences`，不要引用 UnityEngine）：`Hoist`（四缆张力、倾斜、弹跳、稳车热量、限位、急停）、`PlatformCargo`（旧的离散网格货物规则：滑动 / 倒下 / 掉落；2026-12-01 起平台货物改成刚体 `Game/PlatformPhysics`，先在 HoistLab 里做，游戏里接入后退役）、`PitEnvironment`（时间、温度驱动的风层 / 落冰；里面的全坑毒气潮汐 2026-12-07 取消了，毒气改成只在封着的房间里，代码还没退役）、`Voxel/PitVoxels`（解析函数生成体素坑 + 贪心合并）、`RailDurability`（护栏每一跨的耐久：撞弯、压断、等级）、`PitWind` / `HoistSway`（坑口风 + 隧道风、平台横向晃动；还没接进游戏，云端模拟 `dotnet run --project Tools/SwaySim`，结果在 `Docs/SwaySim/`）。改规则后跑 `dotnet run --project Tools/SimTests`，保证全部通过。
- 表现层 `Assets/FoundationPit/Scripts/Game`：`GameRoot` 是入口（`RuntimeInitializeOnLoadMethod`，任意场景 Play 自动搭好一切），每帧顺序固定：时间 → 规则（1/120 s 小步）→ 平台画面 → 人 → 交互 → 环境 → 界面。改了 C# 跑 `python3 Tools/UnityCompileCheck/check.py`（按 asmdef 分程序集编译，新 / 旧输入各一次）。`FoundationPit.Render`（URP 渲染特性）云端编不了，要用户在 Unity 里看。
- **HoistLab**：在 Unity 里新建空场景存成 `HoistLab`，Play 就进平台物理实验场景（`Game/LabRoot.cs`，`GameRoot.Boot` 按场景名分流）。刚体货物、风、晃动都在这里调。
- **IceLab**：新建空场景存成 `IceLab`，Play 就进攀冰实验场景（`Game/IceLab.cs`：只生成坑东边大冰瀑那一段 + 30 m、52 m 两块台子）。规则在 `Sim/IceClimb.cs`（只有一种冰、体力条、交替插镐、跳起插镐；**操作要简单，但攀爬过程要难**：难在路线、负重、生存状态和摔落的代价，2026-12-07 用户定）。
- 云端没有 Unity：表现层只能编译检查 + `Tools/PitPreview`（体素坑导出 OBJ，`render_layout.py` 在 Blender 里按代码坐标摆模型渲染）。汇报时说清楚哪些没在 Unity 里验证过。Blender（bpy）装在会话的 scratchpad venv 里，新会话要重新 `pip install bpy`。
- 美术：Blender 脚本在 `Tools/ArtGen/`，产出 `Assets/FoundationPit/Resources/FoundationPit/Models/{id}.fbx` 和 `Textures/{tex}.png`。**FBX 材质名 = 贴图名**，Unity 侧 `Mats.ForImported` 按名字换成 PSX 材质。模型缺失时 `Models.Spawn` 用盒子占位，游戏照样能跑。导出约定：模型正面朝 Blender −Y，`axis_forward='-Z', axis_up='Y', bake_space_transform=True`；Unity 坐标 = (−x, z, −y)。
- 贴图只用 CC0（Poly Haven）或自己生成的，来源记在 `Docs/ArtCredits.md`。
- **贴图一律双线性采样，不用临近采样（Point）**：PSX 着色器 / 滤镜（从 fishshop 来）自己会做 UV 量化，再用临近采样就重复了（2026-11-30 用户定）。代码里生成的贴图也一样。
- **没有高光**（PSX 着色器 `Resources/FoundationPit/PitPSXLit.shader` 从 fishshop 来，已删高光）。**生存状态只做一条 PEAK 式的体力条**（负重 / 饥饿 / 寒冷 / 受伤 / 毒气 / 疲劳各从右端占一段，占满 = 死亡 → 读上一个存档；2026-12-07 用户定），不做精神值。
- 角的编号（全项目统一，和图 2 一致，护栏门一侧为前，**站在护栏门口面朝平台里时**的左右；控制台 2026-12-01 起在 −x 边中间，操作时门在右手边）：0 = 1 号缆 左前 (+x, +z)，1 = 2 号 右前 (−x, +z)，2 = 3 号 右后 (−x, −z)，3 = 4 号 左后 (+x, −z)。
- **每次推送更新后，回复结尾必须附上给 Codex 的同步模板**（`Docs/CodexSync.md`，原样复制，**放在一个 ```text 代码框里方便用户一键复制**，并在代码框前注明这次的最新提交号和提交信息）。模板只做 fetch / switch / ff-only merge 和核对，不让 Codex 改任何文件。开发分支是 `claude/clever-mendel-pzrqic`，只允许快进，不 merge、不 force。
