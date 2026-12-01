using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Подсказка: на полу — только "выгравированный" маркер (кольцо с точкой), текст — внизу экрана в HUD на плашке
    /// (<see cref="Hud"/> берёт самую близкую подсказку через <see cref="Strongest"/>). Текст — ключ
    /// <c>hint.&lt;действие&gt;</c> в файле языка, кнопки в нём рисует <see cref="PromptLine"/>.
    /// Подсказка предмета или двери (<see cref="BindTargets"/>) гаснет навсегда, когда предмет подобран / дверь открыта.
    /// </summary>
    public sealed class HintMarker : MonoBehaviour
    {
        private const float ShowDistance = 4.5f;

        /// <summary>Ключ текста "открыть" для подсказки взаимодействия, привязанной только к дверям.</summary>
        public const string OpenKey = "hint.interact.open";

        /// <summary>Размер маркера на полу, м.</summary>
        public const float MarkerSize = 0.6f;

        private static readonly List<HintMarker> Active = new List<HintMarker>();

        private string action;
        private InputGlyphs glyphs;
        private CanvasGroup group;
        private RectTransform glow;
        private Transform player;
        private bool seated;
        private string textKey;
        private System.Func<bool> done;
        private System.Action completed;
        private bool finished;
        private bool builtForGamepad;
        private float weight;

        /// <summary>Окончание ключа текста для геймпада ("hint.switchTarget.gamepad"), если жест там другой.</summary>
        public const string GamepadSuffix = ".gamepad";

        /// <summary>Ключ текста подсказки действия в файле языка: "hint.jump", "hint.interact"…</summary>
        public static string KeyFor(string action) => "hint." + action;

        /// <summary>Текст подсказки (переведённый, с разметкой кнопок <c>{action:id}</c>).</summary>
        public string Text { get; private set; }

        /// <summary>Насколько подсказка "включена" игроком рядом: 0 — далеко или выполнена, 1 — игрок у маркера.</summary>
        public float Weight => weight;

        /// <summary>Самая "включённая" подсказка уровня (null — ни одной рядом).</summary>
        public static HintMarker Strongest()
        {
            HintMarker best = null;
            foreach (var m in Active)
                if (m != null && m.weight > 0.001f && (best == null || m.weight > best.weight))
                    best = m;
            return best;
        }

        /// <summary>
        /// Привязать подсказку к делу (подобрать предмет, открыть дверь): когда <paramref name="isDone"/> вернёт true,
        /// подсказка гаснет навсегда и вызывает <paramref name="onDone"/> (запомнить в сессии).
        /// <paramref name="key"/> — другой ключ текста (например <see cref="OpenKey"/>).
        /// </summary>
        public void BindTargets(System.Func<bool> isDone, System.Action onDone, string key = null)
        {
            done = isDone;
            completed = onDone;
            if (!string.IsNullOrEmpty(key))
                textKey = key;
            Refresh();
        }

        /// <param name="yaw">Поворот вокруг вертикали, градусы (оставлен для совместимости с картой: маркер круглый).</param>
        public static HintMarker Create(Transform parent, Vector3 position, string action, InputGlyphs glyphs, TMP_FontAsset font, float yaw = 0f)
        {
            var go = new GameObject($"Hint_{action}", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(100, 100);
            rect.position = position + Vector3.up * 0.02f;
            rect.rotation = Quaternion.Euler(90f, yaw, 0f);
            rect.localScale = Vector3.one * (MarkerSize / 100f);

            var marker = go.AddComponent<HintMarker>();
            marker.action = action;
            marker.glyphs = glyphs;
            marker.textKey = KeyFor(action);
            marker.group = go.AddComponent<CanvasGroup>();
            marker.group.blocksRaycasts = false;
            marker.group.interactable = false;

            // "Выгравировано" на полу тем же тёмно-серым, что и раньше текст: кольцо, точка в центре и мягкий ореол,
            // который дышит, когда игрок рядом.
            var ink = new Color(0.32f, 0.33f, 0.37f, 1f);
            var glowImg = UiFactory.Image(go.transform, "Glow", new Color(ink.r, ink.g, ink.b, 0.18f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(100, 100));
            UiSprites.Apply(glowImg, UiSprites.Circle, false);
            marker.glow = glowImg.rectTransform;
            var ring = UiFactory.Image(go.transform, "Ring", ink, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(80, 80));
            UiSprites.Apply(ring, UiSprites.Ring, false);
            var dot = UiFactory.Image(go.transform, "Dot", ink, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(26, 26));
            UiSprites.Apply(dot, UiSprites.Circle, false);
            foreach (var img in go.GetComponentsInChildren<UnityEngine.UI.Image>())
                img.raycastTarget = false;

            marker.Refresh();
            Active.Add(marker);
            return marker;
        }

        private void OnDestroy() => Active.Remove(this);

        private void Refresh()
        {
            var strings = glyphs?.Strings;
            builtForGamepad = glyphs != null && glyphs.UsingGamepad;
            var key = builtForGamepad && strings != null && strings.Has(textKey + GamepadSuffix) ? textKey + GamepadSuffix : textKey;
            // Нет строки для действия — хотя бы кнопка.
            Text = strings != null && strings.Has(key) ? strings.Get(key) : "{action:" + action + "}";
        }

        /// <summary>
        /// Положить маркер на пол: подняться до самой высокой точки уровня под ним (сглаженные перепады, соседние клетки
        /// выше на ¼–½), но не больше чем на полклетки. Иначе край маркера уходит под пол.
        /// </summary>
        private void SitOnFloor()
        {
            seated = true;
            var basePos = transform.position - Vector3.up * 0.02f;
            var half = MarkerSize * 0.5f;
            var best = basePos.y;
            var hits = new RaycastHit[8];
            for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
            {
                var p = basePos + transform.right * (half * i) + transform.up * (half * j);
                var count = Physics.RaycastNonAlloc(p + Vector3.up * 0.6f, Vector3.down, hits, 1.2f, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < count; k++)
                {
                    if (hits[k].collider.GetComponentInParent<Voxel.VoxelLevelView>() == null)
                        continue;
                    var y = hits[k].point.y;
                    if (y > best && y <= basePos.y + 0.5f)
                        best = y;
                }
            }

            transform.position = new Vector3(transform.position.x, best + 0.02f, transform.position.z);
        }

        private void LateUpdate()
        {
            // Коллайдеры уровня появляются при постройке — кладём маркер на пол в первом же кадре после неё.
            if (!seated)
                SitOnFloor();
        }

        private void Update()
        {
            if (player == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc == null)
                    return;
                player = pc.transform;
            }

            // Сменилось устройство — у подсказки может быть своя строка для геймпада.
            if (glyphs != null && glyphs.UsingGamepad != builtForGamepad)
                Refresh();

            if (!finished && done != null && done())
            {
                finished = true;
                completed?.Invoke();
            }

            var d = Vector3.Distance(player.position, transform.position);
            var target = finished ? 0f : Mathf.Clamp01((ShowDistance - d) / 1.5f);
            weight = Mathf.MoveTowards(weight, target, Time.deltaTime * 2f);

            // Маркер виден издалека (чтобы к нему тянуло), рядом — ярче и с дышащим ореолом.
            group.alpha = finished ? weight : Mathf.Lerp(0.55f, 1f, weight);
            var pulse = 1f + weight * 0.12f * (0.5f + 0.5f * Mathf.Sin(Time.time * 3f));
            glow.localScale = Vector3.one * pulse;

            // Дело сделано и подсказка погасла — больше не появится.
            if (finished && weight <= 0f)
                gameObject.SetActive(false);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Active.Clear();
    }
}
