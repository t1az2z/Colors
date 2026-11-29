using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Заглушки россыпи, пока нет настоящих ассетов: лоу-поли меши из кода по ключу из Surfaces.json
    /// ("Scatter/grass_tuft", "Scatter/flower", "Scatter/pebble", "Scatter/rubble"; неизвестный — камешек).
    /// Цвет — из маленькой палитры-текстуры по UV, поэтому все заглушки на одном материале (ColorsAction/Lit)
    /// и кусок россыпи — один draw call. Бюджет вершин: пучок травы 36, цветок 39, камешек 20, щебень 60.
    /// </summary>
    public static class ScatterStubs
    {
        // Палитра 4×2: номер клетки → цвет.
        private const int GrassDark = 0, GrassLight = 1, Stem = 2, Yellow = 3, White = 4, Pink = 5, Stone = 6, StoneDark = 7;

        private static readonly Color32[] Colors =
        {
            new Color32(76, 128, 52, 255),
            new Color32(128, 184, 82, 255),
            new Color32(86, 140, 58, 255),
            new Color32(244, 206, 74, 255),
            new Color32(240, 240, 232, 255),
            new Color32(226, 128, 160, 255),
            new Color32(150, 152, 158, 255),
            new Color32(112, 114, 122, 255),
        };

        private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();
        private static Material material;
        private static Texture2D palette;

        public static Material Material
        {
            get
            {
                if (material != null)
                    return material;
                palette = new Texture2D(4, 2, TextureFormat.RGBA32, false)
                {
                    name = "ScatterStubPalette",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontSave
                };
                palette.SetPixels32(Colors);
                palette.Apply(false, true);
                material = new Material(CurvedWorld.FindLit()) { name = "ScatterStub (runtime)", hideFlags = HideFlags.DontSave };
                material.SetTexture("_BaseMap", palette);
                material.mainTexture = palette;
                if (material.HasProperty("_Smoothness"))
                    material.SetFloat("_Smoothness", 0.1f);
                material.color = Color.white;
                return material;
            }
        }

        public static Mesh MeshFor(string key)
        {
            var name = string.IsNullOrEmpty(key) ? "pebble" : key.Substring(key.LastIndexOf('/') + 1);
            if (Meshes.TryGetValue(name, out var mesh) && mesh != null)
                return mesh;
            var b = new Builder();
            switch (name)
            {
                case "grass_tuft":
                    Tuft(b);
                    break;
                case "flower":
                    Flower(b);
                    break;
                case "rubble":
                    b.Box(new Vector3(-0.08f, 0f, -0.05f), new Vector3(0.12f, 0.07f, 0.1f), 20f, Stone);
                    b.Box(new Vector3(0.07f, 0f, 0.04f), new Vector3(0.08f, 0.05f, 0.09f), -35f, StoneDark);
                    b.Box(new Vector3(-0.02f, 0f, 0.1f), new Vector3(0.06f, 0.04f, 0.06f), 50f, Stone);
                    break;
                default:
                    b.Box(Vector3.zero, new Vector3(0.16f, 0.08f, 0.12f), 0f, Stone);
                    break;
            }

            mesh = b.ToMesh("ScatterStub_" + name);
            Meshes[name] = mesh;
            return mesh;
        }

        private static void Tuft(Builder b)
        {
            // Четыре травинки-пирамидки, наклонённые в разные стороны.
            var lean = new[] { new Vector2(0.05f, 0.02f), new Vector2(-0.04f, 0.05f), new Vector2(0.01f, -0.06f), new Vector2(-0.05f, -0.02f) };
            var at = new[] { new Vector2(0.03f, 0.01f), new Vector2(-0.03f, 0.03f), new Vector2(0.0f, -0.03f), new Vector2(-0.02f, -0.01f) };
            var h = new[] { 0.26f, 0.2f, 0.3f, 0.17f };
            b.NormalUp = 0.75f;
            for (int i = 0; i < 4; i++)
                b.Blade(new Vector3(at[i].x, 0f, at[i].y), 0.035f, h[i], new Vector3(lean[i].x, 0f, lean[i].y), i % 2 == 0 ? GrassDark : GrassLight);
        }

        private static void Flower(Builder b)
        {
            b.NormalUp = 0.75f;
            b.Blade(Vector3.zero, 0.02f, 0.28f, new Vector3(0.02f, 0f, 0f), Stem);
            b.Box(new Vector3(0.02f, 0.26f, 0f), new Vector3(0.07f, 0.05f, 0.07f), 45f, Yellow);
            b.Blade(new Vector3(-0.04f, 0f, 0.03f), 0.03f, 0.12f, new Vector3(-0.03f, 0f, 0.02f), GrassLight);
        }

        private sealed class Builder
        {
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<int> tris = new List<int>();

            private static Vector2 Uv(int color) => new Vector2((color % 4 + 0.5f) / 4f, (color / 4 + 0.5f) / 2f);

            /// <summary>Доля «вверх» в нормали: травинки светятся как земля под ними, а не чернеют боком к солнцу.</summary>
            public float NormalUp;

            private void Tri(Vector3 a, Vector3 b, Vector3 c, int color)
            {
                var n = Vector3.Cross(b - a, c - a).normalized;
                if (NormalUp > 0f)
                    n = Vector3.Lerp(n, Vector3.up, NormalUp).normalized;
                var i = verts.Count;
                verts.Add(a);
                verts.Add(b);
                verts.Add(c);
                for (int k = 0; k < 3; k++)
                {
                    normals.Add(n);
                    uvs.Add(Uv(color));
                }

                tris.Add(i);
                tris.Add(i + 1);
                tris.Add(i + 2);
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int color)
            {
                Tri(a, b, c, color);
                Tri(a, c, d, color);
            }

            /// <summary>Травинка: трёхгранная пирамидка от основания к смещённой вершине.</summary>
            public void Blade(Vector3 at, float radius, float height, Vector3 lean, int color)
            {
                var tip = at + new Vector3(lean.x, height, lean.z);
                var p = new Vector3[3];
                for (int k = 0; k < 3; k++)
                {
                    var a = k * Mathf.PI * 2f / 3f;
                    p[k] = at + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                }

                for (int k = 0; k < 3; k++)
                    Tri(p[(k + 1) % 3], p[k], tip, color);
            }

            /// <summary>Коробка без дна: низ в <paramref name="at"/>.y, центр по xz в at.</summary>
            public void Box(Vector3 at, Vector3 size, float yaw, int color)
            {
                var r = Quaternion.Euler(0f, yaw, 0f);
                float x = size.x * 0.5f, z = size.z * 0.5f, y = size.y;
                Vector3 P(float px, float py, float pz) => at + r * new Vector3(px, py, pz);
                var a = P(-x, 0, -z);
                var bb = P(x, 0, -z);
                var c = P(x, 0, z);
                var d = P(-x, 0, z);
                var a1 = P(-x, y, -z);
                var b1 = P(x, y, -z);
                var c1 = P(x, y, z);
                var d1 = P(-x, y, z);
                Quad(a1, d1, c1, b1, color);
                Quad(a, a1, b1, bb, color);
                Quad(bb, b1, c1, c, color);
                Quad(c, c1, d1, d, color);
                Quad(d, d1, a1, a, color);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, hideFlags = HideFlags.DontSave };
                m.SetVertices(verts);
                m.SetNormals(normals);
                m.SetUVs(0, uvs);
                m.SetTriangles(tris, 0);
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
