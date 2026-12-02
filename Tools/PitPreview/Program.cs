using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FoundationPit.Sim.Voxel;

// 把大坑导出成 OBJ（Unity 坐标，Y 朝上；带法线：岩石平面着色、冰平滑），给 Blender 预览用：
//   dotnet run -c Release --project Tools/PitPreview -- out.obj [ymin ymax]   （只导出这一段高度的区块，可选）
static class Program
{
    // 材质名 = 贴图名（顺序和 VoxelMat 一致）
    static readonly string[] Names = { "air", "tex_granite", "tex_granite_dark", "tex_concrete_wall", "tex_frozen_soil", "tex_snow", "tex_ice_wall", "tex_rock_frost", "tex_steel_rust" };

    static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : "pit.obj";
        float ymin = args.Length > 2 ? float.Parse(args[1], CultureInfo.InvariantCulture) : -1e9f;
        float ymax = args.Length > 2 ? float.Parse(args[2], CultureInfo.InvariantCulture) : 1e9f;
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
        return 0;
    }
}
