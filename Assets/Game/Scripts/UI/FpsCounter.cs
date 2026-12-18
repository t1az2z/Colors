using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Счётчик FPS в левом верхнем углу поверх всего (свой Canvas, переживает перезагрузку сцены). Среднее за
    /// полсекунды по реальному времени (пауза и замедление не влияют); цвет — зелёный от 55, жёлтый от 30, ниже — красный.
    /// Создаёт <see cref="GameBootstrap"/>.
    /// </summary>
    public sealed class FpsCounter : MonoBehaviour
    {
        private const float Interval = 0.5f;

        private static FpsCounter instance;

        private TextMeshProUGUI label;
        private float elapsed;
        private int frames;

        public static void Ensure()
        {
            if (instance != null)
                return;
            var go = new GameObject("FpsCounter");
            DontDestroyOnLoad(go);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue - 2;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            instance = go.AddComponent<FpsCounter>();
            var text = UiFactory.Text(go.transform, "Label", "FPS", 26, TextAnchor.UpperLeft, Color.white);
            text.outlineWidth = 0.25f;
            text.outlineColor = Color.black;
            var rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(12f, -8f);
            rect.sizeDelta = new Vector2(200f, 40f);
            instance.label = text;
        }

        private void Update()
        {
            elapsed += Time.unscaledDeltaTime;
            frames++;
            if (elapsed < Interval)
                return;
            var fps = frames / elapsed;
            label.text = "FPS " + Mathf.RoundToInt(fps);
            label.color = fps >= 55f ? new Color(0.45f, 1f, 0.45f) : fps >= 30f ? new Color(1f, 0.9f, 0.35f) : new Color(1f, 0.4f, 0.35f);
            elapsed = 0f;
            frames = 0;
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }
    }
}
