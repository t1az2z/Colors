using System.Collections.Generic;
using ColorsAction.States;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Экран загрузки на старте сцены (запуск, новая игра, «Продолжить», выход в меню), пока строится мир
    /// (<see cref="LevelLoading"/>): полноэкранные картинки из Resources/Loading сменяют друг друга плавным перетеканием
    /// с медленным наездом, внизу — тонкая полоска хода. Когда загрузка кончилась, экран плавно уходит.
    /// Картинки — заглушки, их можно подменять своими (любые текстуры в папке, по имени по порядку).
    /// </summary>
    public sealed class LoadingScreen : MonoBehaviour
    {
        public const string ResourceFolder = "Loading";

        /// <summary>Сколько картинка держится, с (без перетекания).</summary>
        private const float Hold = 3.2f;

        /// <summary>Перетекание одной картинки в другую, с.</summary>
        private const float Blend = 1.4f;

        /// <summary>Уход экрана после загрузки, с.</summary>
        private const float FadeOut = 0.8f;

        /// <summary>Наезд за время показа картинки (доля масштаба).</summary>
        private const float Zoom = 0.06f;

        public static LoadingScreen Current { get; private set; }

        /// <summary>Экран на виду (идёт загрузка или он ещё уходит).</summary>
        public static bool Visible => Current != null;

        /// <summary>Сколько раз сменилась картинка (для плейтеста).</summary>
        public int Swaps { get; private set; }

        /// <summary>Самый долгий кадр под экраном, мс (для плейтеста).</summary>
        public float MaxFrameMs { get; private set; }

        public int Frames { get; private set; }

        /// <summary>Кадров дольше 100 мс под экраном (картинка в них стоит).</summary>
        public int LongFrames { get; private set; }

        /// <summary>Последний снимок хода для плейтеста: живёт и после ухода экрана.</summary>
        public static (int Frames, int LongFrames, float MaxFrameMs, int Swaps, float Seconds) LastStats { get; private set; }

        private float started = -1f;

        private LevelLoading loading;
        private readonly List<Texture2D> pictures = new List<Texture2D>();
        private RawImage back;
        private RawImage front;
        private RectTransform bar;
        private CanvasGroup group;
        private int index;
        private float shown;
        private float leaving = -1f;
        private float lastTime;

        public static LoadingScreen Show(LevelLoading loading, Transform parent = null)
        {
            if (Current != null)
                return Current;
            var go = new GameObject("LoadingScreen");
            if (parent != null)
                go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // над всем интерфейсом, но под шторкой ScreenFade (short.MaxValue): перезапуск сцены проявляется из чёрного
            canvas.sortingOrder = short.MaxValue - 1;
            var screen = go.AddComponent<LoadingScreen>();
            screen.loading = loading;
            screen.group = go.AddComponent<CanvasGroup>();
            screen.group.blocksRaycasts = true;
            screen.Build();
            Current = screen;
            return screen;
        }

        private void Build()
        {
            foreach (var t in Resources.LoadAll<Texture2D>(ResourceFolder))
                pictures.Add(t);
            pictures.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            var black = Stretch(new GameObject("Black", typeof(RectTransform), typeof(Image)));
            var blackImage = black.GetComponent<Image>();
            blackImage.color = Color.black;
            blackImage.raycastTarget = false;
            back = Picture("Back");
            front = Picture("Front");
            // порядок: чёрный, текущая (front), следующая поверх (back), полоска
            front.transform.SetSiblingIndex(1);
            if (pictures.Count > 0)
            {
                // первая картинка — случайная: на каждом старте разная
                index = Random.Range(0, pictures.Count);
                front.texture = pictures[index];
                front.color = Color.white;
            }

            // полоска хода: тонкая, внизу, по всей ширине
            var track = new GameObject("Track", typeof(RectTransform), typeof(Image));
            track.transform.SetParent(transform, false);
            var trackRect = (RectTransform)track.transform;
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.sizeDelta = new Vector2(0f, 4f);
            var trackImage = track.GetComponent<Image>();
            trackImage.color = new Color(1f, 1f, 1f, 0.12f);
            trackImage.raycastTarget = false;
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(track.transform, false);
            bar = (RectTransform)fill.transform;
            bar.anchorMin = Vector2.zero;
            bar.anchorMax = new Vector2(0f, 1f);
            bar.offsetMin = bar.offsetMax = Vector2.zero;
            var fillImage = fill.GetComponent<Image>();
            fillImage.color = new Color(1f, 1f, 1f, 0.75f);
            fillImage.raycastTarget = false;
            lastTime = Time.realtimeSinceStartup;
        }

        private RawImage Picture(string name)
        {
            var go = Stretch(new GameObject(name, typeof(RectTransform), typeof(RawImage)));
            var image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            image.color = new Color(1f, 1f, 1f, 0f);
            return image;
        }

        private GameObject Stretch(GameObject go)
        {
            go.transform.SetParent(transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return go;
        }

        private void Update()
        {
            // время — реальное: под экраном загрузки игровое стоит, а кадры бывают долгими
            var now = Time.realtimeSinceStartup;
            var dt = Mathf.Min(now - lastTime, 0.25f);
            if (started < 0f)
                started = now;
            if (Frames > 1)
            {
                var ms = (now - lastTime) * 1000f;
                MaxFrameMs = Mathf.Max(MaxFrameMs, ms);
                if (ms > 100f)
                    LongFrames++;
            }
            lastTime = now;
            Frames++;

            shown += dt;
            // нижняя картинка (front) — текущая, верхняя (back) проявляется поверх следующей
            if (pictures.Count > 1 && shown > Hold + Blend)
            {
                index = (index + 1) % pictures.Count;
                (back, front) = (front, back);
                front.transform.SetSiblingIndex(1);
                back.transform.SetSiblingIndex(2);
                shown -= Hold + Blend;
                Swaps++;
            }

            if (pictures.Count > 0)
            {
                front.texture = pictures[index];
                front.color = Color.white;
                Scale(front, shown + Blend);
            }

            if (pictures.Count > 1 && shown > Hold)
            {
                back.texture = pictures[(index + 1) % pictures.Count];
                back.color = new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, (shown - Hold) / Blend));
                Scale(back, shown - Hold);
            }
            else
                back.color = new Color(1f, 1f, 1f, 0f);

            if (bar != null && loading != null)
                bar.anchorMax = new Vector2(Mathf.MoveTowards(bar.anchorMax.x, loading.Progress, dt * 1.5f), 1f);

            if (leaving < 0f && (loading == null || loading.Done))
                leaving = 0f;
            if (leaving >= 0f)
            {
                if (bar != null)
                    bar.anchorMax = Vector2.one;
                leaving += dt;
                group.alpha = 1f - Mathf.SmoothStep(0f, 1f, leaving / FadeOut);
                group.blocksRaycasts = false;
                if (leaving >= FadeOut)
                    Destroy(gameObject);
            }
        }

        /// <summary>Медленный наезд на картинку и вписывание с обрезкой по краям (картинка заполняет экран).</summary>
        private void Scale(RawImage image, float time)
        {
            if (image.texture == null)
                return;
            var screenAspect = Screen.height > 0 ? Screen.width / (float)Screen.height : 16f / 9f;
            var texAspect = image.texture.width / (float)Mathf.Max(1, image.texture.height);
            var rect = new Rect(0f, 0f, 1f, 1f);
            if (texAspect > screenAspect)
            {
                rect.width = screenAspect / texAspect;
                rect.x = (1f - rect.width) * 0.5f;
            }
            else
            {
                rect.height = texAspect / screenAspect;
                rect.y = (1f - rect.height) * 0.5f;
            }

            var z = 1f + Zoom * Mathf.Clamp01(time / (Hold + Blend * 2f));
            var w = rect.width / z;
            var h = rect.height / z;
            image.uvRect = new Rect(rect.x + (rect.width - w) * 0.5f, rect.y + (rect.height - h) * 0.5f, w, h);
        }

        private void OnDestroy()
        {
            LastStats = (Frames, LongFrames, MaxFrameMs, Swaps, started < 0f ? 0f : Time.realtimeSinceStartup - started);
            if (Current == this)
                Current = null;
        }
    }
}
