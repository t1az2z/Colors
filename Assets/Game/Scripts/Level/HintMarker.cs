using TMPro;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Подсказка, "выгравированная" на полу: проявляется, когда игрок рядом; кнопка подстраивается под устройство ввода
    /// (текст — ключ <c>hint.&lt;действие&gt;</c> в файле языка, кнопка — <see cref="PromptLine"/>).
    /// Подсказка предмета или двери (<see cref="BindTargets"/>) гаснет навсегда, когда предмет подобран / дверь открыта.
    /// </summary>
    public sealed class HintMarker : MonoBehaviour
    {
        private const float ShowDistance = 4.5f;

        /// <summary>Ключ текста "открыть" для подсказки взаимодействия, привязанной только к дверям.</summary>
        public const string OpenKey = "hint.interact.open";

        private string action;
        private InputGlyphs glyphs;
        private PromptLine line;
        private Transform player;
        private bool seated;
        private int createdFrame;
        private string textKey;
        private System.Func<bool> done;
        private System.Action completed;
        private bool finished;
        private bool builtForGamepad;

        /// <summary>Окончание ключа текста для геймпада ("hint.switchTarget.gamepad"), если жест там другой.</summary>
        public const string GamepadSuffix = ".gamepad";

        /// <summary>Ключ текста подсказки действия в файле языка: "hint.jump", "hint.interact"…</summary>
        public static string KeyFor(string action) => "hint." + action;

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

        /// <param name="yaw">Поворот вокруг вертикали, градусы: верх надписи смотрит в эту сторону (0 — +Z, 90 — +X),
        /// игрок читает её, глядя по направлению yaw. Превью в веб-редакторе уровней — тот же размер и поворот.</param>
        public static HintMarker Create(Transform parent, Vector3 position, string action, InputGlyphs glyphs, TMP_FontAsset font, float yaw = 0f)
        {
            var go = new GameObject($"Hint_{action}", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(400, 120);
            rect.position = position + Vector3.up * 0.02f;
            rect.rotation = Quaternion.Euler(90f, yaw, 0f);
            rect.localScale = Vector3.one * 0.006f;

            var marker = go.AddComponent<HintMarker>();
            marker.action = action;
            marker.glyphs = glyphs;
            marker.textKey = KeyFor(action);
            marker.createdFrame = Time.frameCount;

            // "Выгравировано" на полу: текст и клавиши — тёмно-серые, подписи клавиш — светлые.
            var ink = new Color(0.32f, 0.33f, 0.37f, 1f);
            var style = new PromptStyle
            {
                Font = font != null ? font : UiFonts.Main,
                FontSize = 64,
                FontStyle = FontStyles.Bold,
                TextColor = ink,
                Alignment = TextAnchor.MiddleCenter,
                KeyColor = ink,
                KeyTextColor = new Color(0.93f, 0.93f, 0.92f, 1f),
                PadColor = ink,
                PadTextColor = new Color(0.93f, 0.93f, 0.92f, 1f)
            };
            marker.line = PromptLine.Create(go.transform, "Text", rect.sizeDelta, style, glyphs);
            marker.line.Alpha = 0f;
            marker.Refresh();
            return marker;
        }

        private void Refresh()
        {
            var strings = glyphs?.Strings;
            builtForGamepad = glyphs != null && glyphs.UsingGamepad;
            var key = builtForGamepad && strings != null && strings.Has(textKey + GamepadSuffix) ? textKey + GamepadSuffix : textKey;
            // Нет строки для действия — хотя бы кнопка.
            var text = strings != null && strings.Has(key) ? strings.Get(key) : "{action:" + action + "}";
            line.SetText(text);
        }

        /// <summary>
        /// Положить надпись на пол: подняться до самой высокой точки уровня под ней (сглаженные перепады, соседние клетки
        /// выше на ¼–½), но не больше чем на полклетки. Иначе края длинной надписи уходят под пол. Размер известен после вёрстки.
        /// Тот же расчёт — hintFloor в веб-редакторе уровней.
        /// </summary>
        private void SitOnFloor()
        {
            var rect = (RectTransform)line.transform;
            var size = Vector2.Scale(rect.rect.size, transform.lossyScale);
            if (size.x <= 0f)
                return;
            seated = true;
            var basePos = transform.position - Vector3.up * 0.02f;
            var right = transform.right * (size.x * 0.5f);
            var up = transform.up * (size.y * 0.5f);
            var best = basePos.y;
            var hits = new RaycastHit[8];
            for (int i = -4; i <= 4; i++)
            for (int j = -1; j <= 1; j++)
            {
                var p = basePos + right * (i / 4f) + up * j;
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
            // Размер строки подсказки известен после вёрстки Canvas (она идёт после LateUpdate) — ждём кадр.
            if (!seated && line != null && Time.frameCount > createdFrame + 1)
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
            line.Alpha = Mathf.MoveTowards(line.Alpha, target, Time.deltaTime * 2f);
            // Дело сделано и подсказка погасла — больше не появится.
            if (finished && line.Alpha <= 0f)
                gameObject.SetActive(false);
        }
    }
}
