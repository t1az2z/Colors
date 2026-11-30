using System;
using System.Collections.Generic;
using ColorsAction.Animation;
using ColorsAction.Audio;
using ColorsAction.Combat;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Звук: банк Audio.json, выбор вариантов, серия монет, громкость, лимит голосов, переход музыки, шаги.</summary>
    public class AudioTests
    {
        private static AudioConfig Load()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            return configs.Load<AudioConfig>(AudioConfig.Key);
        }

        [Test]
        public void AudioJson_Loads_WithEventsMusicAndAmbience()
        {
            var config = Load();
            Assert.That(config.Voices, Is.InRange(16, 32));
            Assert.That(config.Events.Count, Is.GreaterThanOrEqualTo(50));
            // Главное меню без музыки: только эмбиент меню (волны) и звук старта.
            Assert.That(config.Music.Menu, Is.Empty);
            Assert.That(config.Ambience["menu_waves"].Menu, Is.True);
            Assert.That(config.Ambience["menu_waves"].Driven, Is.False);
            Assert.That(config.Ambience["water"].Menu, Is.False);
            Assert.That(config.Events["ui.menu_start"].SurviveReload, Is.True);
            Assert.That(config.Music.Exploration, Is.Not.Empty);
            Assert.That(config.Ambience.Keys, Is.SupersetOf(new[] { "wind", "swamp", "water" }));
            Assert.That(config.Ambience["water"].Driven, Is.True);
            Assert.That(config.Events["item.coin"].Pick, Is.EqualTo(SoundPick.Series));
            Assert.That(config.Events["item.coin"].Clips.Length, Is.EqualTo(6));
            Assert.That(config.Events["player.damage"].Clips.Length, Is.EqualTo(3));
            Assert.That(config.Events["ui.menu_hover"].Category, Is.EqualTo(SoundCategory.Ui));
        }

        /// <summary>Каждый клип банка есть в паке, каждое событие из кода есть в банке.</summary>
        [Test]
        public void AudioJson_ClipsExistInPack_AndCodeEventsExist()
        {
            var config = Load();
            var root = System.IO.Path.GetFullPath(System.IO.Path.Combine(TestPaths.ConfigsRoot(), "..", "..", "Game", "Sounds"));
            var pack = new HashSet<string>();
            // Ключ клипа — путь в паке без P0/P1 и расширения (как SoundImportPostprocessor.KeyOf); манифест отстаёт от новых файлов.
            foreach (var file in System.IO.Directory.GetFiles(root, "*.*", System.IO.SearchOption.AllDirectories))
            {
                var ext = System.IO.Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".wav" && ext != ".ogg" && ext != ".mp3" && ext != ".aiff" && ext != ".aif")
                    continue;
                var key = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
                if (key.StartsWith("P0/") || key.StartsWith("P1/"))
                    key = key.Substring(3);
                pack.Add(key.Substring(0, key.Length - ext.Length));
            }

            foreach (var pair in config.Events)
            foreach (var clip in pair.Value.Clips)
                Assert.That(pack, Does.Contain(clip), $"событие {pair.Key}");
            foreach (var pair in config.Ambience)
                Assert.That(pack, Does.Contain(pair.Value.Clip), $"эмбиент {pair.Key}");
            if (!string.IsNullOrEmpty(config.Music.Menu))
                Assert.That(pack, Does.Contain(config.Music.Menu));
            Assert.That(pack, Does.Contain(config.Music.Exploration));
            Assert.That(pack, Does.Contain(config.Music.CombatLayer));
            Assert.That(config.Music.BossPhases.Length, Is.EqualTo(2));
            foreach (var boss in config.Music.BossPhases)
                Assert.That(pack, Does.Contain(boss));
            Assert.That(config.Events["sword.charge_hold"].Loop, Is.True);
            Assert.That(pack, Does.Contain(config.Music.PickupTheme));
            Assert.That(config.Music.CinematicFadeOut, Is.LessThan(config.Music.CinematicFadeIn));

            // Все строковые id GameAudio.Play("…") в коде Unity — в банке.
            var scripts = System.IO.Path.GetFullPath(System.IO.Path.Combine(TestPaths.ConfigsRoot(), "..", "..", "Game", "Scripts"));
            var pattern = new System.Text.RegularExpressions.Regex(@"GameAudio\.Play(?:Index)?\(""([a-z_.]+)""\s*[,)]");
            var found = 0;
            foreach (var file in System.IO.Directory.GetFiles(scripts, "*.cs", System.IO.SearchOption.AllDirectories))
            foreach (System.Text.RegularExpressions.Match m in pattern.Matches(System.IO.File.ReadAllText(file)))
            {
                found++;
                Assert.That(config.Events.ContainsKey(m.Groups[1].Value), Is.True, $"{System.IO.Path.GetFileName(file)}: {m.Groups[1].Value}");
            }

            Assert.That(found, Is.GreaterThan(40));
            foreach (var family in new[] { "sword", "shotgun" })
            foreach (var effect in new[] { "normal", "strong", "weak" })
                Assert.That(config.Events.ContainsKey($"hit.{family}.{effect}"), Is.True);
            foreach (var color in configsColorWheel())
                Assert.That(config.Events.ContainsKey("ui.wheel." + color), Is.True, color);
        }

        private static IEnumerable<string> configsColorWheel()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            return configs.Load<CombatConfig>(ConfigKeys.Combat).ColorWheel;
        }

        [Test]
        public void RandomPick_NeverRepeatsLast_AndCoversAll()
        {
            var seen = new HashSet<int>();
            var last = -1;
            for (int i = 0; i < 200; i++)
            {
                var r = (i * 0.618034) % 1.0;
                var pick = SoundPicker.Random(4, last, r);
                Assert.That(pick, Is.InRange(0, 3));
                Assert.That(pick, Is.Not.EqualTo(last));
                seen.Add(pick);
                last = pick;
            }

            Assert.That(seen.Count, Is.EqualTo(4));
            Assert.That(SoundPicker.Random(1, 0, 0.9), Is.EqualTo(0));
            Assert.That(SoundPicker.Random(3, -1, 0.9999), Is.EqualTo(2));
            Assert.That(SoundPicker.Index(3, 7), Is.EqualTo(2));
            Assert.That(SoundPicker.Index(3, -1), Is.EqualTo(0));
        }

        [Test]
        public void CoinSeries_RisesWraps_AndResetsAfterPause()
        {
            var coins = new CoinSeries(6, 1.2f);
            var t = 0.0;
            var notes = new List<int>();
            for (int i = 0; i < 8; i++, t += 0.1)
                notes.Add(coins.Next(t));
            Assert.That(notes, Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 0, 1 }));
            Assert.That(coins.Next(t + 0.5), Is.EqualTo(2), "пауза меньше сброса — серия продолжается");
            Assert.That(coins.Next(t + 2.0), Is.EqualTo(0), "после паузы — с первой ноты");
            Assert.That(coins.Next(t + 2.1), Is.EqualTo(1));
        }

        [Test]
        public void LoopDrift_StaysInRangeMovesAndIsOffByDefault()
        {
            Assert.That(AudioMix.Drift(3.0, 0.2f, 1f, 0f), Is.EqualTo(0f), "без колебаний");
            Assert.That(AudioMix.Drift(3.0, 0f, 1f, 0.2f), Is.EqualTo(0f), "скорость 0 — без колебаний");
            float min = 1f, max = -1f;
            for (var t = 0.0; t < 60.0; t += 0.05)
            {
                var v = AudioMix.Drift(t, 0.2f, 0.7f, 0.2f);
                min = Math.Min(min, v);
                max = Math.Max(max, v);
                Assert.That(Math.Abs(v), Is.LessThanOrEqualTo(0.2f + 1e-5f));
            }

            Assert.That(max - min, Is.GreaterThan(0.2f), "за минуту громкость заметно гуляет");
            Assert.That(AudioMix.Drift(5.0, 0.2f, 0f, 0.2f), Is.Not.EqualTo(AudioMix.Drift(5.0, 0.2f, 2f, 0.2f)), "разные костры — не в такт");
            Assert.That(new SoundEventConfig().PitchDrift, Is.EqualTo(0f), "по умолчанию лупы не гуляют");
        }

        [Test]
        public void VolumeMath_CategoryMuffleDistance()
        {
            Assert.That(AudioMix.CategoryVolume(SoundCategory.Music, 0.3f, 0.9f), Is.EqualTo(0.3f));
            Assert.That(AudioMix.CategoryVolume(SoundCategory.World, 0.3f, 0.9f), Is.EqualTo(0.9f));
            Assert.That(AudioMix.CategoryVolume(SoundCategory.Ui, 0.3f, 0.9f), Is.EqualTo(0.9f));
            Assert.That(AudioMix.Volume(0.5f, 0.8f, 1f, 1f), Is.EqualTo(0.4f).Within(1e-5));
            Assert.That(AudioMix.Volume(1f, 0f, 1f, 1f), Is.EqualTo(0f), "ползунок на нуле — тишина");
            Assert.That(AudioMix.Volume(2f, 1f, 1f, 1f), Is.EqualTo(1f), "не громче 1");

            Assert.That(AudioMix.DistanceGain(10f, 3f, 0f), Is.EqualTo(1f), "без затухания");
            Assert.That(AudioMix.DistanceGain(2f, 3f, 14f), Is.EqualTo(1f));
            Assert.That(AudioMix.DistanceGain(14f, 3f, 14f), Is.EqualTo(0f));
            var mid = AudioMix.DistanceGain(8.5f, 3f, 14f);
            Assert.That(mid, Is.EqualTo(0.5f).Within(1e-4));
            Assert.That(AudioMix.DistanceGain(5f, 3f, 14f), Is.GreaterThan(AudioMix.DistanceGain(10f, 3f, 14f)));

            // Глухой мир: громкость и высота плавно к значениям MuffleConfig.
            Assert.That(AudioMix.Muffled(0f, 0.4f), Is.EqualTo(1f));
            Assert.That(AudioMix.Muffled(1f, 0.4f), Is.EqualTo(0.4f).Within(1e-5));
            Assert.That(AudioMix.Muffled(0.5f, 0.9f), Is.EqualTo(0.95f).Within(1e-5));
            var m = 0f;
            m = AudioMix.Approach(m, 1f, 0.05f, 0.15f);
            Assert.That(m, Is.EqualTo(1f / 3f).Within(1e-4));
            m = AudioMix.Approach(m, 1f, 1f, 0.15f);
            Assert.That(m, Is.EqualTo(1f));

            Assert.That(AudioMix.Pitch(0.05f, 0.0), Is.EqualTo(0.95f).Within(1e-5));
            Assert.That(AudioMix.Pitch(0.05f, 1.0), Is.EqualTo(1.05f).Within(1e-5));
            Assert.That(AudioMix.Pitch(0f, 0.3, 0.93f), Is.EqualTo(0.93f).Within(1e-5));
        }

        [Test]
        public void CombatLayer_FastInSlowOut()
        {
            var config = Load().Music;
            Assert.That(config.CombatFadeIn, Is.EqualTo(0.75f));
            Assert.That(config.CombatFadeOut, Is.EqualTo(4f));
            var gain = 0f;
            for (int i = 0; i < 45; i++)
                gain = AudioMix.CombatGain(gain, true, 1f / 60f, config.CombatFadeIn, config.CombatFadeOut);
            Assert.That(gain, Is.EqualTo(1f), "за 0.75 с — полностью");
            gain = AudioMix.CombatGain(gain, false, 2f, config.CombatFadeIn, config.CombatFadeOut);
            Assert.That(gain, Is.EqualTo(0.5f).Within(1e-4), "после боя за 2 с из 4 — половина");
            gain = AudioMix.CombatGain(gain, false, 2f, config.CombatFadeIn, config.CombatFadeOut);
            Assert.That(gain, Is.EqualTo(0f));
        }

        [Test]
        public void VoiceAllocator_FreeThenInstancesThenPriority()
        {
            var voices = new List<VoiceSlot>
            {
                new VoiceSlot { Busy = true, Priority = 20, Started = 1, Event = "player.step" },
                new VoiceSlot { Busy = true, Priority = 20, Started = 2, Event = "player.step" },
                new VoiceSlot { Busy = false },
                new VoiceSlot { Busy = true, Priority = 90, Started = 0, Event = "player.damage" },
            };
            Assert.That(VoiceAllocator.Choose(voices, "shield.parry", 100, 0), Is.EqualTo(2), "свободный голос");
            Assert.That(VoiceAllocator.Choose(voices, "player.step", 20, 2), Is.EqualTo(0), "лимит копий — самая старая копия");

            voices[2] = new VoiceSlot { Busy = true, Priority = 50, Started = 3, Event = "shotgun.fire" };
            Assert.That(VoiceAllocator.Choose(voices, "shield.parry", 100, 0), Is.EqualTo(0), "низший приоритет, самый старый");
            Assert.That(VoiceAllocator.Choose(voices, "enemy.step", 10, 3), Is.EqualTo(-1), "ниже всех занятых — не играет");
            Assert.That(VoiceAllocator.Choose(voices, "player.step", 20, 0), Is.EqualTo(0), "равный приоритет вытесняет старый");
            Assert.That(VoiceAllocator.Choose(new List<VoiceSlot>(), "x", 50, 0), Is.EqualTo(-1));
        }

        [Test]
        public void MusicCrossfade_FadesBetweenThemes()
        {
            var music = new MusicCrossfade();
            music.Play("menu");
            var first = music.Started;
            Assert.That(first, Is.GreaterThanOrEqualTo(0));
            Assert.That(music.Track(first), Is.EqualTo("menu"));
            music.Tick(1f, 2f);
            Assert.That(music.Gain(first), Is.EqualTo(0.5f).Within(1e-5));
            music.Play("menu");
            Assert.That(music.Started, Is.EqualTo(-1), "та же тема — без перезапуска");

            music.Tick(2f, 2f);
            music.Play("explore");
            var second = music.Started;
            Assert.That(second, Is.EqualTo(1 - first));
            music.Tick(1f, 2f);
            Assert.That(music.Gain(first), Is.EqualTo(0.5f).Within(1e-5));
            Assert.That(music.Gain(second), Is.EqualTo(0.5f).Within(1e-5));
            Assert.That(music.Current, Is.EqualTo("explore"));

            // Вернулись в меню, пока тема меню ещё звучит: она возвращается без перезапуска.
            music.Play("menu");
            Assert.That(music.Started, Is.EqualTo(-1));
            music.Tick(2f, 2f);
            Assert.That(music.Gain(first), Is.EqualTo(1f));
            Assert.That(music.Gain(second), Is.EqualTo(0f));
            Assert.That(music.Track(second), Is.Null);
        }

        [Test]
        public void StepCycle_ReportsTwoFootfallsPerSway()
        {
            var steps = new StepCycle(new StepCycleConfig());
            var count = 0;
            var dt = 1f / 60f;
            var rate = steps.StepRate(2f, 2f, 4f);
            var frames = (int)(2f / rate / dt); // время двух шагов
            for (int i = 0; i < frames + 1; i++)
            {
                steps.Tick(dt, 2f, 2f, 4f, true);
                if (steps.Stepped)
                    count++;
            }

            Assert.That(count, Is.EqualTo(2));
            steps.Tick(dt, 0f, 2f, 4f, true);
            Assert.That(steps.Stepped, Is.False, "стоит — шагов нет");
        }

        [Test]
        public void Stamina_EmptySpend_RaisesEvent()
        {
            var stamina = new Stamina(new StaminaConfig { Max = 10f });
            var failed = 0;
            stamina.SpendFailed += () => failed++;
            Assert.That(stamina.TrySpend(10f), Is.True);
            Assert.That(stamina.TrySpend(1f), Is.False);
            Assert.That(failed, Is.EqualTo(1));
        }
    }
}
