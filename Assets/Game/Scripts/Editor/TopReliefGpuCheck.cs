using System.Text;
using ColorsAction.Level;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Шум неровного верха в шейдере (TopRelief.hlsl, на GPU) совпадает с Logic <see cref="TopRelief"/> по таблице точек
    /// (та же таблица — в xUnit TopReliefTests). Меню ColorsAction → Checks → Top Relief GPU vs C#; итог — <see cref="LastReport"/>.
    /// </summary>
    public static class TopReliefGpuCheck
    {
        private const string ComputePath = "Assets/Game/Scripts/Editor/TopReliefCheck.compute";

        public static string LastReport { get; private set; } = "not run";

        /// <summary>Точки таблицы: углы и середины клеток, дробные и далёкие координаты.</summary>
        public static Vector2[] Table()
        {
            var list = new System.Collections.Generic.List<Vector2>
            {
                new Vector2(0f, 0f), new Vector2(1.5f, -2.25f), new Vector2(10.3f, 7.7f), new Vector2(-37.6f, 91.2f)
            };
            for (int i = 0; i < 60; i++)
                list.Add(new Vector2(i * 0.731f - 20f, i * 1.37f - 41f));
            return list.ToArray();
        }

        [MenuItem("ColorsAction/Checks/Top Relief GPU vs C#")]
        public static bool Run()
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ComputePath);
            if (shader == null || !SystemInfo.supportsComputeShaders)
            {
                LastReport = "FAIL: нет compute-шейдера " + ComputePath;
                Debug.LogError(LastReport);
                return false;
            }

            var points = Table();
            var input = new ComputeBuffer(points.Length, sizeof(float) * 2);
            var output = new ComputeBuffer(points.Length, sizeof(float) * 4);
            try
            {
                input.SetData(points);
                var kernel = shader.FindKernel("CSMain");
                shader.SetBuffer(kernel, "_Points", input);
                shader.SetBuffer(kernel, "_Result", output);
                shader.Dispatch(kernel, (points.Length + 63) / 64, 1, 1);
                var result = new Vector4[points.Length];
                output.GetData(result);
                var log = new StringBuilder();
                float worstN = 0f, worstG = 0f;
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    var n = TopRelief.Noise01(p.x, p.y);
                    var (gx, gz) = TopRelief.NoiseGrad(p.x, p.y);
                    worstN = Mathf.Max(worstN, Mathf.Abs(n - result[i].x));
                    worstG = Mathf.Max(worstG, Mathf.Max(Mathf.Abs(gx - result[i].y), Mathf.Abs(gz - result[i].z)));
                    if (i < 4)
                        log.AppendLine($"({p.x}, {p.y}): C# {n:0.000000} GPU {result[i].x:0.000000}");
                }

                // высота до 0.15 м: 1e-4 шума — сотая миллиметра
                var ok = worstN < 1e-4f && worstG < 1e-3f;
                LastReport = $"{(ok ? "PASS" : "FAIL")}: {points.Length} точек, макс. разница шума {worstN:0.0e0}, градиента {worstG:0.0e0}\n{log}";
                if (ok)
                    Debug.Log("Top relief GPU check: " + LastReport);
                else
                    Debug.LogError("Top relief GPU check: " + LastReport);
                return ok;
            }
            finally
            {
                input.Release();
                output.Release();
            }
        }
    }
}
