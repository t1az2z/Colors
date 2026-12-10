using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вспышка «X» в момент попадания двойного удара кинжалами (<see cref="ColorsAction.Configs.AttackMotion.DoubleStab"/>):
    /// две яркие полосы цвета оружия крест-накрест, лицом к камере. Быстро вырастают и тают; время реальное —
    /// вспышка видна во время фриз-кадров.
    /// </summary>
    public sealed class CrossFlash : MonoBehaviour
    {
        private const float Life = 0.22f;
        private const float Grow = 0.06f;
        private const float Length = 1.1f;
        private const float Width = 0.15f;
        private static Material material;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private readonly LineRenderer[] lines = new LineRenderer[2];
        private MaterialPropertyBlock block;
        private Color color;
        private float time;

        private static Material Material
        {
            get
            {
                if (material == null)
                    material = new Material(CurvedWorld.FindUnlit()) { name = "CrossFlash (runtime)" };
                return material;
            }
        }

        public static CrossFlash Spawn(Vector3 point, Color weaponColor)
        {
            var go = new GameObject("CrossFlash") { layer = Debris.Layer };
            var cam = Camera.main;
            // Чуть ближе к камере, чем точка попадания: крест не прячется в цели и за кубом игрока.
            if (cam != null)
            {
                point -= cam.transform.forward * 0.9f;
                go.transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
            }

            go.transform.position = point;
            var fx = go.AddComponent<CrossFlash>();
            fx.color = Color.Lerp(weaponColor, Color.white, 0.08f) * 1.5f;
            fx.color.a = 1f;
            for (int i = 0; i < 2; i++)
            {
                var child = new GameObject(i == 0 ? "A" : "B") { layer = Debris.Layer };
                child.transform.SetParent(go.transform, false);
                child.transform.localRotation = Quaternion.Euler(0f, 0f, i == 0 ? 45f : -45f);
                var line = child.AddComponent<LineRenderer>();
                line.sharedMaterial = Material;
                line.positionCount = 2;
                line.useWorldSpace = false;
                line.alignment = LineAlignment.TransformZ;
                line.numCapVertices = 2;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                fx.lines[i] = line;
            }

            fx.Apply();
            return fx;
        }

        private void LateUpdate()
        {
            time += Time.unscaledDeltaTime;
            if (time >= Life)
            {
                Destroy(gameObject);
                return;
            }

            Apply();
        }

        private void Apply()
        {
            // Быстрый рост до полной длины, затем полосы сужаются и тают.
            var grow = Mathf.Clamp01(time / Grow);
            var half = Length * 0.5f * (1f - (1f - grow) * (1f - grow));
            var fade = time <= Grow ? 1f : 1f - (time - Grow) / (Life - Grow);
            block ??= new MaterialPropertyBlock();
            block.SetColor(BaseColorId, color);
            foreach (var line in lines)
            {
                line.SetPosition(0, new Vector3(0f, -half, 0f));
                line.SetPosition(1, new Vector3(0f, half, 0f));
                line.widthMultiplier = Width * fade;
                line.startColor = line.endColor = color;
                line.SetPropertyBlock(block);
            }
        }
    }
}
