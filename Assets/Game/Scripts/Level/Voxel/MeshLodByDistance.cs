using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Уровни детализации склеенных деревьев (<see cref="RevealMeshBatch"/>): в меше куска 16×16 лежат все уровни, здесь по
    /// расстоянию от камеры выбирается один (<see cref="Renderer.forceMeshLod"/>). Автоматический выбор Unity не годится:
    /// он судит по размеру всего куска на экране, а не дерева. Расстояния — Streaming.json, treeLodDistances.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MeshLodByDistance : MonoBehaviour
    {
        /// <summary>С какого расстояния (м) включается уровень 1, 2, …</summary>
        public static float[] Distances { get; set; } = { 40f, 80f };

        /// <summary>На сколько метров ближе надо подойти, чтобы вернуть подробный уровень: иначе на границе он мигал бы.</summary>
        private const float Hysteresis = 4f;
        private const int EveryFrames = 6;

        private readonly List<(MeshRenderer renderer, Bounds bounds)> items = new List<(MeshRenderer, Bounds)>();
        private Transform cam;
        private int phase;
        private Vector3 last;

        public static void Add(GameObject owner, MeshRenderer renderer, Bounds bounds)
        {
            // вне Play Mode (редактор уровней) никто не переключает — всегда подробный
            renderer.forceMeshLod = 0;
            if (!Application.isPlaying)
                return;
            if (!owner.TryGetComponent<MeshLodByDistance>(out var lod))
                lod = owner.AddComponent<MeshLodByDistance>();
            lod.items.Add((renderer, bounds));
            if (lod.FindCamera())
                lod.Select(renderer, bounds, lod.cam.position);
        }

        private void Awake() => phase = Random.Range(0, EveryFrames);

        private void LateUpdate()
        {
            if (!FindCamera())
                return;
            var at = cam.position;
            // телепорт и смена кадра камеры — сразу, иначе вблизи на миг остались бы упрощённые деревья
            var jumped = (at - last).sqrMagnitude > Hysteresis * Hysteresis;
            if (!jumped && (Time.frameCount + phase) % EveryFrames != 0)
                return;
            last = at;
            foreach (var (r, bounds) in items)
                if (r != null)
                    Select(r, bounds, at);
        }

        private bool FindCamera()
        {
            if (cam == null)
                cam = Camera.main != null ? Camera.main.transform : null;
            return cam != null;
        }

        private void Select(MeshRenderer r, Bounds bounds, Vector3 at)
        {
            var have = r.forceMeshLod;
            var want = LevelAt(Mathf.Sqrt(bounds.SqrDistance(at)), have);
            if (want != have)
                r.forceMeshLod = (short)want;
        }

        private static int LevelAt(float distance, int have)
        {
            var level = 0;
            for (int i = 0; i < Distances.Length && i < RevealMeshBatch.LodLevels - 1; i++)
                if (distance > Distances[i] - (have > i ? Hysteresis : 0f))
                    level = i + 1;
            return level;
        }
    }
}
