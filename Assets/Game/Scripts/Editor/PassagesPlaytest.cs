using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Проходы грейбокса мира (World/World) в игре: каждая преграда без нужного предмета закрыта, с ним — открывается.
    /// Цветные барьеры (группа целиком), переходы по точкам (лифт, кольца, плот — оба конца, у лифта обратный ход после
    /// первого), постаменты заглушек оружия (подбор, брусок в руке), ключ на арене элиты (подбор → дверь на ключ),
    /// костры (стоят на земле, не в блоке). Перед каждой проверкой инвентарь пуст, нужный предмет выдаётся.
    /// Звук выключен. Меню: ColorsAction → Debug → Run Passages. Итог — <c>Logs/passages_result.txt</c>.
    /// </summary>
    public static class PassagesPlaytest
    {
        private const string Level = "World/World";
        private const string ResultFile = "passages_result.txt";
        private static readonly string[] Placeholders = { "shuanggou", "stick", "censer" };

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static bool wasMuted;
        private static int failures;
        private static readonly StringBuilder report = new StringBuilder();

        private static string LogsDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        private static string ResultPath => Path.Combine(LogsDir, ResultFile);

        [MenuItem("ColorsAction/Debug/Run Passages")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Passages: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "PassagesSave"))
            };
            var save = LaunchOptionsStore.NextRunOverride.SaveFolder;
            if (Directory.Exists(save))
                Directory.Delete(save, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(LogsDir);
            File.WriteAllText(ResultPath, "RUNNING — Passages, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                report.Clear();
                failures = 0;
                routine = Flatten(Sequence());
                waitUntil = Time.frameCount + 10;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = wasMuted;
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                    File.WriteAllText(ResultPath, "ABORTED — Passages\n" + report);
                EditorApplication.update -= Tick;
                routine = null;
                return;
            }

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                report.AppendLine("EXCEPTION: " + e);
                failures++;
                more = false;
            }

            if (more && routine.Current is int frames)
                waitUntil = Time.frameCount + frames;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            var verdict = failures == 0 ? "PASS" : $"FAIL ({failures})";
            File.WriteAllText(ResultPath, $"DONE {verdict} — Passages, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            Debug.Log($"PASSAGES {verdict}\n" + report + $"result file: {ResultPath}");
            EditorApplication.ExitPlaymode();
        }

        private static IEnumerator Flatten(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                if (!top.MoveNext())
                {
                    stack.Pop();
                    continue;
                }

                if (top.Current is IEnumerator nested)
                    stack.Push(nested);
                else
                    yield return top.Current;
            }
        }

        private static void Check(bool ok, string what)
        {
            if (!ok)
                failures++;
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static PlayerController player;
        private static GameSession session;
        private static VoxelLevel level;

        /// <summary>Перенести игрока и дождаться полного кольца кусков вокруг (коллайдеры) и посадки.</summary>
        private static IEnumerator MoveTo(Vector3 at, float yaw = 0f)
        {
            var stream = WorldStreamView.Current;
            player.Teleport(at, yaw);
            var t0 = Time.realtimeSinceStartup;
            while (stream != null && !stream.Streamer.Ready(at.x, at.z, 24f, ChunkRing.Full) && Time.realtimeSinceStartup - t0 < 15f)
            {
                Heal();
                player.Teleport(at, yaw);
                yield return 2;
            }

            player.Teleport(at, yaw);
            yield return 15;
        }

        private static void Heal()
        {
            if (session?.Vitals != null && !session.Vitals.Health.IsDead)
                session.Vitals.Health.Restore();
        }

        private static void Inventory(params string[] items)
        {
            session.Inventory.Clear();
            foreach (var i in items)
                session.GiveItem(i, true);
        }

        /// <summary>Клетка рядом с (x, z) на высоте y, где можно встать (пол той же высоты, не занятая).</summary>
        private static Vector3? StandNear(int x, int y, int z, ICollection<Vector3Int> taken)
        {
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var c = new Int3(x + dx, y, z + dz);
                if (taken.Contains(new Vector3Int(c.X, c.Y, c.Z)) || level.IsSolid(c) || level.IsSolid(c.Above))
                    continue;
                var h = VoxelPlayLayout.StandHeight(level, c);
                if (Mathf.Abs(h - y) < 0.01f)
                    return new Vector3(c.X + 0.5f, h + 0.05f, c.Z + 0.5f);
            }

            return null;
        }

        private static IEnumerator Sequence()
        {
            var watch = Stopwatch.StartNew();
            VoxelLevelView view = null;
            while (watch.Elapsed.TotalSeconds < 120 &&
                   ((player = Object.FindAnyObjectByType<PlayerController>()) == null ||
                    (view = Object.FindAnyObjectByType<VoxelLevelView>()) == null || view.Level == null))
                yield return 5;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && view?.Level != null && bootstrap != null, $"world built in {watch.Elapsed.TotalSeconds:F1}s");
            if (player == null || view?.Level == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 60;
            level = view.Level;
            session = bootstrap.Resolver.Resolve<GameSession>();

            yield return Barriers();
            yield return Links();
            yield return RaftRides();
            yield return Pickups();
            yield return Bonfires();
        }

        /// <summary>Плоты у воды в пути (не мгновенно): середина пути — на уровне воды, доска под игроком, в конце — на берегу.</summary>
        private static IEnumerator RaftRides()
        {
            var water = Water.Active;
            Check(water != null, "water in the world");
            if (water == null)
                yield break;
            var surface = water.Layout.Surface;
            var rafts = Object.FindObjectsByType<PassageLink>(FindObjectsSortMode.None)
                .Where(l => l.Link.Action == "Raft" && l.IsA && Mathf.Max(l.Link.A.Y ?? 0f, l.Link.B.Y ?? 0f) - surface < 1.5f)
                .OrderBy(l => l.Link.Id).ToList();
            Check(rafts.Count == 2, $"rafts at the water: {rafts.Count} (river → church, cache 2)");
            foreach (var end in rafts)
            {
                Inventory(end.Link.RequiredItem);
                player.Teleport(end.transform.position + Vector3.up * 0.05f, 0f);
                yield return 30;
                var from = player.transform.position;
                var to = new Vector3(end.Link.B.X + 0.5f, end.Link.B.Y ?? 0f, end.Link.B.Z + 0.5f);
                end.Interact(from);
                float low = float.MaxValue, midHigh = float.MinValue;
                var deck = false;
                var watch = Stopwatch.StartNew();
                while (player.Frozen && watch.Elapsed.TotalSeconds < 30)
                {
                    var p = player.transform.position;
                    var k = Vector3.Distance(p, from) / Vector3.Distance(from, to);
                    low = Mathf.Min(low, p.y);
                    if (k > 0.2f && k < 0.8f)
                        midHigh = Mathf.Max(midHigh, p.y);
                    deck |= GameObject.Find("Raft") != null;
                    yield return 1;
                }

                yield return 30;
                var at = player.transform.position;
                Check(deck && low > surface && midHigh < surface + 0.3f && Vector3.Distance(at, to) < 0.6f && GameObject.Find("Raft") == null,
                    $"raft ride {end.Link.Id}: height on the way {low:F2}…{midHigh:F2} (water {surface:F2}), board {deck}, landed {at.x:F1},{at.y:F2},{at.z:F1}");
            }
        }

        private static IEnumerator Barriers()
        {
            var groups = ColorBarrier.All.Select(b => b.Group).Where(g => g != null).Distinct().ToList();
            Check(groups.Count > 0, $"barriers in the world: {ColorBarrier.All.Count} in {groups.Count} groups");
            var colorToItem = new Dictionary<string, string>
                { { "orange", "censer" }, { "yellow", "daggers" }, { "green", "shuanggou" }, { "red", "shotgun" }, { "blue", "sword" }, { "lilac", "stick" } };
            foreach (var g in groups)
            {
                var first = g[0];
                var name = $"barrier {first.Id} ×{g.Count} ({first.Color})";
                var cells = new HashSet<Vector3Int>(g.Select(b => Vector3Int.FloorToInt(b.transform.position + Vector3.up * 0.1f)));
                Vector3? stand = null;
                foreach (var b in g)
                {
                    var p = Vector3Int.FloorToInt(b.transform.position + Vector3.up * 0.1f);
                    stand ??= StandNear(p.x, p.y, p.z, cells);
                }

                if (stand == null)
                {
                    Check(false, name + ": no floor next to it");
                    continue;
                }

                Inventory();
                yield return MoveTo(stand.Value);
                var closedWithout = g.All(b => b.GetComponent<BoxCollider>() != null && b.GetComponent<BoxCollider>().enabled) &&
                                    !first.CanInteract(player.transform.position);
                if (!colorToItem.TryGetValue(first.Color ?? "", out var item))
                {
                    Check(false, name + ": unknown colour");
                    continue;
                }

                Inventory(item);
                yield return 2;
                var can = first.CanInteract(player.transform.position);
                if (can)
                    first.Interact(player.transform.position);
                yield return 50;
                var opened = g.All(b => b.IsOpen && !b.GetComponent<BoxCollider>().enabled);
                Check(closedWithout && can && opened, $"{name}: closed without {item} {closedWithout}, opens with it {can && opened}");
            }
        }

        private static IEnumerator Links()
        {
            var ends = Object.FindObjectsByType<PassageLink>(FindObjectsSortMode.None)
                .OrderBy(l => l.Link.Id).ThenBy(l => l.IsA ? 0 : 1).ToList();
            Check(ends.Count > 0, $"passage ends in the world: {ends.Count}");
            foreach (var end in ends)
            {
                var link = end.Link;
                var name = $"{link.Action} {link.Id} {(end.IsA ? "A→B" : "B→A")}";
                var from = end.transform.position + Vector3.up * 0.05f;
                var to = end.IsA ? new Vector3(link.B.X + 0.5f, link.B.Y ?? 0f, link.B.Z + 0.5f)
                    : new Vector3(link.A.X + 0.5f, link.A.Y ?? 0f, link.A.Z + 0.5f);
                Inventory();
                yield return MoveTo(from);
                var needs = !string.IsNullOrEmpty(link.RequiredItem);
                var closedWithout = !needs || !end.CanInteract(player.transform.position);
                if (needs)
                    Inventory(link.RequiredItem);
                yield return 2;
                if (!end.IsA && link.BackAfterFirstUse)
                {
                    // лифт снизу не вызвать, пока по нему не съехали сверху (ход A→B выше уже открыл его — забываем)
                    session.OpenedShortcuts.Remove(link.Id);
                    var lockedBefore = !end.CanInteract(player.transform.position);
                    session.OpenedShortcuts.Add(link.Id);
                    Check(lockedBefore, $"{name}: locked until first ride from A");
                }

                var travelled = end.TryTravelInstant(player);
                yield return MoveTo(to + Vector3.up * 0.05f, player.transform.eulerAngles.y);
                yield return 20;
                var p = player.transform.position;
                var arrived = travelled && Vector2.Distance(new Vector2(p.x, p.z), new Vector2(to.x, to.z)) < 1.5f && Mathf.Abs(p.y - to.y) < 0.6f;
                Check(closedWithout && arrived,
                    $"{name}: closed without {(needs ? link.RequiredItem : "—")} {closedWithout}, travelled {travelled}, player at {p.x:F1},{p.y:F2},{p.z:F1} (target {to.x:F1},{to.y:F2},{to.z:F1})");
            }
        }

        private static IEnumerator Pickups()
        {
            foreach (var id in Placeholders)
            {
                var pickup = Pickup.All.FirstOrDefault(p => p.ItemId == id);
                if (pickup == null)
                {
                    Check(false, $"pedestal {id}: not in the world");
                    continue;
                }

                Inventory();
                yield return MoveTo(pickup.transform.position + Vector3.right * 1.5f + Vector3.up * 0.05f);
                var took = pickup.TryTake();
                session.Inventory.SetActive(id);
                yield return 20;
                var model = player.GetComponentsInChildren<Transform>(true).Any(t => t.name == "PlaceholderWeapon" && t.gameObject.activeInHierarchy);
                Check(took && session.Inventory.HasWeapon(id) && model, $"pedestal {id}: picked {took}, on the wheel {session.Inventory.HasWeapon(id)}, model in hand {model}");
            }

            var key = Pickup.All.FirstOrDefault(p => p.KeyFor != null);
            if (key == null)
            {
                Check(false, "key on the elite arena: not in the world");
                yield break;
            }

            var door = Object.FindObjectsByType<KeyDoor>(FindObjectsSortMode.None).FirstOrDefault(d => d.Ids.Contains(key.KeyFor));
            Inventory();
            yield return MoveTo(key.transform.position + Vector3.right * 1.5f + Vector3.up * 0.05f);
            var region = WorldIds.Region(key.KeyFor);
            var keyTaken = key.TryTake();
            Check(keyTaken && session.HasKey(key.KeyFor) && door != null && door.CanInteract(door.transform.position),
                $"key for {key.KeyFor} at {key.transform.position}: picked {keyTaken}, door {(door != null ? door.Id : "none")} opens with it {door != null && door.CanInteract(door.transform.position)} (door in {region})");
        }

        private static IEnumerator Bonfires()
        {
            var bonfires = Object.FindObjectsByType<Bonfire>(FindObjectsSortMode.None).OrderBy(b => b.name).ToList();
            Check(bonfires.Count == 12, $"12 bonfires ({bonfires.Count})");
            foreach (var b in bonfires)
            {
                var p = b.transform.position;
                yield return MoveTo(p + new Vector3(2f, 0.05f, 0f));
                // пол под костром на его высоте, сам костёр не в блоке
                var ground = Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore) &&
                             hit.collider.GetComponentInParent<Bonfire>() == null
                    ? hit.point.y
                    : (float?)null;
                if (ground == null)
                {
                    foreach (var h in Physics.RaycastAll(p + Vector3.up * 2f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
                        if (h.collider.GetComponentInParent<Bonfire>() == null && (ground == null || h.point.y > ground))
                            ground = h.point.y;
                }

                var cell = new Int3(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y + 0.01f), Mathf.FloorToInt(p.z));
                var inside = level.IsSolid(cell);
                Check(ground.HasValue && Mathf.Abs(ground.Value - p.y) < 0.05f && !inside,
                    $"{b.name}: at y {p.y:F2}, ground {(ground.HasValue ? ground.Value.ToString("F2") : "none")}, inside a block {inside}");
            }
        }
    }
}
