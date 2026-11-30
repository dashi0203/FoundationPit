using System;
using System.Globalization;
using System.IO;
using System.Text;
using FoundationPit.Sim.Voxel;

// 把体素大坑导出成 OBJ（Unity 坐标，Y 朝上），给 Blender 预览用：dotnet run --project Tools/PitPreview -- out.obj
static class Program
{
    static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : "pit.obj";
        var pit = new PitVoxels();
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        string[] names = { "air", "tex_rock", "tex_rock_dark", "tex_concrete_wall", "tex_frozen_soil", "tex_snow" };
        int vbase = 1, tris = 0;
        for (int cx = 0; cx < PitVoxels.ChunkCountX; cx++)
            for (int cy = 0; cy < PitVoxels.ChunkCountY; cy++)
                for (int cz = 0; cz < PitVoxels.ChunkCountZ; cz++)
                {
                    if (!pit.ChunkNeeded(cx, cy, cz)) continue;
                    var m = pit.BuildChunk(cx, cy, cz);
                    if (m == null) continue;
                    foreach (var p in m.Positions) sb.Append("v ").Append(p.X.ToString(ci)).Append(' ').Append(p.Y.ToString(ci)).Append(' ').Append(p.Z.ToString(ci)).Append('\n');
                    for (int i = 0; i < m.VertexCount; i++) sb.Append("vt ").Append(m.U[i].ToString(ci)).Append(' ').Append(m.V[i].ToString(ci)).Append('\n');
                    for (int mat = 0; mat < VoxelMesh.MaterialCount; mat++)
                    {
                        var t = m.Triangles[mat];
                        if (t.Count == 0) continue;
                        sb.Append("usemtl ").Append(names[mat]).Append('\n');
                        for (int i = 0; i < t.Count; i += 3)
                        {
                            int a = t[i] + vbase, b = t[i + 1] + vbase, c = t[i + 2] + vbase;
                            sb.Append($"f {a}/{a} {b}/{b} {c}/{c}\n");
                            tris++;
                        }
                    }
                    vbase += m.VertexCount;
                }
        File.WriteAllText(path, sb.ToString());
        Console.WriteLine($"{path}: {vbase - 1} vertices, {tris} triangles");
        return 0;
    }
}
