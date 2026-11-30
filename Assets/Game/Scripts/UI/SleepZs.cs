using System.Collections.Generic;
using ColorsAction.Configs;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Буквы Z над спящим персонажем в главном меню (<see cref="MainMenuStage"/>, позы сна). Каждая Z — буква шрифтом
    /// интерфейса (<see cref="UiFonts.Main"/>), повёрнута к камере; появляется над головой, поднимается, покачивается, растёт и тает. Числа —
    /// MainMenu.json → sleep.snore. <see cref="Tick"/> зовёт сцена меню каждый кадр: <c>spawn</c> — можно ли выпускать
    /// новые, <c>alpha</c> — общая прозрачность (уходит к нулю, когда персонаж встаёт).
    /// </summary>
    public sealed class SleepZs : MonoBehaviour
    {
        /// <summary>Размер шрифта, при котором заглавная Z — примерно 1 м (дальше масштаб — высота буквы).</summary>
        private const float FontSize = 14f;

        private sealed class Letter
        {
            public GameObject Go;
            public TextMeshPro Text;
            public float Age;
            public float Phase;
            public Vector3 Origin;
            public bool Alive;
        }

        private readonly List<Letter> letters = new List<Letter>();
        private MainMenuSnoreConfig config;
        private float timer;
        private int count;

        public static SleepZs Create(Transform parent, MainMenuSnoreConfig config)
        {
            var go = new GameObject("SleepZs");
            go.transform.SetParent(parent, false);
            var zs = go.AddComponent<SleepZs>();
            zs.config = config ?? new MainMenuSnoreConfig();
            return zs;
        }

        /// <summary>Сколько букв сейчас в воздухе (автотесты).</summary>
        public int Visible
        {
            get
            {
                var n = 0;
                foreach (var l in letters)
                    if (l.Alive)
                        n++;
                return n;
            }
        }

        /// <param name="head">Точка над головой, откуда вылетают буквы.</param>
        /// <param name="headDir">Куда смотрит макушка (вбок: персонаж лежит) — туда сносит буквы.</param>
        public void Tick(bool spawn, float alpha, Vector3 head, Vector3 headDir)
        {
            var dt = Time.unscaledDeltaTime;
            var c = config;
            if (spawn && c.Period > 0f)
            {
                timer -= dt;
                if (timer <= 0f)
                {
                    timer += c.Period;
                    if (timer < 0f)
                        timer = c.Period;
                    Spawn(head);
                }
            }
            else
            {
                // Первая буква — сразу, как только снова можно.
                timer = 0f;
            }

            var cam = Camera.main;
            var camRot = cam != null ? cam.transform.rotation : Quaternion.identity;
            var camRight = camRot * Vector3.right;
            var life = Mathf.Max(0.1f, c.Life);
            foreach (var l in letters)
            {
                if (!l.Alive)
                    continue;
                l.Age += dt;
                var t = l.Age / life;
                if (t >= 1f)
                {
                    l.Alive = false;
                    l.Go.SetActive(false);
                    continue;
                }

                // Подъём замедляется к концу, снос к голове — плавный.
                var rise = 1f - (1f - t) * (1f - t);
                var wave = Mathf.Sin((l.Age * c.SwayRate + l.Phase) * 2f * Mathf.PI);
                var pos = l.Origin + Vector3.up * (c.Rise * rise) + headDir * (c.Drift * t) + camRight * (c.Sway * wave * Mathf.Min(1f, t * 3f));
                var size = Mathf.Lerp(c.SizeFrom, c.SizeTo, Mathf.SmoothStep(0f, 1f, t));
                var tr = l.Go.transform;
                tr.SetPositionAndRotation(pos, camRot * Quaternion.Euler(0f, 0f, -c.Tilt * wave));
                // Появление — ещё и «выпрыгивает» из точки: масштаб от нуля.
                var pop = c.FadeIn > 0f ? Mathf.Clamp01(t / c.FadeIn) : 1f;
                var popScale = 1f + 0.25f * Mathf.Sin(pop * Mathf.PI);
                tr.localScale = Vector3.one * (size * Mathf.Min(1f, pop * 1.5f) * popScale);

                var fadeIn = c.FadeIn > 0f ? Mathf.Clamp01(t / c.FadeIn) : 1f;
                var fadeOut = c.FadeOut > 0f ? Mathf.Clamp01((1f - t) / c.FadeOut) : 1f;
                var a = c.Alpha * fadeIn * fadeOut * Mathf.Clamp01(alpha);
                l.Text.alpha = a;
            }
        }

        private void Spawn(Vector3 head)
        {
            Letter letter = null;
            foreach (var l in letters)
                if (!l.Alive)
                {
                    letter = l;
                    break;
                }

            if (letter == null)
            {
                var go = new GameObject("Z") { layer = Debris.Layer };
                go.transform.SetParent(transform, false);
                var text = go.AddComponent<TextMeshPro>();
                text.font = UiFonts.Main;
                text.text = "Z";
                text.fontSize = FontSize;
                text.fontStyle = FontStyles.Bold;
                text.alignment = TextAlignmentOptions.Center;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.rectTransform.sizeDelta = new Vector2(2f, 2f);
                text.color = Color.white;
                var r = text.GetComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                letter = new Letter { Go = go, Text = text };
                letters.Add(letter);
            }

            letter.Alive = true;
            letter.Age = 0f;
            // Покачивание чередуется: соседние буквы клонятся в разные стороны.
            letter.Phase = (count++ % 2) * 0.5f + Random.Range(-0.08f, 0.08f);
            letter.Origin = head;
            letter.Go.transform.localScale = Vector3.zero;
            letter.Go.SetActive(true);
        }

        /// <summary>Убрать все буквы сразу.</summary>
        public void Clear()
        {
            foreach (var l in letters)
            {
                l.Alive = false;
                l.Go.SetActive(false);
            }

            timer = 0f;
        }
    }
}
