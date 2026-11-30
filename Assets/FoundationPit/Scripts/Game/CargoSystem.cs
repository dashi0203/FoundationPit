using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 货物的画面和搬运。
    ///  - 平台上的货：状态只在 PlatformCargo 里（网格是唯一真实的状态）；画面挂在平台下面，滑动 / 倒下用插值表现；
    ///  - 平台外的货（地上、隧道里、停靠平台上）：普通刚体，随便摆；
    ///  - 掉下平台的货：变成刚体，真的掉下去；
    ///  - 手上的货：抱得动的（≤ 60 kg）举在面前；太重的在身前拖着走，越重走得越慢。
    /// 交货点：配给站窗口的台面（配给券）、收购车的后厢（现金，只在收购车在的时候）。
    /// </summary>
    public sealed class CargoSystem
    {
        public sealed class ItemView
        {
            public ItemDef Def;
            public GameObject Go;
            public Transform Visual;     // 模型（倒下、抖动转这一层）
            public Rigidbody Body;
            public int Uid = -1;          // 在平台上时 = CargoItem.Uid
            public float Damage;
            public int Rot;
            public GameObject Strap;
            public Vector3 SlideFrom;
            public float SlideT = 1f;
        }

        public sealed class DeliveryZone
        {
            public string Name;
            public bool Truck;
            public Bounds Area;
            public System.Func<bool> Open;
        }

        readonly Transform world;
        readonly PlatformCargo cargo;
        readonly HoistView hoist;
        readonly AudioBank audio;
        readonly Economy economy;
        public readonly List<ItemView> Loose = new List<ItemView>();
        public readonly Dictionary<int, ItemView> OnPlatform = new Dictionary<int, ItemView>();
        public readonly List<DeliveryZone> Zones = new List<DeliveryZone>();
        public ItemView Carried { get; private set; }
        /// <summary>世界（体素）还没建好时，散着的货先冻住，免得穿过还不存在的地板。</summary>
        public bool Frozen = true;
        public int CarryRot;
        public string LastMessage;
        readonly LineRenderer ghost;

        public CargoSystem(Transform world, PlatformCargo cargo, HoistView hoist, AudioBank audio, Economy economy)
        {
            this.world = world;
            this.cargo = cargo;
            this.hoist = hoist;
            this.audio = audio;
            this.economy = economy;
            var g = new GameObject("PlacementGhost");
            g.transform.SetParent(world, false);
            ghost = g.AddComponent<LineRenderer>();
            ghost.sharedMaterial = Mats.Line(new Color(0.5f, 1f, 0.5f));
            ghost.useWorldSpace = true;
            ghost.widthMultiplier = 0.01f;
            ghost.positionCount = 0;
            ghost.loop = false;
        }

        static Vector3 Size(ItemDef def, int rot)
        {
            PlatformCargo.Footprint(def, rot, out int w, out int d);
            return new Vector3(w * WorldLayout.Cell, def.Height, d * WorldLayout.Cell);
        }

        ItemView Create(ItemDef def)
        {
            var go = new GameObject("Item_" + def.Id);
            go.transform.SetParent(world, false);
            var size = new Vector3(def.SizeX * WorldLayout.Cell, def.Height, def.SizeZ * WorldLayout.Cell);
            var vis = Models.Spawn(def.Id, go.transform, Vector3.zero, Quaternion.identity, size * 0.92f, ItemColor(def));
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, def.Height * 0.5f, 0f);
            col.size = new Vector3(size.x * 0.96f, def.Height, size.z * 0.96f);
            var v = new ItemView { Def = def, Go = go, Visual = vis.transform };
            go.AddComponent<ItemTag>().View = v;
            return v;
        }

        static Color ItemColor(ItemDef d)
        {
            switch (d.Id)
            {
                case "lathe": return new Color(0.3f, 0.4f, 0.33f);
                case "radiator": return new Color(0.42f, 0.4f, 0.38f);
                case "instrument": return new Color(0.5f, 0.48f, 0.4f);
                case "cable_spool": return new Color(0.6f, 0.38f, 0.2f);
                case "ration_crate": return new Color(0.55f, 0.45f, 0.3f);
                case "med_box": return new Color(0.75f, 0.75f, 0.7f);
                case "child_bed": return new Color(0.35f, 0.42f, 0.5f);
                default: return new Color(0.45f, 0.45f, 0.42f);
            }
        }

        /// <summary>在世界里放一件散着的货（关卡初始化用）。</summary>
        public ItemView SpawnLoose(string id, Vector3 pos, float yawDeg)
        {
            var def = ItemCatalog.Get(id);
            if (def == null) return null;
            var v = Create(def);
            v.Go.transform.position = pos;
            v.Go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            MakeLoose(v, Vector3.zero);
            return v;
        }

        void MakeLoose(ItemView v, Vector3 velocity)
        {
            v.Uid = -1;
            v.Go.transform.SetParent(world, true);
            if (v.Body == null) v.Body = v.Go.AddComponent<Rigidbody>();
            v.Body.mass = v.Def.Mass;
            v.Body.isKinematic = Frozen;
            v.Body.interpolation = RigidbodyInterpolation.Interpolate;
            v.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
#if UNITY_6000_0_OR_NEWER
            v.Body.linearVelocity = velocity;
#else
            v.Body.velocity = velocity;
#endif
            v.Visual.localPosition = Vector3.zero;
            v.Visual.localRotation = Quaternion.identity;
            if (!Loose.Contains(v)) Loose.Add(v);
            SetStrap(v, false);
        }

        void SetStrap(ItemView v, bool on)
        {
            if (on && v.Strap == null)
            {
                var size = Size(v.Def, v.Rot);
                v.Strap = new GameObject("Strap");
                v.Strap.transform.SetParent(v.Go.transform, false);
                var m = Mats.Solid(new Color(0.85f, 0.7f, 0.1f));
                MeshKit.MakeBox("a", new Vector3(size.x + 0.02f, 0.025f, 0.05f), m, v.Strap.transform, new Vector3(0f, v.Def.Height + 0.012f, 0f), false);
                MeshKit.MakeBox("b", new Vector3(0.05f, v.Def.Height + 0.02f, size.z + 0.02f), m, v.Strap.transform, new Vector3(size.x * 0.5f + 0.012f, v.Def.Height * 0.5f, 0f), false);
                MeshKit.MakeBox("c", new Vector3(0.05f, v.Def.Height + 0.02f, size.z + 0.02f), m, v.Strap.transform, new Vector3(-size.x * 0.5f - 0.012f, v.Def.Height * 0.5f, 0f), false);
            }
            if (!on && v.Strap != null)
            {
                Object.Destroy(v.Strap);
                v.Strap = null;
            }
        }

        // ---------------- 搬运 ----------------

        public bool CanPickUp(ItemView v) => Carried == null && v != null;

        public void PickUp(ItemView v)
        {
            if (Carried != null || v == null) return;
            if (v.Uid >= 0)
            {
                var it = cargo.Find(v.Uid);
                if (it != null)
                {
                    v.Damage = it.Damage;
                    cargo.Remove(v.Uid);
                }
                OnPlatform.Remove(v.Uid);
                v.Uid = -1;
            }
            Loose.Remove(v);
            v.Go.transform.SetParent(world, true);
            if (v.Body != null) Object.Destroy(v.Body);
            v.Body = null;
            foreach (var c in v.Go.GetComponentsInChildren<Collider>()) c.enabled = false;
            SetStrap(v, false);
            v.Visual.localRotation = Quaternion.identity;
            Carried = v;
            CarryRot = 0;
            audio.Play("thud", v.Go.transform.position, 0.4f, 1.4f);
        }

        /// <summary>每帧更新手上的货的位置（抱着 / 拖着）。返回玩家的速度系数。</summary>
        public float UpdateCarry(PlayerRig player)
        {
            if (Carried == null) return 1f;
            var t = Carried.Go.transform;
            var cam = player.Cam.transform;
            var fwd = player.Facing;
            if (Carried.Def.Carryable)
            {
                t.position = cam.position + cam.forward * 0.75f + Vector3.down * (0.35f + Carried.Def.Height * 0.3f);
                t.rotation = Quaternion.Euler(0f, cam.eulerAngles.y + CarryRot * 90f, 0f);
                return Mathf.Clamp(1f - Carried.Def.Mass / 90f, 0.55f, 1f);
            }
            // 拖：放在脚前的地上
            t.position = player.transform.position + fwd * (0.55f + Carried.Def.SizeZ * 0.25f) + Vector3.up * 0.02f;
            t.rotation = Quaternion.Euler(0f, player.Cam.transform.eulerAngles.y + CarryRot * 90f, 0f);
            return Mathf.Clamp(0.5f - Carried.Def.Mass / 1200f, 0.18f, 0.5f);
        }

        public void HideGhost() => ghost.positionCount = 0;

        public void Unfreeze()
        {
            Frozen = false;
            foreach (var v in Loose) if (v.Body != null) v.Body.isKinematic = false;
        }

        public enum PlaceKind { None, Grid, Ground, Deliver }

        public struct PlaceTarget
        {
            public PlaceKind Kind;
            public int I, J;
            public Vector3 Point;
            public DeliveryZone Zone;
            public bool Ok;
        }

        /// <summary>手上有货时，准星对着哪里能放、怎么放。</summary>
        public PlaceTarget Aim(Ray ray, float reach)
        {
            var target = new PlaceTarget();
            if (Carried == null) return target;
            if (!Picking.Cast(ray, reach + 1.2f, out var hit, QueryTriggerInteraction.Ignore, Carried.Go.transform)) { HideGhost(); return target; }
            foreach (var z in Zones)
            {
                if (z.Area.Contains(hit.point) && z.Open())
                {
                    target.Kind = PlaceKind.Deliver;
                    target.Zone = z;
                    target.Ok = true;
                    target.Point = hit.point;
                    DrawGhostWorld(hit.point, Size(Carried.Def, CarryRot), Color.yellow);
                    return target;
                }
            }
            if (hit.collider.transform.IsChildOf(hoist.Platform) && hit.collider != null && hit.normal.y > 0.5f)
            {
                var local = hoist.Platform.InverseTransformPoint(hit.point);
                PlatformCargo.Footprint(Carried.Def, CarryRot, out int w, out int d);
                int i = Mathf.FloorToInt((local.x + WorldLayout.PlatformHalf) / WorldLayout.Cell - (w - 1) * 0.5f);
                int j = Mathf.FloorToInt((local.z + WorldLayout.PlatformHalf) / WorldLayout.Cell - (d - 1) * 0.5f);
                i = Mathf.Clamp(i, 0, PlatformCargo.N - w);
                j = Mathf.Clamp(j, 0, PlatformCargo.N - d);
                target.Kind = PlaceKind.Grid;
                target.I = i;
                target.J = j;
                target.Ok = cargo.CanPlace(Carried.Def, i, j, CarryRot) && hit.distance <= reach + 0.6f;
                DrawGhostGrid(i, j, w, d, Carried.Def.Height, target.Ok ? new Color(0.5f, 1f, 0.5f) : new Color(1f, 0.35f, 0.3f));
                return target;
            }
            if (hit.normal.y > 0.6f && hit.distance <= reach + 0.4f)
            {
                target.Kind = PlaceKind.Ground;
                target.Point = hit.point;
                target.Ok = true;
                DrawGhostWorld(hit.point, Size(Carried.Def, CarryRot), new Color(0.8f, 0.85f, 1f));
                return target;
            }
            HideGhost();
            return target;
        }

        /// <summary>把手上的货放下。返回 true = 放下了。</summary>
        public bool Place(PlaceTarget t, PlayerRig player)
        {
            if (Carried == null || !t.Ok) return false;
            var v = Carried;
            switch (t.Kind)
            {
                case PlaceKind.Grid:
                    var it = cargo.Place(v.Def, t.I, t.J, CarryRot, v.Damage);
                    if (it == null) return false;
                    Carried = null;
                    v.Rot = CarryRot;
                    v.Uid = it.Uid;
                    OnPlatform[it.Uid] = v;
                    v.Go.transform.SetParent(hoist.Platform, false);
                    v.Go.transform.localPosition = GridPos(it);
                    v.Go.transform.localRotation = Quaternion.Euler(0f, CarryRot * 90f, 0f);
                    v.SlideT = 1f;
                    EnableColliders(v, true);
                    audio.Play("thud", v.Go.transform.position, 0.8f, v.Def.Mass > 100 ? 0.7f : 1.1f);
                    return true;
                case PlaceKind.Ground:
                    Carried = null;
                    v.Go.transform.position = t.Point + Vector3.up * 0.02f;
                    v.Go.transform.rotation = Quaternion.Euler(0f, player.Cam.transform.eulerAngles.y + CarryRot * 90f, 0f);
                    EnableColliders(v, true);
                    MakeLoose(v, Vector3.zero);
                    audio.Play("thud", v.Go.transform.position, 0.7f);
                    return true;
                case PlaceKind.Deliver:
                    Carried = null;
                    int value = economy.Deliver(v.Def, v.Damage, t.Zone.Truck);
                    LastMessage = (t.Zone.Truck
                        ? Loc.F("Sold {0} to the buyer for ${1}", Loc.T(v.Def.Name), value)
                        : Loc.F("Handed {0} to the ration station: {1} coupons", Loc.T(v.Def.Name), value))
                        + (v.Damage > 0.05f ? " (" + Loc.F("damaged {0}%", (v.Damage * 100f).ToString("F0")) + ")" : "");
                    audio.Play("sell", t.Point);
                    Object.Destroy(v.Go);
                    return true;
            }
            return false;
        }

        void EnableColliders(ItemView v, bool on)
        {
            foreach (var c in v.Go.GetComponentsInChildren<Collider>()) c.enabled = on;
        }

        /// <summary>扔下手上的货（倒地、被毒气熏倒时）。</summary>
        public void DropCarried(PlayerRig player, bool destroy)
        {
            if (Carried == null) return;
            var v = Carried;
            Carried = null;
            if (destroy) { Object.Destroy(v.Go); return; }
            EnableColliders(v, true);
            MakeLoose(v, Vector3.zero);
        }

        public bool ToggleStrap(ItemView v)
        {
            if (v == null || v.Uid < 0) return false;
            if (!cargo.ToggleStrap(v.Uid)) return false;
            var it = cargo.Find(v.Uid);
            SetStrap(v, it.Strapped);
            audio.Play("ratchet", v.Go.transform.position);
            return true;
        }

        public static Vector3 GridPos(CargoItem it) => new Vector3(it.CenterX, 0f, it.CenterZ);

        // ---------------- 每帧：平台上的货跟着规则走 ----------------

        public void Refresh(float dt, float time)
        {
            foreach (var e in cargo.Events)
            {
                if (!OnPlatform.TryGetValue(e.Uid, out var v)) continue;
                switch (e.Kind)
                {
                    case CargoEventKind.Slid:
                        v.SlideFrom = v.Go.transform.localPosition;
                        v.SlideT = 0f;
                        audio.Play("slide", v.Go.transform.position, Mathf.Clamp01(v.Def.Mass / 120f) + 0.3f);
                        break;
                    case CargoEventKind.Toppled:
                        v.SlideFrom = v.Go.transform.localPosition;
                        v.SlideT = 0f;
                        audio.Play("thud", v.Go.transform.position, 1f, 0.8f);
                        LastMessage = Loc.F(v.Def.Fragile ? "{0} toppled over — something broke" : "{0} toppled over", Loc.T(v.Def.Name));
                        break;
                    case CargoEventKind.FellOff:
                        OnPlatform.Remove(e.Uid);
                        var dir = hoist.Platform.TransformDirection(new Vector3(e.Dx, 0f, e.Dz)) * 1.2f;
                        MakeLoose(v, dir);
                        LastMessage = Loc.F("{0} slid out of the gate and fell", Loc.T(v.Def.Name));
                        audio.Play("slide", v.Go.transform.position, 1f, 0.8f);
                        break;
                    case CargoEventKind.Damaged:
                        if (e.Amount > 0.15f) LastMessage = Loc.T(v.Def.Name) + " " + Loc.F("damaged {0}%", ((cargo.Find(e.Uid)?.Damage ?? 0f) * 100f).ToString("F0"));
                        break;
                }
            }

            foreach (var kv in OnPlatform)
            {
                var v = kv.Value;
                var it = cargo.Find(kv.Key);
                if (it == null) continue;
                v.Damage = it.Damage;
                var target = GridPos(it);
                v.SlideT = Mathf.Min(1f, v.SlideT + dt / 0.3f);
                var p = Vector3.Lerp(v.SlideFrom, target, v.SlideT * v.SlideT * (3f - 2f * v.SlideT));
                if (v.SlideT >= 1f) p = target;
                // 快滑了：抖
                float shake = it.Shake * 0.012f;
                p += new Vector3(Mathf.Sin(time * 53f + kv.Key) * shake, Mathf.Abs(Mathf.Sin(time * 71f + kv.Key)) * shake, Mathf.Cos(time * 47f + kv.Key) * shake);
                v.Go.transform.localPosition = p;
                if (it.Toppled)
                {
                    // 倒下：外层不转（对齐新的占格），模型这一层绕下坡方向转 90°，再挪到躺下以后正好落在甲板上、居中
                    var tip = it.AlongXWhenToppled ? Quaternion.Euler(0f, 0f, -90f * it.ToppleSign) : Quaternion.Euler(90f * it.ToppleSign, 0f, 0f);
                    var want = tip * Quaternion.Euler(0f, v.Rot * 90f, 0f);
                    v.Go.transform.localRotation = Quaternion.identity;
                    v.Visual.localRotation = Quaternion.Slerp(v.Visual.localRotation, want, 1f - Mathf.Exp(-dt * 10f));
                    v.Visual.localPosition = new Vector3(0f, it.H * 0.5f, 0f) - v.Visual.localRotation * new Vector3(0f, v.Def.Height * 0.5f, 0f);
                    var bc = v.Go.GetComponent<BoxCollider>();
                    if (bc != null)
                    {
                        bc.center = new Vector3(0f, it.H * 0.5f, 0f);
                        bc.size = new Vector3(it.W * WorldLayout.Cell * 0.96f, it.H, it.D * WorldLayout.Cell * 0.96f);
                    }
                }
                else v.Go.transform.localRotation = Quaternion.Euler(0f, v.Rot * 90f, 0f);
            }
        }

        // ---------------- 放置预览线框 ----------------

        void DrawGhostGrid(int i, int j, int w, int d, float h, Color c)
        {
            float x0 = -WorldLayout.PlatformHalf + i * WorldLayout.Cell, x1 = x0 + w * WorldLayout.Cell;
            float z0 = -WorldLayout.PlatformHalf + j * WorldLayout.Cell, z1 = z0 + d * WorldLayout.Cell;
            DrawBox(p => hoist.Platform.TransformPoint(p), new Vector3(x0, 0.01f, z0), new Vector3(x1, h, z1), c);
        }

        void DrawGhostWorld(Vector3 at, Vector3 size, Color c)
        {
            var h = new Vector3(size.x * 0.5f, 0f, size.z * 0.5f);
            DrawBox(p => p, at - h + Vector3.up * 0.01f, at + h + Vector3.up * size.y, c);
        }

        void DrawBox(System.Func<Vector3, Vector3> tf, Vector3 a, Vector3 b, Color c)
        {
            ghost.startColor = ghost.endColor = c;
            ghost.sharedMaterial.color = c;
            var pts = new[]
            {
                new Vector3(a.x, a.y, a.z), new Vector3(b.x, a.y, a.z), new Vector3(b.x, a.y, b.z), new Vector3(a.x, a.y, b.z), new Vector3(a.x, a.y, a.z),
                new Vector3(a.x, b.y, a.z), new Vector3(b.x, b.y, a.z), new Vector3(b.x, a.y, a.z), new Vector3(b.x, b.y, a.z),
                new Vector3(b.x, b.y, b.z), new Vector3(b.x, a.y, b.z), new Vector3(b.x, b.y, b.z),
                new Vector3(a.x, b.y, b.z), new Vector3(a.x, a.y, b.z), new Vector3(a.x, b.y, b.z), new Vector3(a.x, b.y, a.z),
            };
            ghost.positionCount = pts.Length;
            for (int k = 0; k < pts.Length; k++) ghost.SetPosition(k, tf(pts[k]));
        }
    }

    /// <summary>挂在货物上，射线打到碰撞体时找回 ItemView。</summary>
    public sealed class ItemTag : MonoBehaviour
    {
        public CargoSystem.ItemView View;
    }
}
