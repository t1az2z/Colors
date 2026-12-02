using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Экранный слой для интерфейса, привязанного к точке мира (полосы врагов, «!» над головой).
    /// Раньше такие элементы были World Space канвасами: они рисуются вместе с прозрачной геометрией, ДО пост-обработки,
    /// и не пишут глубину — поэтому DOF, туман и bloom брали глубину того, что ЗА ними (дальний план, обрыв) и размывали
    /// их. Канвас Screen Space Overlay рисуется ПОСЛЕ пост-обработки — элементы всегда чёткие; положение и размер
    /// считаются из мировой точки каждый кадр, так что на экране они ведут себя как раньше.
    /// </summary>
    public static class WorldUiLayer
    {
        /// <summary>Под HUD (10) и полосой босса (5): меню и HUD всегда поверх.</summary>
        private const int SortingOrder = 4;

        private static Canvas canvas;

        private static Canvas Canvas
        {
            get
            {
                if (canvas != null)
                    return canvas;
                var go = new GameObject("WorldUi", typeof(RectTransform));
                canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = SortingOrder;
                canvas.pixelPerfect = false;
                return canvas;
            }
        }

        /// <summary>Новый элемент слоя: якорь в левом нижнем углу экрана, позицию задаёт <see cref="Place"/>.</summary>
        public static RectTransform Create(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(Canvas.transform, false);
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.pivot = new Vector2(0.5f, 0.5f);
            return rect;
        }

        /// <summary>
        /// Ставит элемент в экранную проекцию точки мира (с изгибом мира) и масштабирует так, будто одна единица
        /// канваса — <paramref name="metersPerUnit"/> метров на этой глубине.
        /// </summary>
        /// <returns>false — точка за камерой или камеры нет: элемент надо спрятать.</returns>
        public static bool Place(RectTransform rect, Vector3 world, float metersPerUnit)
        {
            var cam = Camera.main;
            if (cam == null)
                return false;
            var screen = cam.WorldToScreenPoint(CurvedWorld.Bend(world));
            if (screen.z <= cam.nearClipPlane)
                return false;

            var pixelsPerMeter = cam.orthographic
                ? cam.pixelHeight / (2f * cam.orthographicSize)
                : cam.pixelHeight / (2f * screen.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
            var k = Mathf.Max(0.0001f, canvas != null ? canvas.scaleFactor : 1f);
            // Целые пиксели: без субпиксельного сдвига картинка не «плывёт» при билинейной выборке.
            rect.anchoredPosition = new Vector2(Mathf.Round(screen.x), Mathf.Round(screen.y)) / k;
            rect.localScale = Vector3.one * (metersPerUnit * pixelsPerMeter / k);
            return true;
        }
    }
}
