using System.Collections.Generic;

namespace FoundationPit.Sim
{
    /// <summary>形状：盒子、立着的圆柱（桶、气瓶）、躺着的圆柱（管子，轴沿 x，会滚）。</summary>
    public enum ItemShape { Box, CylinderUpright, CylinderLying }

    /// <summary>一种货物。占格是 0.5 m 的大格（不转时 x × z）；刚体平台用 0.125 m 的小格（SubX / SubZ，0 = 大格 × 4）。</summary>
    public sealed class ItemDef
    {
        public int SubX, SubZ;    // 0.125 m 一格的占地（刚体平台 / HoistLab 用）；0 = SizeX × 4
        public ItemShape Shape;
        public int SubSizeX => SubX > 0 ? SubX : SizeX * 4;
        public int SubSizeZ => SubZ > 0 ? SubZ : SizeZ * 4;
        public string Id;
        public string Name;       // 游戏内文字（英文）
        public int SizeX = 1, SizeZ = 1;
        public float Height;      // m
        public float Mass;        // kg
        public float Friction;    // 静摩擦系数：tan(倾角) 超过它就滑
        public bool Fragile;      // 被冰砸、倒下、急停冲击会损坏
        public int Coupons;       // 交给配给站换的配给券
        public int Cash;          // 卖给收购车的现金
        public bool Carryable => Mass <= ItemCatalog.CarryLimit; // 抱得动；超过的只能拖

        /// <summary>高瘦的东西：底边 / 高 的比值，tan(倾角) 超过它就倒（沿较短的底边方向）。</summary>
        public float TipRatio(bool alongX, int rot)
        {
            int sx = rot % 2 == 0 ? SizeX : SizeZ;
            int sz = rot % 2 == 0 ? SizeZ : SizeX;
            float baseLen = (alongX ? sx : sz) * WorldLayout.Cell;
            return baseLen / System.Math.Max(0.05f, Height);
        }
    }

    public static class ItemCatalog
    {
        public const float CarryLimit = 60f;   // 超过 60 kg 只能拖着走
        public const float PlayerMass = 80f;
        public const float PlatformMass = 450f;
        public const float ConsoleMass = 60f;

        public static readonly List<ItemDef> All = new List<ItemDef>
        {
            new ItemDef { Id = "crate", Name = "Parts tote", SizeX = 1, SizeZ = 1, Height = 0.45f, Mass = 25f, Friction = 0.45f, Coupons = 2, Cash = 6 },
            new ItemDef { Id = "lathe", Name = "Bench lathe", SizeX = 2, SizeZ = 1, Height = 1.1f, Mass = 320f, Friction = 0.5f, Coupons = 3, Cash = 60 },
            new ItemDef { Id = "radiator", Name = "Cast-iron radiator", SizeX = 2, SizeZ = 1, Height = 0.6f, Mass = 60f, Friction = 0.4f, Coupons = 12, Cash = 8 },
            new ItemDef { Id = "instrument", Name = "Precision instrument", SizeX = 1, SizeZ = 1, Height = 0.4f, Mass = 18f, Friction = 0.35f, Fragile = true, Coupons = 2, Cash = 40 },
            new ItemDef { Id = "cable_spool", Name = "Copper cable spool", SizeX = 1, SizeZ = 1, Height = 0.5f, Mass = 70f, Friction = 0.3f, Coupons = 1, Cash = 30 },
            new ItemDef { Id = "ration_crate", Name = "Ration crate", SizeX = 1, SizeZ = 1, Height = 0.3f, Mass = 15f, Friction = 0.5f, Coupons = 6, Cash = 2 },
            new ItemDef { Id = "med_box", Name = "Medicine box", SizeX = 1, SizeZ = 1, Height = 0.25f, Mass = 6f, Friction = 0.35f, Coupons = 10, Cash = 3 },
            new ItemDef { Id = "child_bed", Name = "Child's iron bed", SizeX = 2, SizeZ = 1, Height = 0.8f, Mass = 25f, Friction = 0.45f, Coupons = 9, Cash = 4 },
            // ---- 2026-12-01：刚体平台 / HoistLab 用的一批（0.125 m 小格；旧的离散网格按 SizeX / SizeZ 向上取整） ----
            // 延伸用的木板：搭在扶手上、伸出平台外面（护栏以上随便伸，坑壁那面不行）。长木板 3.5 m，比平台宽，能架在左右两边的扶手上
            new ItemDef { Id = "board", Name = "Board", SizeX = 4, SizeZ = 1, SubX = 16, SubZ = 2, Height = 0.05f, Mass = 9f, Friction = 0.55f, Coupons = 1, Cash = 0 },
            new ItemDef { Id = "long_board", Name = "Long board", SizeX = 7, SizeZ = 1, SubX = 28, SubZ = 2, Height = 0.05f, Mass = 15f, Friction = 0.55f, Coupons = 1, Cash = 0 },
            new ItemDef { Id = "sandbag", Name = "Sandbag", SizeX = 1, SizeZ = 1, SubX = 4, SubZ = 2, Height = 0.2f, Mass = 25f, Friction = 0.8f, Coupons = 0, Cash = 0 },
            new ItemDef { Id = "steel_pipe", Name = "Steel pipe", SizeX = 4, SizeZ = 1, SubX = 16, SubZ = 1, Height = 0.125f, Mass = 14f, Friction = 0.25f, Shape = ItemShape.CylinderLying, Coupons = 1, Cash = 5 },
            new ItemDef { Id = "gas_cylinder", Name = "Gas cylinder", SizeX = 1, SizeZ = 1, SubX = 2, SubZ = 2, Height = 0.9f, Mass = 32f, Friction = 0.3f, Shape = ItemShape.CylinderUpright, Coupons = 4, Cash = 12 },
            new ItemDef { Id = "oil_drum", Name = "Oil drum", SizeX = 1, SizeZ = 1, SubX = 4, SubZ = 4, Height = 0.8f, Mass = 55f, Friction = 0.3f, Shape = ItemShape.CylinderUpright, Coupons = 5, Cash = 10 },
            new ItemDef { Id = "tinned_food", Name = "Tinned food", SizeX = 1, SizeZ = 1, SubX = 2, SubZ = 2, Height = 0.25f, Mass = 5f, Friction = 0.4f, Coupons = 3, Cash = 1 },
            new ItemDef { Id = "brass_valve", Name = "Brass valve", SizeX = 1, SizeZ = 1, SubX = 2, SubZ = 2, Height = 0.25f, Mass = 7f, Friction = 0.3f, Coupons = 1, Cash = 9 },
            new ItemDef { Id = "firebricks", Name = "Firebricks", SizeX = 1, SizeZ = 1, SubX = 2, SubZ = 4, Height = 0.25f, Mass = 18f, Friction = 0.65f, Coupons = 4, Cash = 1 },
            new ItemDef { Id = "mine_lamp", Name = "Miner's lamp", SizeX = 1, SizeZ = 1, SubX = 2, SubZ = 2, Height = 0.3f, Mass = 2f, Friction = 0.4f, Fragile = true, Coupons = 2, Cash = 6 },
            new ItemDef { Id = "typewriter", Name = "Typewriter", SizeX = 1, SizeZ = 1, SubX = 4, SubZ = 2, Height = 0.25f, Mass = 11f, Friction = 0.45f, Fragile = true, Coupons = 1, Cash = 25 },
        };

        static Dictionary<string, ItemDef> byId;

        public static ItemDef Get(string id)
        {
            if (byId == null)
            {
                byId = new Dictionary<string, ItemDef>();
                foreach (var d in All) byId[d.Id] = d;
            }
            return byId.TryGetValue(id, out var def) ? def : null;
        }
    }
}
