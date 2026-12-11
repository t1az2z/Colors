using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    /// Мир из регионов (стриминг, шаг 2, Docs/WorldStreaming.html): игра грузит манифест <c>World/SliceCopies</c> — 9 копий
    /// VerticalSlice3 сеткой 3×3 (171 зона, больше 63, которые различает шейдер). Проверяется: мир собран без проблем,
    /// у зон слоты (<see cref="RevealSlots"/>), шейдер у игрока получает состояние своих зон; раскрытие зоны в дальней копии
    /// уводит камеру туда, и пока камера там, слоты переключаются на зоны у точки взгляда, кольцо зоны видно; потом зона
    /// открыта. Звук выключен, сохранение — во временной папке.
    /// Меню: ColorsAction → Debug → Run World Regions. Итог — <c>Logs/world_regions_result.txt</c>.
    /// </summary>
    public static class WorldRegionsPlaytest
    {
        private const string Level = "World/SliceCopies";
        private const string ResultFile = "world_regions_result.txt";

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static bool wasMuted;
        private static int failures;
        private static readonly StringBuilder report = new StringBuilder();

        private static string ResultPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", ResultFile));

        [MenuItem("ColorsAction/Debug/Run World Regions")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("World regions: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "WorldRegionsSave"))
            };
            var save = LaunchOptionsStore.NextRunOverride.SaveFolder;
            if (Directory.Exists(save))
                Directory.Delete(save, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, "RUNNING — WorldRegions, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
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
                    File.WriteAllText(ResultPath, "ABORTED — WorldRegions\n" + report);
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
            File.WriteAllText(ResultPath, $"DONE {verdict} — WorldRegions, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            Debug.Log($"WORLD REGIONS {verdict}\n" + report + $"result file: {ResultPath}");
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

        private static readonly int ZonesId = Shader.PropertyToID("_RevealZones");

        /// <summary>
        /// Столбцы зон в ±<paramref name="radius"/> м от точки: в шейдере под слотом столбца стоит состояние его зоны мира.
        /// Возвращает (проверено, расхождений).
        /// </summary>
        private static (int checkedCount, int wrong) CheckWindow(WorldRevealView view, VoxelLevel level, Vector3 at, int radius,
            Dictionary<Column, int> index, Dictionary<Column, int> slots)
        {
            var shader = Shader.GetGlobalVectorArray(ZonesId);
            int count = 0, wrong = 0;
            for (int dz = -radius; dz <= radius; dz += 3)
            for (int dx = -radius; dx <= radius; dx += 3)
            {
                var c = new Column(Mathf.FloorToInt(at.x) + dx, Mathf.FloorToInt(at.z) + dz);
                if (!index.TryGetValue(c, out var zone) || !slots.TryGetValue(c, out var slot) || slot <= 0)
                    continue;
                count++;
                var expected = view.RadiusOf(zone);
                var got = shader != null && slot < shader.Length ? shader[slot].z : float.NaN;
                if (Mathf.Abs(expected - got) > 0.01f && !(expected > 1000f && got > 1000f))
                {
                    if (wrong < 3)
                        report.AppendLine($"    column {c.X},{c.Z}: zone {level.Zones[zone - 1].Id} (#{zone}, slot {slot}) radius {expected:F1}, shader {got:F1}");
                    wrong++;
                }
            }

            return (count, wrong);
        }

        private static IEnumerator Sequence()
        {
            var watch = Stopwatch.StartNew();
            WorldRevealView view = null;
            while (watch.Elapsed.TotalSeconds < 60 && (view = Object.FindAnyObjectByType<WorldRevealView>()) == null)
                yield return 5;
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var rig = Object.FindAnyObjectByType<CameraRig>();
            Check(view != null && view.Reveal != null && player != null && bootstrap != null && rig != null,
                $"world built: reveal view {view != null}, reveal {view?.Reveal != null}, player {player != null}, " +
                $"bootstrap {bootstrap != null}, camera rig {rig != null}, level view {Object.FindAnyObjectByType<VoxelLevelView>()?.Level?.BlockCount}");
            if (view == null || view.Reveal == null || player == null || rig == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 30;

            var level = Object.FindAnyObjectByType<VoxelLevelView>()?.Level;
            Check(level != null, "voxel level view has the world");
            if (level == null)
                yield break;
            var slots = RevealSlots.Of(level);
            report.AppendLine($"  blocks {level.BlockCount}, zones {level.Zones.Count}, objects {level.Objects.Count}, " +
                              $"load {Time.realtimeSinceStartup:F1}s since start");
            Check(level.Zones.Count > RevealSlots.Max, $"world has more zones than the shader knows ({level.Zones.Count} > {RevealSlots.Max})");
            Check(!slots.Identity && slots.Problems.Count == 0, $"zones got shader slots without problems ({slots.Problems.Count})");
            Check(level.FindObject("c4/bonfire_1") != null, "ids are prefixed with the region (c4/bonfire_1)");
            Check(Vector3.Distance(player.transform.position, Vector3.zero) > 50f,
                $"player starts in the middle copy c4 ({player.transform.position})");

            var index = RevealTriggers.IndexByColumn(level);
            var bySlot = RevealSlots.ByColumn(level);
            var (n0, w0) = CheckWindow(view, level, player.transform.position, 30, index, bySlot);
            Check(n0 > 50 && w0 == 0, $"around the player the shader shows the state of each column's own zone ({n0} columns, {w0} wrong)");

            // Раскрыть зону в дальней копии c0: отлёт камеры туда, слоты — у точки взгляда.
            var reveal = view.Reveal;
            var far = -1;
            RevealZone farZone = null;
            for (int i = 0; i < level.Zones.Count; i++)
            {
                var z = level.Zones[i];
                if (z.Id.StartsWith("c0/") && z.Trigger != RevealZone.StartTrigger && !reveal.IsRevealed(i + 1) && level.FindObject(z.Trigger) != null)
                {
                    far = i + 1;
                    farZone = z;
                    break;
                }
            }

            Check(farZone != null, $"a closed zone in the far copy c0 ({farZone?.Id})");
            if (farZone == null)
                yield break;
            var origin = reveal.Origin(farZone);
            reveal.Fire(farZone.Trigger);
            var t0 = Time.realtimeSinceStartup;
            while (!RevealDirector.Playing && Time.realtimeSinceStartup - t0 < 5f)
                yield return 1;
            Check(RevealDirector.Playing, "the far reveal starts a camera fly-out");
            var farthest = 0f;
            int shotChecks = 0, shotWrong = 0;
            var ringSeen = false;
            var nearest = float.MaxValue;
            var builtThere = true;
            var lookedThere = false;
            var maxRing = -1f;
            var farSlot = slots.SlotOf(far);
            while (RevealDirector.Playing && Time.realtimeSinceStartup - t0 < 20f)
            {
                if (rig.ShotActive)
                {
                    var look = rig.ShotLook;
                    farthest = Mathf.Max(farthest, new Vector2(look.x - player.transform.position.x, look.z - player.transform.position.z).magnitude);
                    var (n, w) = CheckWindow(view, level, look, 24, index, bySlot);
                    shotChecks += n;
                    shotWrong += w;
                    var r = Shader.GetGlobalVectorArray(ZonesId)[farSlot].z;
                    if (origin.HasValue)
                        nearest = Mathf.Min(nearest, Vector2.Distance(new Vector2(look.x, look.z), new Vector2(origin.Value.X, origin.Value.Z)));
                    if (r < 1000f)
                        maxRing = Mathf.Max(maxRing, r);
                    // мир по кускам: когда камера над зоной, вид вокруг уже построен
                    var stream = WorldStreamView.Current;
                    if (stream != null && origin.HasValue &&
                        Vector2.Distance(new Vector2(look.x, look.z), new Vector2(origin.Value.X, origin.Value.Z)) < 16f)
                    {
                        lookedThere = true;
                        builtThere &= stream.Streamer.Ready(look.x, look.z, 32f, ChunkRing.Middle);
                    }
                    if (origin.HasValue && Vector2.Distance(new Vector2(look.x, look.z), new Vector2(origin.Value.X, origin.Value.Z)) < 32f && r > 0f && r < 1000f)
                        ringSeen = true;
                }

                yield return 2;
            }

            Check(farthest > 100f, $"the camera flew far from the player ({farthest:F0} m)");
            if (WorldStreamView.Current != null)
                Check(lookedThere && builtThere, $"chunks around the far zone are built while the camera looks at it (looked {lookedThere}, built {builtThere})");
            Check(shotChecks > 100 && shotWrong == 0, $"during the fly-out the shader shows the zones at the look point ({shotChecks} column checks, {shotWrong} wrong)");
            Check(ringSeen, $"the ring of {farZone.Id} grows in the shader slot {farSlot} while the camera is there " +
                            $"(look came within {nearest:F0} m of the origin {origin}, max ring radius {maxRing:F1})");
            var t1 = Time.realtimeSinceStartup;
            while (view.Animating && Time.realtimeSinceStartup - t1 < 10f)
                yield return 2;
            Check(reveal.IsRevealed(far) && view.RadiusOf(far) > 1000f, $"{farZone.Id} ends open");
            yield return 10;
            var (n2, w2) = CheckWindow(view, level, player.transform.position, 30, index, bySlot);
            Check(!rig.ShotActive && n2 > 50 && w2 == 0, $"back at the player the window is right again ({n2} columns, {w2} wrong)");

            yield return Run(player, level, bootstrap);
        }

        /// <summary>
        /// Стриминг (шаг 3): пробежка 8 м/с из середины копии c4 через стык в копию c5 и дальше — куски строятся впереди
        /// по кадрам, под игроком всё время есть полное кольцо, бюджет кадра держится.
        /// </summary>
        /// <summary>Верх ближайшего коллайдера под точкой (не игрок, не триггер); null — пусто.</summary>
        private static float? Ground(PlayerController player, float x, float z)
        {
            float? best = null;
            foreach (var h in Physics.RaycastAll(new Vector3(x, 40f, z), Vector3.down, 80f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(player.transform))
                    continue;
                if (best == null || h.point.y > best.Value)
                    best = h.point.y;
            }

            return best;
        }

        private static IEnumerator Run(PlayerController player, VoxelLevel level, GameBootstrap bootstrap)
        {
            var stream = WorldStreamView.Current;
            Check(stream != null, "world streams by chunks (WorldStreamView)");
            if (stream == null)
                yield break;
            var voxelView = Object.FindAnyObjectByType<VoxelLevelView>();
            var builder = Object.FindAnyObjectByType<LevelBuilder>();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var total = new HashSet<ChunkKey>();
            foreach (var c in level.Blocks.Keys)
                total.Add(ChunkKey.Of(c));
            report.AppendLine($"  chunks: {total.Count} in the world, built {stream.Streamer.BuiltChunks.Count}, mesh pieces {voxelView.MeshChunkCount}, " +
                              $"primes {stream.Primes}, jobs {stream.JobsDone}");
            Check(stream.Streamer.BuiltChunks.Count < total.Count, "not the whole world is built");
            ArtStreamLayer art = null;
            foreach (var layer in stream.Layers)
                art ??= layer as ArtStreamLayer;
            Check(art != null && art.PropAreas > 0 && art.ScatterAreas > 0 && art.Grass != null && art.Grass.Clumps > 0,
                $"props, scatter and grass are built by chunks (prop areas {art?.PropAreas}, scatter areas {art?.ScatterAreas}, " +
                $"grass clumps {art?.Grass?.Clumps}, with models {art?.WithArt.Count})");
            PropBlockStreamLayer blocks = null;
            foreach (var layer in stream.Layers)
                blocks ??= layer as PropBlockStreamLayer;
            var allProps = GameObject.Find("Props");
            Check(blocks != null && blocks.Colliders > 0 && blocks.Blocks + blocks.Colliders < blocks.TotalParts,
                $"grey prop blocks are built by chunks (visible {blocks?.Blocks}, colliders {blocks?.Colliders}, breakables {blocks?.Breakables} " +
                $"of {blocks?.TotalParts} parts; objects under Props {(allProps != null ? allProps.transform.childCount : 0)})");
            var sleepers = Object.FindAnyObjectByType<StreamSleepers>();
            Check(sleepers != null && sleepers.Sleeping > 0 && sleepers.Awake > 0,
                $"enemies outside the full ring sleep ({sleepers?.Sleeping} asleep, {sleepers?.Awake} awake)");

            var start = player.transform.position;
            var primes = stream.Primes;
            var notReady = 0;
            var frames = 0;
            var maxMs = 0f;
            var dist = 0f;
            const float speed = 8f;
            const float length = 170f;
            var watch = Stopwatch.StartNew();
            var last = watch.Elapsed.TotalSeconds;
            // последняя точка пробежки над землёй: конец пробежки может прийтись на пустоту между копиями среза
            var lastGround = start;
            while (dist < length && watch.Elapsed.TotalSeconds < 90)
            {
                var now = watch.Elapsed.TotalSeconds;
                dist += speed * (float)Math.Min(0.05, now - last);
                last = now;
                var x = start.x + dist;
                // высота земли — лучом по коллайдерам (полное кольцо), а не по данным: так проверяется и сам вид
                var ground = Ground(player, x, start.z);
                var y = ground ?? (player.transform.position.y - 0.05f);
                player.Teleport(new Vector3(x, y + 0.05f, start.z), 90f);
                if (ground.HasValue)
                    lastGround = new Vector3(x, ground.Value + 0.05f, start.z);
                if (session?.Vitals != null && !session.Vitals.Health.IsDead)
                    session.Vitals.Health.Restore();
                frames++;
                maxMs = Mathf.Max(maxMs, stream.LastFrameMs);
                if (!stream.Streamer.Ready(x, start.z, 24f, ChunkRing.Full))
                    notReady++;
                yield return 1;
            }

            Check(dist >= length, $"ran {dist:F0} m east across the seam c4 → c5 in {watch.Elapsed.TotalSeconds:F1}s ({frames} frames)");
            Check(stream.Primes == primes, $"no blocking builds on the run (primes {stream.Primes - primes})");
            Check(notReady == 0, $"full ring always ready within 24 m of the player ({notReady} frames not)");
            report.AppendLine($"  streaming frame: max {maxMs:F1} ms (budget {stream.Streamer.Config.BudgetMs} ms, one step can overrun), " +
                              $"whole run max {stream.MaxFrameMs:F1} ms, jobs {stream.JobsDone}, built {stream.Streamer.BuiltChunks.Count}, mesh pieces {voxelView.MeshChunkCount}");
            var behind = new ChunkKey(ChunkKey.Of(Mathf.FloorToInt(start.x), Mathf.FloorToInt(start.z)).X - 2, ChunkKey.Of(Mathf.FloorToInt(start.x), Mathf.FloorToInt(start.z)).Z);
            var t0 = watch.Elapsed.TotalSeconds;
            while (!stream.Idle && watch.Elapsed.TotalSeconds - t0 < 10)
                yield return 2;
            Check(stream.Idle, "the queue drains after the run");
            for (int i = stream.SlowSteps.Count - 1; i >= 0; i--)
                report.AppendLine($"    slow step {stream.SlowSteps.Keys[i]:F1} ms: {stream.SlowSteps.Values[i]}");
            if (art != null)
                report.AppendLine($"  after the run: prop areas {art.PropAreas}, scatter areas {art.ScatterAreas}, grass clumps {art.Grass?.Clumps}" +
                                  (blocks != null ? $", prop blocks {blocks.Blocks}, colliders {blocks.Colliders}, breakables {blocks.Breakables}" : ""));
            Check(stream.Streamer.Built(behind) == ChunkRing.None || !total.Contains(behind), $"chunks left far behind are unloaded ({behind}: {stream.Streamer.Built(behind)})");
            // стоит на земле: через секунду не провалился (на последней точке пробежки, где под ногами есть блоки)
            player.Teleport(lastGround, 90f);
            yield return 2;
            var p0 = player.transform.position;
            var here = ChunkKey.Of(Mathf.FloorToInt(p0.x), Mathf.FloorToInt(p0.z));
            var cellTop = builder.CellPosition(Mathf.FloorToInt(p0.x), Mathf.FloorToInt(p0.z));
            var hit = false; var rh = default(RaycastHit); foreach (var h in Physics.RaycastAll(p0 + Vector3.up * 5f, Vector3.down, 40f, ~0, QueryTriggerInteraction.Ignore)) if (!h.collider.transform.IsChildOf(player.transform) && (!hit || h.distance < rh.distance)) { hit = true; rh = h; }
            report.AppendLine($"  at the end: {p0}, chunk {here} built {stream.Streamer.Built(here)} view {voxelView.AreaRing(here)}, cell top y {cellTop.y:F1}, " +
                              $"ray down {(hit ? rh.collider.name + " y " + rh.point.y.ToString("F1") : "nothing")}");
            yield return 60;
            Check(player.transform.position.y > p0.y - 2f, $"the player stands on the streamed ground (y {p0.y:F1} → {player.transform.position.y:F1})");
        }
    }
}
