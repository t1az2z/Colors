using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Съёмка эффектов для проверки глазами (через Unity CLI, окно может быть не в фокусе).
    /// <para><c>FxShowcase.Start("shotgun")</c> — Play Mode на арене из Game.json без меню, с этим оружием в руках и
    /// временной папкой сохранений (сохранение игрока не трогается). Потом в Play Mode —
    /// <c>FxShowcase.Shoot("roll", "Temp/Fx/roll")</c>: действие игрока и съёмка крупным планом
    /// (<see cref="AnimationCapture"/>), ждать <see cref="AnimationCapture.Done"/>.</para>
    /// Действия: "roll" (перекат вперёд), "jump" (прыжок на месте), "run" (бег вперёд), "attack" (основная атака),
    /// "charge" (держать атаку <paramref name="holdFrames"/> кадров), "fx:Имя" (эффект Resources/Fx перед игроком).
    /// </summary>
    public static class FxShowcase
    {
        private static int holdUntil = -1;

        public static string Start(string weapon)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "already playing";
            var options = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                SaveFolder = "Temp/FxShowcaseSave",
                Weapons = new List<StartWeapon>(),
            };
            if (!string.IsNullOrEmpty(weapon))
                options.Weapons.Add(new StartWeapon { Item = weapon });
            LaunchOptionsStore.NextRunOverride = options;
            EditorApplication.EnterPlaymode();
            return "entering play mode with " + (string.IsNullOrEmpty(weapon) ? "no weapon" : weapon);
        }

        /// <param name="action">Что сделать в первом кадре съёмки (см. описание класса).</param>
        /// <param name="folder">Папка кадров от корня проекта (лучше новая в Temp/).</param>
        public static string Shoot(string action, string folder, int frames = 24, int every = 2, float sideYaw = 60f, float dist = 4.2f,
            float pitch = 28f, int holdFrames = 40)
        {
            if (!EditorApplication.isPlaying)
                return "not playing";
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            if (input == null || player == null)
                return "no player/input";
            PlayModeStepper.Enable();
            input.ClearScripted();
            EditorApplication.update -= Release;
            var forward = player.Forward;
            switch (action)
            {
                case "roll":
                    input.ScriptedMove = Vector2.up;
                    input.ScriptPress(GameAction.Roll);
                    Hold(input, 3);
                    break;
                case "jump":
                    input.ScriptPress(GameAction.Jump);
                    break;
                case "run":
                    input.ScriptedMove = Vector2.up;
                    input.ScriptHold(GameAction.Run, true);
                    Hold(input, frames * every);
                    break;
                case "attack":
                    input.ScriptPress(GameAction.Primary);
                    break;
                case "charge":
                    input.ScriptHold(GameAction.Primary, true);
                    Hold(input, holdFrames);
                    break;
                default:
                    if (action.StartsWith("tp:"))
                    {
                        // tp:dx,dz — переставить игрока на смещение (клетки) от текущего места, лицом по +Z.
                        var parts = action.Substring(3).Split(',');
                        var at = player.transform.position + new Vector3(float.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), 0f,
                            float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
                        player.Teleport(at, 0f);
                    }
                    else if (action.StartsWith("fx:"))
                        ParticleFx.Play(action.Substring(3), player.transform.position + forward * 1.2f, Quaternion.LookRotation(forward),
                            Color.white);
                    else
                        return "unknown action " + action;
                    break;
            }

            if (dist <= 0f)
                return BeginMain(frames, every, folder);
            return AnimationCapture.Begin("player", frames, every, folder, sideYaw, dist, pitch);
        }

        // ------------------------------------------------------------------ съёмка игровой камерой

        private static int mainLeft, mainEvery, mainLast, mainIndex;
        private static string mainFolder;
        private static RenderTexture mainTexture;
        private static Texture2D mainReadback;

        /// <summary>Съёмка закончена (для <c>dist = 0</c> — игровой камерой).</summary>
        public static bool Done => mainLeft <= 0 && AnimationCapture.Done;

        /// <summary>Кадры игровой камерой (как видит игрок, с пост-эффектами) — <c>dist = 0</c> в <see cref="Shoot"/>.</summary>
        private static string BeginMain(int frames, int every, string folder)
        {
            mainLeft = Mathf.Max(1, frames);
            mainEvery = Mathf.Max(1, every);
            mainLast = Time.frameCount;
            mainIndex = 0;
            mainFolder = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), folder);
            if (System.IO.Directory.Exists(mainFolder))
                foreach (var f in System.IO.Directory.GetFiles(mainFolder, "*.png"))
                    System.IO.File.Delete(f);
            System.IO.Directory.CreateDirectory(mainFolder);
            if (mainTexture == null)
                mainTexture = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            if (mainReadback == null)
                mainReadback = new Texture2D(960, 540, TextureFormat.RGB24, false);
            EditorApplication.update -= MainTick;
            EditorApplication.update += MainTick;
            return "capturing main camera → " + mainFolder;
        }

        private static void MainTick()
        {
            var cam = Camera.main;
            if (!EditorApplication.isPlaying || cam == null)
            {
                mainLeft = 0;
                EditorApplication.update -= MainTick;
                return;
            }

            if (Time.frameCount - mainLast < mainEvery)
                return;
            mainLast = Time.frameCount;
            var previousTarget = cam.targetTexture;
            cam.targetTexture = mainTexture;
            cam.Render();
            cam.targetTexture = previousTarget;
            var previous = RenderTexture.active;
            RenderTexture.active = mainTexture;
            mainReadback.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
            mainReadback.Apply();
            RenderTexture.active = previous;
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(mainFolder, $"frame_{mainIndex:000}.png"), mainReadback.EncodeToPNG());
            mainIndex++;
            if (--mainLeft <= 0)
                EditorApplication.update -= MainTick;
        }

        /// <summary>Отпустить скриптовый ввод через <paramref name="frames"/> кадров.</summary>
        private static void Hold(GameInput input, int frames)
        {
            holdUntil = Time.frameCount + frames;
            heldInput = input;
            EditorApplication.update += Release;
        }

        private static GameInput heldInput;

        private static void Release()
        {
            if (EditorApplication.isPlaying && Time.frameCount < holdUntil)
                return;
            EditorApplication.update -= Release;
            if (heldInput != null)
                heldInput.ClearScripted();
            heldInput = null;
        }
    }
}
