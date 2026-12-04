using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Подсказка: на полу — только точка (префаб <see cref="HintWisp"/>: островок травы с белым огоньком), текст — внизу экрана в HUD на плашке
    /// (<see cref="Hud"/> берёт самую близкую подсказку через <see cref="Strongest"/>). Текст — ключ
    /// <c>hint.&lt;действие&gt;</c> в файле языка, кнопки в нём рисует <see cref="PromptLine"/>.
    /// Подсказка предмета или двери (<see cref="BindTargets"/>) гаснет навсегда, когда предмет подобран / дверь открыта.
    /// </summary>
    public sealed class HintMarker : MonoBehaviour
    {
        private const float ShowDistance = 4.5f;

        /// <summary>Ключ текста "открыть" для подсказки взаимодействия, привязанной только к дверям.</summary>
        public const string OpenKey = "hint.interact.open";

        /// <summary>Размер точки на полу (островок травы), м: по нему точка садится на пол.</summary>
        public const float MarkerSize = 0.8f;

        private static readonly List<HintMarker> Active = new List<HintMarker>();

        private string action;
        private InputGlyphs glyphs;
        private HintWisp wisp;
        private Voxel.GrassPatch patch;
        private ColorsAction.Configs.GrassConfig grass;
        private Transform player;
        private bool seated;
        private string textKey;
        private System.Func<bool> done;
        private System.Action completed;
        private bool finished;
        private bool builtForGamepad;
        private int builtScheme = -1;
        private float weight;

        /// <summary>Окончание ключа текста для геймпада ("hint.switchTarget.gamepad"), если жест там другой.</summary>
        public const string GamepadSuffix = ".gamepad";

        /// <summary>Окончание ключа текста для альтернативной схемы геймпада ("hint.items.gamepadAlt"); нет такой строки — <see cref="GamepadSuffix"/>.</summary>
        public const string GamepadAltSuffix = ".gamepadAlt";

        /// <summary>Окончание ключа для «Тип 3» ("hint.cameraTurn.gamepad3"); нет такой строки — как у «Тип 2» (<see cref="GamepadAltSuffix"/>).</summary>
        public const string Gamepad3Suffix = ".gamepad3";

        /// <summary>Окончание ключа для клавиатуры во второй схеме ("hint.run.keyboardAlt": перекат на Shift).</summary>
        public const string KeyboardAltSuffix = ".keyboardAlt";

        /// <summary>Окончание ключа для клавиатуры со свободной камерой ("hint.cameraTurn.keyboardFree": Q/E не крутят).</summary>
        public const string KeyboardFreeSuffix = ".keyboardFree";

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

        /// <param name="yaw">Поворот вокруг вертикали, градусы.</param>
        /// <param name="grassConfig">Трава островка (Grass.json); null — островка нет, только огонёк.</param>
        public static HintMarker Create(Transform parent, Vector3 position, string action, InputGlyphs glyphs, TMP_FontAsset font, float yaw = 0f,
            ColorsAction.Configs.GrassConfig grassConfig = null)
        {
            var go = new GameObject($"Hint_{action}");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            var marker = go.AddComponent<HintMarker>();
            marker.action = action;
            marker.glyphs = glyphs;
            marker.textKey = KeyFor(action);
            var prefab = Resources.Load<HintWisp>(HintWisp.Resource);
            marker.grass = grassConfig;
            if (prefab != null)
            {
                marker.wisp = Instantiate(prefab, go.transform, false);
                marker.patch = marker.wisp.GetComponentInChildren<Voxel.GrassPatch>();
            }
            else
                Debug.LogWarning("Hint marker prefab not found: Resources/" + HintWisp.Resource + " (ColorsAction → Level → Rebuild Hint Marker)");

            marker.Refresh();
            Active.Add(marker);
            return marker;
        }

        private void OnDestroy() => Active.Remove(this);

        private void Refresh()
        {
            var strings = glyphs?.Strings;
            builtForGamepad = glyphs != null && glyphs.UsingGamepad;
            builtScheme = glyphs != null && glyphs.Input != null ? glyphs.Input.SchemeRevision : -1;
            var alt = builtForGamepad && glyphs.Input != null && glyphs.Input.AltPadScheme;
            var keyboardAlt = !builtForGamepad && glyphs != null && glyphs.Input != null && glyphs.Input.AltPadScheme;
            var keyboardFree = !builtForGamepad && glyphs != null && glyphs.Input != null && glyphs.Input.FreeCamera;
            var third = builtForGamepad && glyphs.Input != null && glyphs.Input.DpadCameraScheme;
            var key = third && strings != null && strings.Has(textKey + Gamepad3Suffix) ? textKey + Gamepad3Suffix
                : alt && strings != null && strings.Has(textKey + GamepadAltSuffix) ? textKey + GamepadAltSuffix
                : keyboardFree && strings != null && strings.Has(textKey + KeyboardFreeSuffix) ? textKey + KeyboardFreeSuffix
                : keyboardAlt && strings != null && strings.Has(textKey + KeyboardAltSuffix) ? textKey + KeyboardAltSuffix
                : builtForGamepad && strings != null && strings.Has(textKey + GamepadSuffix) ? textKey + GamepadSuffix : textKey;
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
            var basePos = transform.position;
            var half = MarkerSize * 0.5f;
            var best = basePos.y;
            var hits = new RaycastHit[8];
            for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
            {
                var p = basePos + transform.right * (half * i) + transform.forward * (half * j);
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

            transform.position = new Vector3(transform.position.x, best, transform.position.z);
            // трава островка — в мировых координатах: ставится, когда точка уже на полу
            if (patch != null)
                patch.Build(grass);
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
            if (glyphs != null && (glyphs.UsingGamepad != builtForGamepad || (glyphs.Input != null && glyphs.Input.SchemeRevision != builtScheme)))
                Refresh();

            if (!finished && done != null && done())
            {
                finished = true;
                completed?.Invoke();
            }

            var d = Vector3.Distance(player.position, transform.position);
            var target = finished ? 0f : Mathf.Clamp01((ShowDistance - d) / 1.5f);
            weight = Mathf.MoveTowards(weight, target, Time.deltaTime * 2f);

            if (wisp != null)
            {
                wisp.SetNear(weight);
                if (finished)
                    wisp.Extinguish();
            }

            // Дело сделано: огонёк гас, текст ушёл — подсказка больше не появится (трава остаётся).
            if (finished && weight <= 0f && (wisp == null || wisp.Out))
                enabled = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Active.Clear();
    }
}
