using System.Globalization;

namespace Balls4.Backrooms
{
    public class ObjModel
    {
        public float[][] Vertices { get; private set; } = [];
        public float[][] TexCoords { get; private set; } = [];
        public (int vi, int ti)[][] Faces { get; private set; } = [];

        // Сглаженные нормали, вычисленные из геометрии (per-vertex average)
        public float[][] SmoothedNormals { get; private set; } = [];

        public float CenterX { get; private set; }
        public float CenterY { get; private set; }
        public float CenterZ { get; private set; }
        public float Scale { get; private set; } = 1f;

        public static ObjModel Load(string path)
        {
            var verts = new List<float[]>();
            var uvs = new List<float[]>();
            var faces = new List<(int vi, int ti)[]>();

            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                if (parts[0] == "v" && parts.Length >= 4)
                {
                    verts.Add([
                        float.Parse(parts[1], CultureInfo.InvariantCulture),
                        float.Parse(parts[2], CultureInfo.InvariantCulture),
                        float.Parse(parts[3], CultureInfo.InvariantCulture)
                    ]);
                }
                else if (parts[0] == "vt" && parts.Length >= 3)
                {
                    uvs.Add([
                        float.Parse(parts[1], CultureInfo.InvariantCulture),
                        float.Parse(parts[2], CultureInfo.InvariantCulture)
                    ]);
                }
                else if (parts[0] == "f" && parts.Length >= 4)
                {
                    var rawFace = new (int vi, int ti)[parts.Length - 1];
                    for (int i = 1; i < parts.Length; i++)
                    {
                        var seg = parts[i].Split('/');
                        int v = int.Parse(seg[0], CultureInfo.InvariantCulture);
                        int t = seg is [_, { Length: > 0 }, ..]
                            ? int.Parse(seg[1], CultureInfo.InvariantCulture) - 1
                            : -1;
                        rawFace[i - 1] = (v > 0 ? v - 1 : verts.Count + v, t);
                    }

                    for (int i = 1; i < rawFace.Length - 1; i++)
                        faces.Add([rawFace[0], rawFace[i], rawFace[i + 1]]);
                }
            }

            var model = new ObjModel
            {
                Vertices = [.. verts],
                TexCoords = [.. uvs],
                Faces = [.. faces]
            };
            model.ComputeNormalization();
            model.Simplify(1000);
            model.ComputeSmoothNormals();
            return model;
        }

        /// <summary>
        /// Vertex-clustering decimation: снэпит вершины в сетку,
        /// сливает совпадающие, удаляет вырожденные грани.
        /// Модель уже нормализована в [-1..1]³.
        /// </summary>
        public void Simplify(int maxFaces)
        {
            if (Faces.Length <= maxFaces) return;

            float reduction = (float)Faces.Length / maxFaces;
            float gridRes = 4f * MathF.Cbrt(reduction);
            float cellSize = 2f / gridRes;

            var cellMap = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < Vertices.Length; i++)
            {
                var v = Vertices[i];
                int gx = (int)MathF.Floor(v[0] / cellSize);
                int gy = (int)MathF.Floor(v[1] / cellSize);
                int gz = (int)MathF.Floor(v[2] / cellSize);
                var key = (gx, gy, gz);
                if (!cellMap.TryGetValue(key, out var list))
                {
                    list = new List<int>();
                    cellMap[key] = list;
                }

                list.Add(i);
            }

            var newVerts = new float[cellMap.Count][];
            var remap = new int[Vertices.Length];
            int idx = 0;
            foreach (var kv in cellMap)
            {
                float ax = 0, ay = 0, az = 0;
                foreach (int oi in kv.Value)
                {
                    ax += Vertices[oi][0];
                    ay += Vertices[oi][1];
                    az += Vertices[oi][2];
                }

                float n = kv.Value.Count;
                newVerts[idx] = [ax / n, ay / n, az / n];
                foreach (int oi in kv.Value)
                    remap[oi] = idx;
                idx++;
            }

            Vertices = newVerts;

            var newFaces = new List<(int vi, int ti)[]>();
            foreach (var face in Faces)
            {
                var a = (vi: remap[face[0].vi], face[0].ti);
                var b = (vi: remap[face[1].vi], face[1].ti);
                var c = (vi: remap[face[2].vi], face[2].ti);
                if (a.vi == b.vi || b.vi == c.vi || a.vi == c.vi) continue;
                newFaces.Add([a, b, c]);
            }

            Faces = [.. newFaces];
        }

        private void ComputeNormalization()
        {
            if (Vertices.Length == 0) return;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var v in Vertices)
            {
                if (v[0] < minX) minX = v[0];
                if (v[0] > maxX) maxX = v[0];
                if (v[1] < minY) minY = v[1];
                if (v[1] > maxY) maxY = v[1];
                if (v[2] < minZ) minZ = v[2];
                if (v[2] > maxZ) maxZ = v[2];
            }

            CenterX = (minX + maxX) / 2f;
            CenterY = (minY + maxY) / 2f;
            CenterZ = (minZ + maxZ) / 2f;
            float span = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
            Scale = span > 0f ? 2f / span : 1f;
        }

        private void ComputeSmoothNormals()
        {
            // Накапливаем нормали граней для каждой вершины
            var acc = new float[Vertices.Length][];
            for (int i = 0; i < acc.Length; i++) acc[i] = new float[3];

            foreach (var face in Faces)
            {
                if (face.Length < 3) continue;
                var v0 = Vertices[face[0].vi];
                var v1 = Vertices[face[1].vi];
                var v2 = Vertices[face[2].vi];

                float ex1 = v1[0] - v0[0], ey1 = v1[1] - v0[1], ez1 = v1[2] - v0[2];
                float ex2 = v2[0] - v0[0], ey2 = v2[1] - v0[1], ez2 = v2[2] - v0[2];
                float nx = ey1 * ez2 - ez1 * ey2;
                float ny = ez1 * ex2 - ex1 * ez2;
                float nz = ex1 * ey2 - ey1 * ex2;

                for (int i = 0; i < 3; i++)
                {
                    int vi = face[i].vi;
                    if (vi < 0 || vi >= acc.Length) continue;
                    acc[vi][0] += nx;
                    acc[vi][1] += ny;
                    acc[vi][2] += nz;
                }
            }

            SmoothedNormals = new float[Vertices.Length][];
            for (int i = 0; i < Vertices.Length; i++)
            {
                float len = MathF.Sqrt(acc[i][0] * acc[i][0] + acc[i][1] * acc[i][1] + acc[i][2] * acc[i][2]);
                SmoothedNormals[i] = len > 0
                    ? [acc[i][0] / len, acc[i][1] / len, acc[i][2] / len]
                    : [0f, 1f, 0f];
            }
        }
    }
}