using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FoundationPit.Sim.Voxel;

// 把大坑导出成 OBJ（Unity 坐标，Y 朝上；带法线：岩石平面着色、冰平滑），给 Blender 预览用：
//   dotnet run -c Release --project Tools/PitPreview -- out.obj [ymin ymax] [--snow snow.obj]
//   ymin ymax：只导出这一段高度的区块；--snow：另外导出坑口一圈的厚雪（带一条踩出来的路）
static class Program
{
    // 材质名 = 贴图名（顺序和 VoxelMat 一致）
    static readonly string[] Names = { "air", "tex_granite", "tex_granite_dark", "tex_concrete_wall", "tex_frozen_soil", "tex_snow", "tex_ice_wall", "tex_rock_frost", "tex_steel_rust" };

    static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : "pit.obj";
        float ymin = -1e9f, ymax = 1e9f;
        if (args.Length > 2 && float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float a1) &&
            float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float a2)) { ymin = a1; ymax = a2; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var pit = new PitVoxels();
        var list = new List<(int, int, int)>();
        float span = PitVoxels.Size * PitVoxels.Chunk;
        for (int cx = 0; cx < PitVoxels.ChunkCountX; cx++)
            for (int cy = 0; cy < PitVoxels.ChunkCountY; cy++)
                for (int cz = 0; cz < PitVoxels.ChunkCountZ; cz++)
                {
                    float y0 = PitVoxels.RegionMinY + cy * span;
                    if (y0 + span < ymin || y0 > ymax) continue;
                    if (pit.ChunkNeeded(cx, cy, cz)) list.Add((cx, cy, cz));
                }
        var meshes = new ConcurrentBag<VoxelMesh>();
        Parallel.ForEach(list, c =>
        {
            var m = pit.BuildChunk(c.Item1, c.Item2, c.Item3);
            if (m != null) meshes.Add(m);
        });
        var ci = CultureInfo.InvariantCulture;
        int vbase = 1, tris = 0;
        using (var w = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 20))
        {
            foreach (var m in meshes)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < m.VertexCount; i++)
                {
                    var p = m.Positions[i];
                    var n = m.Normals[i];
                    sb.Append("v ").Append(p.X.ToString("0.###", ci)).Append(' ').Append(p.Y.ToString("0.###", ci)).Append(' ').Append(p.Z.ToString("0.###", ci)).Append('\n');
                    sb.Append("vt ").Append(m.U[i].ToString("0.####", ci)).Append(' ').Append(m.V[i].ToString("0.####", ci)).Append('\n');
                    sb.Append("vn ").Append(n.X.ToString("0.###", ci)).Append(' ').Append(n.Y.ToString("0.###", ci)).Append(' ').Append(n.Z.ToString("0.###", ci)).Append('\n');
                }
                for (int mat = 0; mat < VoxelMesh.MaterialCount; mat++)
                {
                    var t = m.Triangles[mat];
                    if (t.Count == 0) continue;
                    sb.Append("usemtl ").Append(Names[mat]).Append('\n');
                    for (int i = 0; i < t.Count; i += 3)
                    {
                        int a = t[i] + vbase, b = t[i + 1] + vbase, c = t[i + 2] + vbase;
                        sb.Append($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}\n");
                        tris++;
                    }
                }
                vbase += m.VertexCount;
                w.Write(sb.ToString());
            }
        }
        Console.WriteLine($"{path}: {list.Count} chunks, {vbase - 1} vertices, {tris} triangles, {sw.ElapsedMilliseconds} ms");
        int si = Array.IndexOf(args, "--snow");
        if (si >= 0 && si + 1 < args.Length) ExportSnow(pit, args[si + 1]);
        return 0;
    }

    /// <summary>坑口一圈的厚雪（预览用：地面当 y = 0，只导出半径 52 m 内），再踩一条从西边走到坑沿的路。</summary>
    static void ExportSnow(PitVoxels pit, string path)
    {
        var shape = pit.Shape;
        Func<float, float, bool> has = shape.SnowGround;
        var snow = new FoundationPit.Sim.SnowField((x, z) => 0f, has, shape.LipDistance);
        snow.AddClear(0f, 40f, 9f, 11f, 0f, 3f, 0.15f);
        // 一条弯弯的脚印路：从 (−50, −14) 走到西沿 (−36, −6)
        for (float t = 0f; t <= 1f; t += 0.004f)
        {
            float x = -50f + 15f * t, z = -14f + 8f * t + 1.5f * (float)Math.Sin(t * 7f);
            snow.Stamp(x, z, 0.32f, FoundationPit.Sim.SnowField.Packed);
        }
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("usemtl tex_snow\n");
        float c = FoundationPit.Sim.SnowField.Cell;
        int n = (int)(104f / c) + 1;
        var idx = new int[n * n];
        int v = 0;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = -52f + i * c, z = -52f + j * c;
                if (x * x + z * z > 52f * 52f || !has(x, z)) { idx[i + j * n] = -1; continue; }
                float h = snow.DepthAt(x, z);
                sb.Append("v ").Append(x.ToString("0.###", ci)).Append(' ').Append(h.ToString("0.###", ci)).Append(' ').Append(z.ToString("0.###", ci)).Append('\n');
                sb.Append("vt ").Append((x / 2f).ToString("0.###", ci)).Append(' ').Append((z / 2f).ToString("0.###", ci)).Append('\n');
                idx[i + j * n] = ++v;
            }
        for (int j = 0; j < n - 1; j++)
            for (int i = 0; i < n - 1; i++)
            {
                int a = idx[i + j * n], b = idx[i + 1 + j * n], cc = idx[i + (j + 1) * n], d = idx[i + 1 + (j + 1) * n];
                if (a < 0 || b < 0 || cc < 0 || d < 0) continue;
                sb.Append($"f {a}/{a} {cc}/{cc} {d}/{d}\nf {a}/{a} {d}/{d} {b}/{b}\n");
            }
        File.WriteAllText(path, sb.ToString());
        Console.WriteLine($"{path}: {v} snow vertices");
    }
}
