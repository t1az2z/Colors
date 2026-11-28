using System;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Чёрная шторка на весь экран поверх всего (свой Canvas, переживает перезагрузку сцены). «Новая игра» поверх
    /// сохранения: затемнить → перезапустить сцену → проявить уже новый мир. Время реальное.
    /// </summary>
    public sealed class ScreenFade : MonoBehaviour
    {
        private static ScreenFade instance;

        private CanvasGroup group;
        private float target;
        private float speed = 3f;
        private Action done;

        /// <summary>Шторка видна хоть немного.</summary>
        public static bool Visible => instance != null && instance.group.alpha > 0f;

        /// <summary>Затемнить экран за <paramref name="seconds"/> и потом вызвать <paramref name="then"/>.</summary>
        public static void ToBlack(float seconds, Action then)
        {
            var fade = Ensure();
            fade.target = 1f;
            fade.speed = 1f / Mathf.Max(0.01f, seconds);
            fade.done = then;
        }

        /// <summary>Сразу чёрный экран, потом проявить мир за <paramref name="seconds"/>.</summary>
        public static void FromBlack(float seconds)
        {
            var fade = Ensure();
            fade.group.alpha = 1f;
            fade.target = 0f;
            fade.speed = 1f / Mathf.Max(0.01f, seconds);
            fade.done = null;
        }

        private static ScreenFade Ensure()
        {
            if (instance != null)
                return instance;
            var go = new GameObject("ScreenFade");
            DontDestroyOnLoad(go);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            instance = go.AddComponent<ScreenFade>();
            instance.group = go.AddComponent<CanvasGroup>();
            instance.group.alpha = 0f;
            instance.group.blocksRaycasts = false;
            var image = new GameObject("Black", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(go.transform, false);
            image.color = Color.black;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return instance;
        }

        private void Update()
        {
            group.alpha = Mathf.MoveTowards(group.alpha, target, speed * Time.unscaledDeltaTime);
            if (Mathf.Approximately(group.alpha, target) && done != null)
            {
                var callback = done;
                done = null;
                callback();
            }
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }
    }
}
