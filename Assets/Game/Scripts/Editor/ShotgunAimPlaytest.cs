using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон наклона дробовика к цели фиксации (<see cref="PlayerCombat"/> — PlayerCombat.Shotgun.cs): дробовик в
    /// руках, манекен ставится выше игрока (висит в воздухе) и ниже (на уступе под игроком, если найдётся), фиксация на
    /// нём, выстрел. Проверки: ствол наклонён к цели (угол сокета ≈ угол на цель), дуло модели смотрит на цель,
    /// залп попадает. Меню: ColorsAction → Debug → Run Shotgun Aim Playtest (fresh). Итог —
    /// <c>Logs/shotgun_aim_playtest_result.txt</c>, кадры — Temp/ShotgunAim_&lt;время&gt;.
    /// </summary>
    public static class ShotgunAimPlaytest
    {
        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilReal;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ShotgunAimPlaytest", "shotgun_aim_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Shotgun Aim Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Shotgun aim playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "shotgun" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ShotgunAimPlaytestSave"))
            };
            LastReport = "starting";
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Shotgun aim playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ShotgunAim_" + System.DateTime.Now.ToString("HHmmss")));
            routine = Sequence();
            waitUntil = 0;
            waitUntilReal = 0f;
            lastFrame = -1;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                {
                    result.Abort("play mode exited before the playtest finished");
                    LastReport = "aborted";
                }

                EditorApplication.update -= Tick;
                routine = null;
                return;
            }

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Time.realtimeSinceStartup < waitUntilReal)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                Check(false, "exception: " + e.Message, "no exception");
                more = false;
            }

            if (more && routine.Current is int frames)
                waitUntil = Time.frameCount + frames;
            if (more && routine.Current is float seconds)
                waitUntilReal = Time.realtimeSinceStartup + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"SHOTGUN AIM PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"SHOTGUN AIM PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        private static object GunHand(PlayerCombat combat)
        {
            var hands = (System.Array)typeof(PlayerCombat).GetField("hands", Private).GetValue(combat);
            foreach (var hand in hands)
            {
                var visual = (GameObject)hand.GetType().GetField("Visual").GetValue(hand);
                if (visual != null)
                    return hand;
            }

            return null;
        }

        private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name).GetValue(o);

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var combat = player != null ? player.GetComponent<PlayerCombat>() : null;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(input != null && player != null && combat != null && bootstrap != null, "scene has input, player, combat, bootstrap");
            if (combat == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            yield return 0.5f;
            if (session.Inventory.Active?.Id != "shotgun")
                session.Inventory.SetActive("shotgun");
            yield return 10;
            Check(session.Inventory.Active?.Id == "shotgun", $"shotgun in hands: {session.Inventory.Active?.Id}", "shotgun");

            // Враги не мешают: выключаем.
            foreach (var e in new List<EnemyController>(EnemyController.All))
                if (e != null)
                    e.gameObject.SetActive(false);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Game/Prefabs/TrainingDummy.prefab");
            Check(prefab != null, "training dummy prefab found");
            if (prefab == null)
                yield break;

            var lockOn = player.LockOn;
            var setTarget = typeof(PlayerLockOn).GetMethod("SetTarget", Private);
            var start = player.transform.position;

            // Выше: манекен висит в воздухе в 4 м впереди, на 2.5 м выше.
            var above = Case("above", input, player, combat, lockOn, setTarget, prefab, bootstrap, start, start + player.Forward * 4f + Vector3.up * 2.5f);
            while (above.MoveNext())
                yield return above.Current;

            // Ниже: игрок на уступе, манекен на земле под ним (ищем перепад ≥ 1 м).
            if (FindDrop(start, out var high, out var low))
            {
                player.Teleport(high, 0f);
                yield return 20;
                var below = Case("below", input, player, combat, lockOn, setTarget, prefab, bootstrap, high, low);
                while (below.MoveNext())
                    yield return below.Current;
            }
            else
            {
                // Нет уступа рядом — игрок в воздухе не устоит: манекен ниже уровня ног почти у самого края карты не ставим.
                report.AppendLine("  note: no ledge ≥ 1 m near the start — 'below' case skipped");
            }

            lockOn.Release();
            yield return 5;
        }

        private static IEnumerator Case(string name, GameInput input, PlayerController player, PlayerCombat combat, PlayerLockOn lockOn,
            MethodInfo setTarget, GameObject prefab, GameBootstrap bootstrap, Vector3 from, Vector3 at)
        {
            var go = Object.Instantiate(prefab, at, Quaternion.identity);
            go.name = "AimDummy_" + name;
            bootstrap.Inject(go);
            var dummy = go.GetComponent<TrainingDummy>();
            yield return 3;
            var to = dummy.HitPoint - player.transform.position;
            to.y = 0f;
            player.Teleport(player.transform.position, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            setTarget.Invoke(lockOn, new object[] { dummy });
            yield return 10;
            Check(lockOn.Active && lockOn.Target == dummy, $"[{name}] locked on the dummy", "lock-on target = dummy");

            var hand = GunHand(combat);
            Check(hand != null, $"[{name}] gun hand found");
            if (hand == null)
                yield break;
            var before = dummy.TotalDamage;
            input.ScriptPress(GameAction.Primary);
            // Кадр выстрела — с отдачей; меряем, когда отдача затухла, а ствол ещё на прицеле (~0.25 с).
            yield return 3;
            Shot($"{name}_shot", player, dummy.HitPoint);
            yield return 12;

            var socket = Field<Transform>(hand, "Socket");
            var visual = Field<GameObject>(hand, "Visual");
            var pitch = Field<float>(hand, "GunPitch");
            var target = dummy.HitPoint;
            var muzzle = visual.transform.TransformPoint(new Vector3(0f, 0.05f, 0.84f));
            var breech = visual.transform.TransformPoint(new Vector3(0f, 0.05f, 0f));
            var barrel = (muzzle - breech).normalized;
            var expected = Mathf.Atan2(target.y - socket.position.y, new Vector2(target.x - socket.position.x, target.z - socket.position.z).magnitude) * Mathf.Rad2Deg;
            var barrelPitch = Mathf.Asin(Mathf.Clamp(barrel.y, -1f, 1f)) * Mathf.Rad2Deg;
            var miss = Vector3.Angle(barrel, target - muzzle);
            Check(Mathf.Sign(pitch) == Mathf.Sign(expected) && Mathf.Abs(pitch - expected) < 8f,
                $"[{name}] aim pitch {pitch:F1}° toward the target ({expected:F1}°)", "within 8°");
            Check(Mathf.Abs(barrelPitch - expected) < 8f, $"[{name}] the model's barrel tilts {barrelPitch:F1}° (target {expected:F1}°)", "within 8°");
            Check(miss < 8f, $"[{name}] muzzle points at the target: {miss:F1}° off", "< 8°");
            var body = combat.AimBodyPitch;
            Check(Mathf.Abs(body) > 3f && Mathf.Sign(body) == -Mathf.Sign(expected),
                $"[{name}] the cube bends toward the target: {body:F1}° (minus — back, looks up)", "opposite sign to the aim pitch, > 3°");
            Shot($"{name}_aim", player, dummy.HitPoint);

            for (int f = 0; f < 60 && dummy.TotalDamage <= before; f++)
                yield return 1;
            Check(dummy.TotalDamage > before, $"[{name}] the volley hit the dummy: {dummy.TotalDamage - before:F0} damage", "> 0");

            // Залп ушёл; фиксация держит ствол на цели, пока он на прицеле.
            yield return 10;
            Shot($"{name}_after", player, dummy.HitPoint);
            lockOn.Release();
            Object.Destroy(go);
            yield return 30;
        }

        /// <summary>Ищет рядом со стартом уступ: верхняя клетка и земля под ним на 1–4 м ниже в 3–5 м по горизонтали.</summary>
        private static bool FindDrop(Vector3 start, out Vector3 high, out Vector3 low)
        {
            high = low = Vector3.zero;
            for (int r = 1; r <= 30; r++)
            for (int a = 0; a < 16; a++)
            {
                var dir = Quaternion.Euler(0f, a * 22.5f, 0f) * Vector3.forward;
                var top = start + dir * r;
                if (!Ground(top, out var topY))
                    continue;
                for (float d = 3f; d <= 5f; d += 1f)
                {
                    var p = top + dir * d;
                    if (!Ground(p, out var y) || topY - y < 1f || topY - y > 4f)
                        continue;
                    // Цель видна с уступа: между стволом и манекеном нет склона или стены.
                    if (Physics.Linecast(new Vector3(top.x, topY + 0.6f, top.z) + dir * 0.7f, new Vector3(p.x, y + 1.1f, p.z), ~0, QueryTriggerInteraction.Ignore))
                        continue;
                    high = new Vector3(top.x, topY + 0.05f, top.z);
                    low = new Vector3(p.x, y, p.z);
                    return true;
                }
            }

            return false;
        }

        private static bool Ground(Vector3 p, out float y)
        {
            y = 0f;
            if (!Physics.Raycast(new Vector3(p.x, p.y + 20f, p.z), Vector3.down, out var hit, 60f, ~0, QueryTriggerInteraction.Ignore))
                return false;
            if (hit.normal.y < 0.9f || hit.collider.GetComponentInParent<PlayerController>() != null)
                return false;
            y = hit.point.y;
            return true;
        }

        private static void Shot(string name, PlayerController player, Vector3 target)
        {
            Directory.CreateDirectory(shotDir);
            Render(name, Camera.main);
            // Сбоку крупно: игрок и цель в кадре.
            var go = new GameObject("ShotgunAimSideCamera");
            var side = go.AddComponent<Camera>();
            side.CopyFrom(Camera.main);
            var forward = target - player.transform.position;
            forward.y = 0f;
            forward.Normalize();
            var focus = player.transform.position + forward * 1.2f + Vector3.up * 0.7f;
            var across = Vector3.Cross(Vector3.up, forward);
            go.transform.position = focus + across * 4f + Vector3.up * 0.3f;
            go.transform.LookAt(focus);
            side.fieldOfView = 50f;
            Render(name + "_side", side);
            Object.DestroyImmediate(go);
        }

        private static void Render(string name, Camera camera)
        {
            if (camera == null)
                return;
            const int width = 1280, height = 720;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previousTarget = camera.targetTexture;
            camera.targetTexture = rt;
            camera.Render();
            camera.targetTexture = previousTarget;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
