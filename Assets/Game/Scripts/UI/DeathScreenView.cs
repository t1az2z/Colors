using ColorsAction.Configs;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Заливка экрана после смерти игрока: один полноэкранный RawImage с шейдером ColorsAction/UI/DeathWipe
    /// (вся геометрия клеток считается в шейдере, без пост-эффектов). Свой Canvas поверх HUD, под шторкой
    /// <see cref="ScreenFade"/>. Ход по времени и выбор паттерна — <see cref="PlayerDamageReceiver"/>.
    /// </summary>
    public sealed class DeathScreenView : MonoBehaviour
    {
        /// <summary>Материал с шейдером (Resources), из него берётся копия.</summary>
        public const string MaterialPath = "UI/DeathWipe";

        public const string ShaderName = "ColorsAction/UI/DeathWipe";

        private static DeathScreenView instance;

        private RawImage image;
        private Material material;

        public static DeathScreenView Instance => instance;

        /// <summary>Материал заливки (автотесты дорисовывают его поверх кадра камеры).</summary>
        public Material Material => material;

        /// <summary>Заливка сейчас видна (для автотестов).</summary>
        public bool Showing => image != null && image.enabled;

        /// <summary>Последнее значение хода: 0 — пусто, 1 — закрыто, 2 — ушло.</summary>
        public float Progress { get; private set; }

        public static DeathScreenView Ensure()
        {
            if (instance != null)
                return instance;
            var go = new GameObject("DeathScreen");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue - 1;
            instance = go.AddComponent<DeathScreenView>();
            instance.image = new GameObject("Wipe", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            instance.image.transform.SetParent(go.transform, false);
            instance.image.raycastTarget = false;
            var rect = instance.image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            instance.material = CreateMaterial();
            instance.image.material = instance.material;
            instance.image.enabled = false;
            return instance;
        }

        /// <summary>Своя копия материала заливки (null — шейдер не найден).</summary>
        public static Material CreateMaterial()
        {
            var source = Resources.Load<Material>(MaterialPath);
            if (source != null)
                return new Material(source);
            var shader = Shader.Find(ShaderName);
            return shader != null ? new Material(shader) : null;
        }

        /// <summary>
        /// Настраивает материал под паттерн: цвета (убийца / подсказка), точка гибели на экране (0..1),
        /// зерно случайности и отражение угла старта.
        /// </summary>
        public static void Setup(Material target, DeathPatternConfig pattern, DeathScreenConfig config, Color killer, Color counter,
            Vector2 origin, int seed, bool mirrorX, bool mirrorY)
        {
            if (target == null || pattern == null || config == null)
                return;
            target.SetColor("_ColorA", killer);
            target.SetColor("_ColorB", counter);
            target.SetFloat("_Order", (int)pattern.Order);
            target.SetFloat("_Shape", (int)pattern.Shape);
            target.SetFloat("_Split", (int)pattern.Split);
            target.SetFloat("_Grid", (int)pattern.Grid);
            target.SetFloat("_Cells", config.CellsOf(pattern));
            target.SetFloat("_Spread", config.SpreadOf(pattern));
            target.SetFloat("_Spin", pattern.Spin * Mathf.Deg2Rad);
            target.SetFloat("_Pop", pattern.Pop ? 1f : 0f);
            target.SetFloat("_Invert", pattern.Invert ? 1f : 0f);
            target.SetFloat("_MirrorX", mirrorX ? 1f : 0f);
            target.SetFloat("_MirrorY", mirrorY ? 1f : 0f);
            target.SetFloat("_Seed", seed % 997);
            target.SetFloat("_Bevel", config.Bevel);
            target.SetFloat("_Jitter", config.Jitter);
            target.SetVector("_Origin", new Vector4(origin.x, origin.y, 0f, 0f));
            target.SetFloat("_Progress", 0f);
        }

        public void Begin(DeathPatternConfig pattern, DeathScreenConfig config, Color killer, Color counter, Vector2 origin, int seed,
            bool mirrorX, bool mirrorY)
        {
            Setup(material, pattern, config, killer, counter, origin, seed, mirrorX, mirrorY);
            SetProgress(0f);
        }

        public void SetProgress(float progress)
        {
            Progress = progress;
            if (material == null)
                return;
            material.SetFloat("_Progress", progress);
            material.SetVector("_Size", new Vector4(Screen.width, Screen.height, 0f, 0f));
            image.enabled = progress > 0f && progress < 2f;
        }

        public void Hide()
        {
            Progress = 0f;
            if (image != null)
                image.enabled = false;
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
            if (material != null)
                Destroy(material);
        }
    }
}
