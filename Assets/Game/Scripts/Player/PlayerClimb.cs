using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Лазание на кинжалах по дорожке выступов (<see cref="ClimbWall"/>): куб сам и быстро проходит путь
    /// <see cref="ClimbRules.Waypoints"/> — подходит к стене, рывками перебирается от выступа к выступу, поочерёдно втыкая
    /// кинжалы, и выходит на другом конце (встаёт на землю, перебирается на платформу, подтягивается и запрыгивает
    /// на уступ). С конца без опоры отпускает стену и падает. Пока лезет, ввод выключен (<see cref="PlayerController.Climbing"/>),
    /// оружие в руках спрятано, в руках — два кинжала. Параметры — Player.json <c>climb</c>.
    /// </summary>
    public sealed class PlayerClimb : MonoBehaviour
    {
        private struct Segment
        {
            public Vector3 From;
            public Vector3 To;
            public float Duration;

            /// <summary>Рывок между выступами (иначе — шаг к стене или со стены).</summary>
            public bool Climb;

            /// <summary>Подскок посередине шага, м (подтягивание на уступ, спрыгивание с него к стене).</summary>
            public float Hop;
        }

        private const string DaggerPrefab = "Items/Daggers";
        private const float DaggerY = 0.55f;
        private const float DaggerX = 0.27f;
        private const float DaggerZ = 0.22f;
        private const float DaggerReach = 0.45f;

        private readonly List<Segment> segments = new List<Segment>();
        private PlayerController controller;
        private PlayerCombat combat;
        private ClimbConfig config;
        private int index;
        private float time;
        private float yaw;
        private bool drop;
        private Vector3 dropVelocity;
        private int stabHand;
        private Transform[] daggers;

        /// <summary>Куб сейчас лезет.</summary>
        public bool Running { get; private set; }

        /// <summary>Лазание на этом игроке (создаётся при первом обращении).</summary>
        public static PlayerClimb Of(PlayerController player)
        {
            var climb = player.GetComponent<PlayerClimb>();
            return climb != null ? climb : player.gameObject.AddComponent<PlayerClimb>();
        }

        /// <summary>
        /// Начать лезть по дорожке <paramref name="path"/> с конца <paramref name="fromEnd"/> (false — с начала).
        /// <paramref name="daggerColor"/> — цвет кинжалов в руках. false — нельзя (уже лезет, нет пути).
        /// </summary>
        public bool Begin(ClimbPath path, bool fromEnd, Color daggerColor)
        {
            if (Running || path == null)
                return false;
            controller = GetComponent<PlayerController>();
            combat = GetComponent<PlayerCombat>();
            if (controller == null || controller.Config == null)
                return false;
            config = controller.Config.Climb ?? new ClimbConfig();

            var hug = controller.Config.BodyWidth * 0.5f + config.WallGap;
            var points = ClimbRules.Waypoints(path, fromEnd, hug);
            var first = path.Exit(fromEnd);
            var last = path.Exit(!fromEnd);
            // Точки на стене (висит куб): между стоянками концов; над уступом — тоже на стене.
            var hangFrom = first.CanEnter ? 1 : 0;
            var hangTo = points.Count - 1 - (last.CanEnter ? 1 : 0);
            segments.Clear();
            for (int i = 0; i + 1 < points.Count; i++)
            {
                var from = i == 0 ? transform.position : ToVector(points[i]);
                var to = ToVector(points[i + 1]);
                var climb = i >= hangFrom && i + 1 <= hangTo;
                var ledge = !climb && ((i == 0 && first.Kind == ClimbExitKind.Ledge) ||
                                       (i + 1 == points.Count - 1 && last.Kind == ClimbExitKind.Ledge));
                var distance = Vector3.Distance(from, to);
                segments.Add(new Segment
                {
                    From = from,
                    To = to,
                    Climb = climb,
                    Duration = distance / (climb ? config.Speed : config.StepSpeed),
                    Hop = ledge ? config.MantleHop : !climb && Mathf.Abs(to.y - from.y) > 0.3f ? config.MantleHop * 0.5f : 0f
                });
            }

            if (segments.Count == 0)
                return false;

            var n = ClimbRules.FaceDir(path.Route.Face);
            yaw = Mathf.Atan2(-n.X, -n.Z) * Mathf.Rad2Deg;
            drop = last.Kind == ClimbExitKind.Drop;
            dropVelocity = new Vector3(n.X, 0f, n.Z) * config.DropPush;

            controller.BeginClimb();
            combat?.SetHeldHidden(true);
            ShowDaggers(daggerColor);
            index = 0;
            time = 0f;
            stabHand = 0;
            Running = true;
            StartSegment();
            controller.ClimbPose(segments[0].From, yaw);
            return true;
        }

        private static Vector3 ToVector(ClimbPoint p) => new Vector3(p.X, p.Y, p.Z);

        private void Update()
        {
            if (!Running)
                return;
            // Погиб или перенесён (появление у костра) — лазание обрывается.
            if (controller == null || !controller.Climbing || controller.Frozen)
            {
                Finish(Vector3.zero, false);
                return;
            }

            time += Time.deltaTime;
            while (Running)
            {
                var seg = segments[index];
                var t = seg.Duration <= 0.0001f ? 1f : Mathf.Clamp01(time / seg.Duration);
                // Рывок: быстро в начале, мягко у выступа; шаг — плавно.
                var e = seg.Climb ? 1f - (1f - t) * (1f - t) : t * t * (3f - 2f * t);
                var p = Vector3.Lerp(seg.From, seg.To, e) + Vector3.up * (seg.Hop * 4f * t * (1f - t));
                controller.ClimbPose(p, yaw);
                PoseDaggers(seg, e, t);
                if (t < 1f)
                    break;
                time -= seg.Duration;
                index++;
                if (index >= segments.Count)
                {
                    Finish(drop ? dropVelocity : Vector3.zero, !drop);
                    break;
                }

                StartSegment();
            }
        }

        private void StartSegment()
        {
            var seg = segments[index];
            var deformer = controller.Deformer;
            if (seg.Climb)
            {
                // Рывок к следующему выступу: сжатие, как перед прыжком, и изгиб в сторону руки с кинжалом.
                stabHand ^= 1;
                if (deformer != null)
                {
                    deformer.SetSquash(config.StepSquash, 2f);
                    deformer.Impulse(0f, new Vector2(stabHand == 0 ? -0.8f : 0.8f, 0f));
                }
                GameAudio.PlayQuiet("player.step", 0.8f);
            }
            else if (seg.Hop > 0f)
            {
                deformer?.SetSquash(config.StepSquash * 1.5f, 3f);
                GameAudio.Play("player.jump");
            }
        }

        private void Finish(Vector3 velocity, bool landed)
        {
            Running = false;
            HideDaggers();
            combat?.SetHeldHidden(false);
            if (controller == null)
                return;
            controller.EndClimb(velocity);
            if (landed)
            {
                controller.Deformer?.SetSquash(-0.15f, -2f);
                GameAudio.Play("player.land");
            }
        }

        private void OnDisable()
        {
            if (Running)
                Finish(Vector3.zero, false);
        }

        // ------------------------------------------------------------------ кинжалы в руках

        private void ShowDaggers(Color color)
        {
            if (daggers == null)
            {
                daggers = new Transform[2];
                var prefab = Resources.Load<GameObject>(DaggerPrefab);
                for (int i = 0; i < 2; i++)
                {
                    GameObject go;
                    if (prefab != null)
                    {
                        go = Instantiate(prefab);
                        if (go.TryGetComponent<ItemVisual>(out var visual))
                        {
                            visual.SetColor(color, 0f);
                            visual.StripColliders();
                        }
                    }
                    else
                    {
                        // Без модели — тонкий клинок из куба.
                        go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        Destroy(go.GetComponent<Collider>());
                        go.transform.localScale = new Vector3(0.06f, 0.4f, 0.03f);
                        go.GetComponent<Renderer>().material.color = color;
                    }

                    go.name = i == 0 ? "ClimbDaggerLeft" : "ClimbDaggerRight";
                    foreach (var t in go.GetComponentsInChildren<Transform>(true))
                        t.gameObject.layer = gameObject.layer;
                    var holder = new GameObject(go.name + "Grip").transform;
                    holder.SetParent(controller.Body != null ? controller.Body : transform, false);
                    go.transform.SetParent(holder, false);
                    // Клинок модели смотрит вверх (+Y): кладём его вперёд, в стену.
                    go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    go.transform.localScale = prefab != null ? Vector3.one * 0.75f : go.transform.localScale;
                    daggers[i] = holder;
                }
            }

            foreach (var d in daggers)
                d.gameObject.SetActive(true);
            PoseDaggers(segments[0], 0f, 0f);
        }

        private void HideDaggers()
        {
            if (daggers == null)
                return;
            foreach (var d in daggers)
            {
                if (d != null)
                    d.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Поза кинжалов: на рывке одна рука выдёргивает кинжал и втыкает его на клетку дальше по ходу, другая держится
        /// за стену (в осях куба уезжает назад). На шагах к стене и со стены оба кинжала перед кубом.
        /// </summary>
        private void PoseDaggers(Segment seg, float eased, float t)
        {
            if (daggers == null)
                return;
            var body = controller.Body != null ? controller.Body : transform;
            var dir = body.InverseTransformDirection(seg.To - seg.From);
            dir.z = 0f;
            dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.up;
            for (int i = 0; i < 2; i++)
            {
                var side = i == 0 ? -1f : 1f;
                var pos = new Vector3(side * DaggerX, DaggerY, DaggerZ);
                if (seg.Climb)
                {
                    var stabbing = i == stabHand;
                    // Держащая рука: от «впереди» к «позади»; втыкающая — наоборот, с выдергиванием из стены посередине.
                    var along = stabbing ? Mathf.Lerp(-0.5f, 0.5f, eased) : Mathf.Lerp(0.5f, -0.5f, eased);
                    pos += dir * (along * DaggerReach);
                    if (stabbing)
                        pos.z -= 0.14f * Mathf.Sin(Mathf.PI * t);
                }
                else
                {
                    pos.z -= 0.1f;
                }

                daggers[i].localPosition = pos;
                daggers[i].localRotation = Quaternion.Euler(0f, 0f, side * -12f);
            }
        }
    }
}
