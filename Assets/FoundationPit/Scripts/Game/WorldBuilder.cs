using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using FoundationPit.Sim;
using FoundationPit.Sim.Voxel;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 搭世界：
    ///  - 体素大坑：后台线程按区块采样 + 贪心合并（PitVoxels），主线程每帧取几个区块建 Mesh + MeshCollider；
    ///  - 坑口 40 m 以外：普通雪地地形（不是体素），越远越起伏；
    ///  - 小镇（坑的东边）：配给站、收购车、赫鲁晓夫楼、锅炉房、玩家小屋、路灯、电线杆、公交站、雪堆；
    ///  - 各停靠层：隧道里的家具、壁灯、管道、标语，和能搬的货；B2 东边一段破脚手架通到壁龛；
    ///  - 坑口的大标语牌。
    /// </summary>
    public sealed class WorldBuilder
    {
        public readonly Transform Root;
        readonly PitVoxels voxels = new PitVoxels();
        public PitVoxels Voxels => voxels;
        /// <summary>地面的厚雪（GameRoot 在建小镇前给）：Place() 摆的房子周围登记成"踩实 / 清过"。</summary>
        public SnowField Snow;
        readonly ConcurrentQueue<(int x, int y, int z, VoxelMesh mesh)> ready = new ConcurrentQueue<(int, int, int, VoxelMesh)>();
        int total, built;
        volatile int sampled;
        Material[] voxelMats;
        public bool VoxelsDone => total > 0 && built >= total;
        public float VoxelProgress => total == 0 ? 0f : (sampled + built) / (2f * total);

        public Vector3 PlayerHouseDoor { get; private set; }
        public float PlayerHouseYaw { get; private set; }
        public Vector3 StartPoint => new Vector3(4f, 0.05f, 41.5f);
        public GameObject Truck { get; private set; }
        public Light CoreLight { get; private set; }
        public Vector3 CoreDoorPos { get; private set; }
        public readonly List<Plank> Planks = new List<Plank>();
        public Transform Icicles { get; private set; }

        public WorldBuilder(Transform parent)
        {
            Root = new GameObject("World").transform;
            Root.SetParent(parent, false);
        }

        // ---------------- 体素 ----------------

        /// <param name="only">只建这些区块（IceLab 只要坑的一段）；null = 全部。</param>
        public void StartVoxels(System.Func<int, int, int, bool> only = null)
        {
            voxelMats = new Material[VoxelMesh.MaterialCount];
            voxelMats[(int)VoxelMat.Rock] = Mats.Textured("tex_granite", new Color(0.45f, 0.46f, 0.48f));
            voxelMats[(int)VoxelMat.RockDark] = Mats.Textured("tex_granite_dark", new Color(0.28f, 0.29f, 0.3f));
            voxelMats[(int)VoxelMat.Concrete] = Mats.Textured("tex_concrete_wall", new Color(0.52f, 0.52f, 0.5f));
            voxelMats[(int)VoxelMat.FrozenSoil] = Mats.Textured("tex_frozen_soil", new Color(0.4f, 0.36f, 0.33f));
            voxelMats[(int)VoxelMat.Snow] = Mats.Textured("tex_snow", new Color(0.86f, 0.88f, 0.92f));
            // 冰是半透明的（2026-12-02 用户要的：能看出半透明就行，厚薄透光的差别以后再做）
            voxelMats[(int)VoxelMat.Ice] = Mats.Transparent(new Color(0.9f, 0.95f, 1f, 0.6f), Mats.Texture("tex_ice_wall"));
            voxelMats[(int)VoxelMat.RockFrost] = Mats.Textured("tex_rock_frost", new Color(0.6f, 0.62f, 0.66f));
            voxelMats[(int)VoxelMat.Rebar] = Mats.Textured("tex_steel_rust", new Color(0.35f, 0.22f, 0.15f));
            voxelMats[0] = voxelMats[(int)VoxelMat.Rock];
            var list = new List<(int, int, int)>();
            for (int cx = 0; cx < PitVoxels.ChunkCountX; cx++)
                for (int cy = 0; cy < PitVoxels.ChunkCountY; cy++)
                    for (int cz = 0; cz < PitVoxels.ChunkCountZ; cz++)
                        if (voxels.ChunkNeeded(cx, cy, cz) && (only == null || only(cx, cy, cz))) list.Add((cx, cy, cz));
            total = list.Count;
            Task.Run(() =>
            {
                Parallel.ForEach(list, c =>
                {
                    var m = voxels.BuildChunk(c.Item1, c.Item2, c.Item3);
                    ready.Enqueue((c.Item1, c.Item2, c.Item3, m));
                    System.Threading.Interlocked.Increment(ref sampled);
                });
            });
        }

        /// <summary>主线程：每帧把算好的区块建成网格（限时，避免卡顿）。</summary>
        public void PumpVoxels(float budgetMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var parent = Root.Find("Voxels");
            if (parent == null)
            {
                parent = new GameObject("Voxels").transform;
                parent.SetParent(Root, false);
            }
            while (sw.ElapsedMilliseconds < budgetMs && ready.TryDequeue(out var c))
            {
                built++;
                if (c.mesh == null) continue;
                var vm = c.mesh;
                var mesh = new Mesh { name = $"chunk {c.x},{c.y},{c.z}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                var pos = new Vector3[vm.VertexCount];
                var nrm = new Vector3[vm.VertexCount];
                var uv = new Vector2[vm.VertexCount];
                for (int i = 0; i < vm.VertexCount; i++)
                {
                    var p = vm.Positions[i];
                    var n = vm.Normals[i];
                    pos[i] = new Vector3(p.X, p.Y, p.Z);
                    nrm[i] = new Vector3(n.X, n.Y, n.Z);
                    uv[i] = new Vector2(vm.U[i], vm.V[i]);
                }
                mesh.vertices = pos;
                mesh.normals = nrm;
                mesh.uv = uv;
                var used = new List<int>();
                for (int m = 0; m < VoxelMesh.MaterialCount; m++) if (vm.Triangles[m].Count > 0) used.Add(m);
                mesh.subMeshCount = used.Count;
                var mats = new Material[used.Count];
                for (int s = 0; s < used.Count; s++)
                {
                    mesh.SetTriangles(vm.Triangles[used[s]], s);
                    mats[s] = voxelMats[used[s]];
                }
                mesh.RecalculateBounds();
                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = mats;
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
                go.isStatic = true;
            }
        }

        // ---------------- 坑外雪地 ----------------

        public void BuildTerrain()
        {
            int rings = 26, segs = 96;
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            for (int i = 0; i <= rings; i++)
            {
                float k = i / (float)rings;
                float r = WorldLayout.VoxelGroundRadius + Mathf.Pow(k, 1.8f) * 360f;
                for (int j = 0; j <= segs; j++)
                {
                    float a = j / (float)segs * Mathf.PI * 2f;
                    float x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
                    // 圆环拼成方形的边：内圈正好贴着体素地面（半径 40 的圆，体素那边是方格，留 0.2 m 让它压在下面）
                    float h = Height(x, z, r) + FarSnow(r);
                    v.Add(new Vector3(x, h, z));
                    uv.Add(new Vector2(x, z) / 4f);
                }
            }
            int row = segs + 1;
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < segs; j++)
                {
                    int a = i * row + j, b = a + row;
                    // 绕向：cross(b−a, c−a) 朝上 = 正面朝上（之前写反了，地面从上面看不见、角色控制器站不住）
                    t.Add(a); t.Add(b + 1); t.Add(b);
                    t.Add(a); t.Add(a + 1); t.Add(b + 1);
                }
            var mesh = new Mesh { name = "Terrain", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject("Terrain");
            go.transform.SetParent(Root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Mats.Textured("tex_snow", new Color(0.86f, 0.88f, 0.92f));
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        /// <summary>雪下面的地面高度：坑口 52 m 内是体素地面（y = 0），外面是地形。</summary>
        public static float GroundY(float x, float z)
        {
            float r = Mathf.Sqrt(x * x + z * z);
            return r < WorldLayout.VoxelGroundRadius ? 0f : Height(x, z, r);
        }

        /// <summary>厚雪层（SnowField，半径 150 m）外面，地形自己把平均雪厚加上，接得上。</summary>
        public static float FarSnow(float r) => 0.65f * Mathf.SmoothStep(0f, 1f, (r - SnowField.Radius + 4f) / 3f);

        public static float Height(float x, float z, float r)
        {
            float near = Mathf.SmoothStep(0f, 1f, (r - WorldLayout.VoxelGroundRadius) / 25f);
            float bumps = (Noise.Fbm2(x / 18f, z / 18f, 5) - 0.5f) * 0.8f * near;
            float hills = Mathf.Max(0f, r - 160f) * 0.09f * Noise.Fbm2(x / 90f, z / 90f, 9) * 2f;
            return bumps + hills - 0.02f;
        }

        // ---------------- 小镇 ----------------

        GameObject Place(string id, Vector3 pos, float yaw, Vector3 placeholder, Color c, bool collide = true)
        {
            pos.y = Height(pos.x, pos.z, Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z));
            var go = Models.Spawn(id, Root, pos, Quaternion.Euler(0f, yaw, 0f), placeholder, c);
            // 房子、站台周围的雪被踩实 / 清过（门口进得去）；小东西（路灯、电线杆）周围只薄一点
            if (Snow != null && collide)
            {
                bool big = placeholder.x > 1.5f || placeholder.z > 1.5f;
                Snow.AddClear(pos.x, pos.z, placeholder.x * 0.5f, placeholder.z * 0.5f, yaw, big ? 2.5f : 0.8f, big ? 0.15f : 0.35f);
            }
            if (collide)
            {
                if (Models.Has(id)) Models.AddMeshColliders(go);
                else Models.AddBoundsCollider(go);
            }
            return go;
        }

        static Light PointLight(Transform parent, Vector3 worldPos, Color c, float range, float intensity)
        {
            var g = new GameObject("Light");
            g.transform.SetParent(parent, false);
            g.transform.position = worldPos;
            var l = g.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = c;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            return l;
        }

        public void BuildTown(CargoSystem cargo, PitEnvironment env)
        {
            var warm = new Color(1f, 0.75f, 0.45f);
            // 配给站：正面朝西（朝着坑这边来的路）
            var station = Place("ration_station", new Vector3(56f, 0f, 48f), -90f, new Vector3(8f, 4f, 6f), new Color(0.55f, 0.53f, 0.5f));
            var winLocal = new Vector3(0f, 1.3f, 3.25f);
            var winWorld = station.transform.TransformPoint(winLocal);
            cargo.Zones.Add(new CargoSystem.DeliveryZone { Name = "Ration station", Truck = false, Area = new Bounds(winWorld, new Vector3(1.0f, 0.9f, 1.8f)), Open = () => true });
            PointLight(Root, station.transform.TransformPoint(new Vector3(0f, 1.6f, 3.9f)), warm, 7f, 1.4f);

            // 收购车：车头朝北，后门朝南
            Truck = Place("capital_truck", new Vector3(64f, 0f, 28f), 0f, new Vector3(2.5f, 3.4f, 7.5f), new Color(0.75f, 0.2f, 0.15f));
            var bed = Truck.transform.TransformPoint(new Vector3(0f, 1.75f, -2.4f));
            cargo.Zones.Add(new CargoSystem.DeliveryZone { Name = "Buyer's truck", Truck = true, Area = new Bounds(bed, new Vector3(2.2f, 1.4f, 3.6f)), Open = () => env.TruckPresent });
            PointLight(Truck.transform, Truck.transform.TransformPoint(new Vector3(0f, 2.8f, -3.2f)), new Color(0.85f, 0.9f, 1f), 8f, 1.5f);

            Place("apartment_block", new Vector3(100f, 0f, 62f), -90f, new Vector3(40f, 15f, 12f), new Color(0.5f, 0.5f, 0.5f));
            Place("apartment_block", new Vector3(128f, 0f, 18f), -90f, new Vector3(40f, 15f, 12f), new Color(0.5f, 0.5f, 0.5f));
            var boiler = Place("boiler_house", new Vector3(74f, 0f, 88f), 180f, new Vector3(10f, 6f, 8f), new Color(0.5f, 0.35f, 0.3f));
            PointLight(Root, boiler.transform.TransformPoint(new Vector3(0f, 2f, 4.5f)), new Color(1f, 0.55f, 0.25f), 9f, 1.2f);
            var house = Place("player_house", new Vector3(44f, 0f, 70f), -90f, new Vector3(6f, 4.5f, 5f), new Color(0.45f, 0.35f, 0.28f));
            PlayerHouseDoor = house.transform.TransformPoint(new Vector3(0f, 0.05f, 4f));
            PlayerHouseYaw = -90f;
            PointLight(Root, house.transform.TransformPoint(new Vector3(0f, 2.4f, 3.2f)), warm, 6f, 1f);
            Place("bus_stop", new Vector3(47f, 0f, 36f), -90f, new Vector3(4f, 2.6f, 1.5f), new Color(0.55f, 0.55f, 0.52f));
            Place("slogan_board", new Vector3(0f, 0f, -60f), 0f, new Vector3(12f, 7f, 0.3f), new Color(0.6f, 0.25f, 0.2f));
            Place("slogan_board", new Vector3(53f, 0f, 2f), -90f, new Vector3(12f, 7f, 0.3f), new Color(0.6f, 0.25f, 0.2f));

            for (int i = 0; i < 6; i++)
            {
                float z = 18f + i * 14f;
                var lamp = Place("lamp_post", new Vector3(47f, 0f, z), 90f, new Vector3(0.2f, 6f, 0.2f), new Color(0.3f, 0.3f, 0.3f));
                PointLight(Root, lamp.transform.TransformPoint(new Vector3(0f, 5.6f, 0.8f)), new Color(1f, 0.82f, 0.55f), 13f, 1.3f);
            }
            for (int i = 0; i < 8; i++) Place("power_pole", new Vector3(50f + i * 9f, 0f, 104f - i * 2f), 0f, new Vector3(0.3f, 9f, 0.3f), new Color(0.35f, 0.28f, 0.2f));
            for (int i = 0; i < 5; i++) Place("fence", new Vector3(48f + i * 2f, 0f, 66f), 0f, new Vector3(2f, 1.2f, 0.1f), new Color(0.35f, 0.28f, 0.2f)); // 小屋东南边，别挡门
            var rng = new System.Random(4);
            for (int i = 0; i < 22; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float r = 56f + (float)rng.NextDouble() * 60f; // 坑口（含南沿雪檐）到 54 m
                var p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                if (p.x > 40f && p.x < 80f && p.z > 15f && p.z < 95f) continue; // 小镇的路上不放
                Place("snowbank", p, (float)rng.NextDouble() * 360f, new Vector3(4f, 1f, 2f), new Color(0.88f, 0.9f, 0.94f), false);
            }
        }

        // ---------------- 地下 ----------------

        GameObject Prop(string id, Vector3 pos, float yaw, Vector3 size, Color c)
        {
            var go = Models.Spawn(id, Root, pos, Quaternion.Euler(0f, yaw, 0f), size, c);
            Models.AddBoundsCollider(go);
            return go;
        }

        public void BuildUnderground(CargoSystem cargo)
        {
            float wall = WorldLayout.NorthWallZ;
            var dim = new Color(1f, 0.74f, 0.45f);
            foreach (var l in WorldLayout.Landings)
            {
                float y = -l.Depth;
                switch (l.Id)
                {
                    case "base":
                        for (int i = 0; i < 4; i++) Prop("locker", new Vector3(-5.6f, y, wall + 6f + i * 0.6f), 90f, new Vector3(0.5f, 1.8f, 0.5f), new Color(0.4f, 0.45f, 0.42f));
                        Prop("workbench", new Vector3(4.8f, y, wall + 10f), -90f, new Vector3(2f, 0.9f, 0.8f), new Color(0.4f, 0.36f, 0.3f));
                        PointLight(Root, new Vector3(0f, y + 3f, wall + 10f), dim, 12f, 1.2f);
                        Pipe(new Vector3(1.85f, y + 2.6f, wall + 2f), 90f);
                        cargo.SpawnLoose("ration_crate", new Vector3(-3f, y + 0.05f, wall + 12f), 10f);
                        break;
                    case "b1":
                        for (int i = 0; i < 4; i++) Prop("bunk_bed", new Vector3(i < 2 ? -4f : 4f, y, wall + 8f + (i % 2) * 4f), i < 2 ? 90f : -90f, new Vector3(2f, 1.6f, 0.9f), new Color(0.35f, 0.38f, 0.42f));
                        Prop("locker", new Vector3(-4.6f, y, wall + 14.8f), 0f, new Vector3(0.5f, 1.8f, 0.5f), new Color(0.4f, 0.45f, 0.42f));
                        Prop("slogan_banner", new Vector3(-1.95f, y + 2.1f, wall + 3f), 90f, new Vector3(3f, 0.8f, 0.05f), new Color(0.6f, 0.2f, 0.15f));
                        PointLight(Root, new Vector3(0f, y + 3f, wall + 11f), dim, 10f, 0.8f);
                        cargo.SpawnLoose("child_bed", new Vector3(1.5f, y + 0.05f, wall + 13.5f), 0f);
                        cargo.SpawnLoose("ration_crate", new Vector3(-1.5f, y + 0.05f, wall + 9f), 25f);
                        cargo.SpawnLoose("ration_crate", new Vector3(-0.8f, y + 0.05f, wall + 9.8f), -15f);
                        cargo.SpawnLoose("crate", new Vector3(2.5f, y + 0.05f, wall + 8.5f), 40f);
                        break;
                    case "b2":
                        for (int i = 0; i < 3; i++) Prop("hospital_bed", new Vector3(-3.8f, y, wall + 8f + i * 2.6f), 90f, new Vector3(2f, 0.9f, 0.9f), new Color(0.7f, 0.72f, 0.7f));
                        Prop("med_cabinet", new Vector3(4.6f, y, wall + 9f), -90f, new Vector3(0.8f, 1.8f, 0.4f), new Color(0.75f, 0.78f, 0.75f));
                        Prop("med_cabinet", new Vector3(4.6f, y, wall + 11f), -90f, new Vector3(0.8f, 1.8f, 0.4f), new Color(0.75f, 0.78f, 0.75f));
                        PointLight(Root, new Vector3(0f, y + 3f, wall + 11f), new Color(0.85f, 0.95f, 1f), 10f, 0.6f);
                        cargo.SpawnLoose("med_box", new Vector3(3.6f, y + 0.05f, wall + 10f), 0f);
                        cargo.SpawnLoose("med_box", new Vector3(3.4f, y + 0.05f, wall + 12.5f), 30f);
                        cargo.SpawnLoose("instrument", new Vector3(0.5f, y + 0.05f, wall + 14.5f), 0f);
                        BuildScaffold(y, cargo);
                        break;
                    case "b3":
                        Prop("workbench", new Vector3(-4.2f, y, wall + 9f), 90f, new Vector3(2f, 0.9f, 0.8f), new Color(0.4f, 0.36f, 0.3f));
                        Prop("workbench", new Vector3(-4.2f, y, wall + 12f), 90f, new Vector3(2f, 0.9f, 0.8f), new Color(0.4f, 0.36f, 0.3f));
                        Prop("locker", new Vector3(4.6f, y, wall + 14.8f), 0f, new Vector3(0.5f, 1.8f, 0.5f), new Color(0.4f, 0.45f, 0.42f));
                        Prop("slogan_banner", new Vector3(1.95f, y + 2.1f, wall + 3f), -90f, new Vector3(3f, 0.8f, 0.05f), new Color(0.6f, 0.2f, 0.15f));
                        PointLight(Root, new Vector3(0f, y + 3f, wall + 11f), dim, 11f, 0.7f);
                        cargo.SpawnLoose("lathe", new Vector3(1.5f, y + 0.05f, wall + 10f), 0f);
                        cargo.SpawnLoose("radiator", new Vector3(3.5f, y + 0.05f, wall + 13f), 90f);
                        cargo.SpawnLoose("radiator", new Vector3(2.6f, y + 0.05f, wall + 14.5f), 0f);
                        cargo.SpawnLoose("cable_spool", new Vector3(-1.5f, y + 0.05f, wall + 14f), 0f);
                        cargo.SpawnLoose("crate", new Vector3(-2.5f, y + 0.05f, wall + 7.5f), 10f);
                        cargo.SpawnLoose("crate", new Vector3(-1.9f, y + 0.05f, wall + 8.2f), -20f);
                        Pipe(new Vector3(-1.85f, y + 2.6f, wall + 2f), 90f);
                        break;
                    case "core":
                        CoreDoorPos = new Vector3(0f, y, wall + 7f);
                        Prop("core_door", CoreDoorPos, 180f, new Vector3(3f, 3f, 0.5f), new Color(0.35f, 0.33f, 0.3f));
                        CoreLight = PointLight(Root, new Vector3(0f, y + 1.2f, wall + 6.2f), new Color(1f, 0.82f, 0.45f), 7f, 1.6f);
                        break;
                }
            }
            // 冰挂：55 m 的渗水点
            var ice = Models.Spawn("icicles", Root, new Vector3(WorldLayout.IceSourceX, -WorldLayout.IceSourceDepth, wall - 0.25f), Quaternion.Euler(0f, 180f, 0f), new Vector3(2f, 1.5f, 0.5f), new Color(0.75f, 0.85f, 0.95f));
            if (!Models.Has("icicles")) ice.transform.GetChild(0).localPosition = new Vector3(0f, -0.75f, 0f);
            Icicles = ice.transform;
        }

        void Pipe(Vector3 pos, float yaw)
        {
            Models.Spawn("pipe_run", Root, pos, Quaternion.Euler(0f, yaw, 0f), new Vector3(4f, 0.25f, 0.25f), new Color(0.4f, 0.3f, 0.25f));
        }

        /// <summary>B2：停靠平台东边沿着坑壁的一段破脚手架，通到 x 8.5–12 的壁龛（里面有仪器和一盘铜缆）。</summary>
        void BuildScaffold(float y, CargoSystem cargo)
        {
            float z = WorldLayout.NorthWallZ - 0.55f;
            float[] starts = { 2.05f, 4.05f, 6.55f };   // 4.05–6.05 和 6.55 之间缺一块（0.5 m 的空当，要跳过去）
            bool[] broken = { false, true, false };
            for (int i = 0; i < starts.Length; i++)
            {
                float x = starts[i] + 1f;
                if (Models.Has("scaffold_frame"))
                    Models.Spawn("scaffold_frame", Root, new Vector3(x, y - 2f, z + 0.05f), Quaternion.Euler(0f, 180f, 0f), Vector3.one, Color.gray);
                else
                    MeshKit.MakeBox("ScaffoldFrame", new Vector3(0.06f, 2f, 0.06f), Mats.Solid(new Color(0.45f, 0.3f, 0.2f)), Root, new Vector3(x, y - 1f, z), false);
                for (int k = 0; k < 2; k++)
                {
                    var pos = new Vector3(x, y - 0.025f, z - 0.13f + k * 0.26f);
                    var id = broken[i] ? "scaffold_plank_broken" : "scaffold_plank";
                    var go = Models.Spawn(id, Root, pos + Vector3.down * 0.025f, Quaternion.identity, new Vector3(2f, 0.05f, 0.25f), new Color(0.45f, 0.36f, 0.25f));
                    var col = go.AddComponent<BoxCollider>();
                    col.center = new Vector3(0f, 0.025f, 0f);
                    col.size = new Vector3(2f, 0.05f, 0.25f);
                    var plank = go.AddComponent<Plank>();
                    plank.Capacity = broken[i] ? 105f : 150f;
                    Planks.Add(plank);
                }
            }
            cargo.SpawnLoose("instrument", new Vector3(10.2f, y + 0.05f, WorldLayout.NorthWallZ + 1.6f), 0f);
            cargo.SpawnLoose("cable_spool", new Vector3(11f, y + 0.05f, WorldLayout.NorthWallZ + 2.6f), 0f);
            PointLight(Root, new Vector3(10f, y + 2f, WorldLayout.NorthWallZ + 1.5f), new Color(1f, 0.8f, 0.55f), 5f, 0.5f);
        }
    }

    /// <summary>脚手架跳板：站在上面的总重（人 + 手上的货）超过承重就断。80% 开始吱嘎响。</summary>
    public sealed class Plank : MonoBehaviour
    {
        public float Capacity = 150f;
        public float Stress;   // 0..1+
        public bool Broken;
        float fallV;

        public void Load(float kg, float dt, AudioBank audio)
        {
            if (Broken) return;
            Stress = kg / Capacity;
            if (Stress > 0.8f && Random.value < dt * 2.5f) audio.Play("creak", transform.position, 0.6f, 0.8f + Random.value * 0.4f);
            if (Stress >= 1f)
            {
                Broken = true;
                audio.Play("snap", transform.position, 1f, 1.6f);
                foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            }
        }

        void Update()
        {
            if (!Broken) return;
            fallV += 9.81f * Time.deltaTime;
            transform.position += Vector3.down * fallV * Time.deltaTime;
            transform.Rotate(30f * Time.deltaTime, 0f, 50f * Time.deltaTime);
            if (transform.position.y < -WorldLayout.PitDepth) Destroy(gameObject);
        }
    }
}
