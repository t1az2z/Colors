using System.Linq;
using ColorsAction.Audio;
using ColorsAction.Configs;
using ColorsAction.Feedback;
using ColorsAction.Settings;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Вибрация геймпада: Rumble.json, уровни настройки, смешивание импульсов, расстояние, кулдаун.</summary>
    public class RumbleTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        [Test]
        public void Config_EventsAreSoundIds_AndInRange()
        {
            var configs = Configs();
            var rumble = configs.Load<RumbleConfig>(RumbleConfig.Key);
            var audio = configs.Load<AudioConfig>(AudioConfig.Key);
            Assert.That(rumble.Enabled, Is.True);
            Assert.That(rumble.Events.Count, Is.GreaterThan(10));
            foreach (var id in new[] { "player.damage", "player.death", "player.roll", "player.land_heavy", "shield.parry", "boss.slam", "hit.sword.normal" })
                Assert.That(rumble.Events.ContainsKey(id), $"rumble for {id}");
            foreach (var pair in rumble.Events)
            {
                Assert.That(audio.Events.ContainsKey(pair.Key), $"{pair.Key} is a sound id in Audio.json");
                var e = pair.Value;
                Assert.That(e.Low, Is.InRange(0f, 1f), pair.Key);
                Assert.That(e.High, Is.InRange(0f, 1f), pair.Key);
                Assert.That(e.Duration, Is.InRange(0.01f, 3f), pair.Key);
                Assert.That(e.MaxDistance <= 0f || e.MaxDistance > e.MinDistance, pair.Key);
            }

            Assert.That(rumble.Levels.Weak, Is.LessThan(rumble.Levels.Medium));
            Assert.That(rumble.Levels.Medium, Is.LessThan(rumble.Levels.Strong));
            foreach (var id in new[] { "pickup.rise", "pickup.joy", "charge" })
                Assert.That(rumble.Holds.ContainsKey(id), $"hold {id}");
            foreach (var id in new[] { "sword.swing", "riposte.shove", "item.pickup_punch" })
                Assert.That(rumble.Events.ContainsKey(id), $"rumble for {id}");
            Assert.That(rumble.ChargeLead, Is.GreaterThan(0f));
        }

        [Test]
        public void Levels_ScaleStrength_OffIsSilent()
        {
            var config = Config();
            foreach (var level in new[] { VibrationLevel.Off, VibrationLevel.Weak, VibrationLevel.Medium, VibrationLevel.Strong })
            {
                var mixer = new RumbleMixer(config);
                var started = mixer.Trigger("hit", 0f, level, 0);
                mixer.Sample(0.01, out var low, out var high);
                Assert.That(started, Is.EqualTo(level != VibrationLevel.Off), level.ToString());
                Assert.That(low, Is.EqualTo(0.8f * RumbleMixer.LevelGain(config, level)).Within(1e-4f), level.ToString());
                Assert.That(high, Is.EqualTo(0.4f * RumbleMixer.LevelGain(config, level)).Within(1e-4f), level.ToString());
            }

            config.Enabled = false;
            Assert.That(RumbleMixer.LevelGain(config, VibrationLevel.Strong), Is.Zero);
        }

        [Test]
        public void Pulses_TakeMax_FadeAndEnd()
        {
            var mixer = new RumbleMixer(Config());
            mixer.Trigger("hit", 0f, VibrationLevel.Strong, 0);
            mixer.Trigger("fade", 0f, VibrationLevel.Strong, 0);
            mixer.Sample(0, out var low, out var high);
            Assert.That(low, Is.EqualTo(1f).Within(1e-4f), "max, not sum");
            Assert.That(high, Is.EqualTo(0.4f).Within(1e-4f));
            mixer.Sample(0.5, out low, out _);
            Assert.That(low, Is.EqualTo(0.8f).Within(1e-4f), "hit (0.8, no fade) is above the faded pulse (1 → 0.5)");
            mixer.Sample(0.75, out low, out _);
            Assert.That(low, Is.EqualTo(0.25f).Within(1e-4f), "hit ended, the faded pulse is at a quarter");
            mixer.Sample(1.0, out low, out high);
            Assert.That(low + high, Is.Zero);
            Assert.That(mixer.Active, Is.False);
        }

        [Test]
        public void Distance_Cooldown_AndPause()
        {
            var config = Config();
            Assert.That(RumbleMixer.DistanceGain(config.Events["fade"], 2f), Is.EqualTo(1f));
            Assert.That(RumbleMixer.DistanceGain(config.Events["fade"], 7f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(RumbleMixer.DistanceGain(config.Events["fade"], 12f), Is.Zero);
            Assert.That(RumbleMixer.DistanceGain(config.Events["hit"], 100f), Is.EqualTo(1f), "no max distance — everywhere");

            var mixer = new RumbleMixer(config);
            Assert.That(mixer.Trigger("fade", 20f, VibrationLevel.Strong, 0), Is.False, "too far");
            Assert.That(mixer.Trigger("missing", 0f, VibrationLevel.Strong, 0), Is.False);
            Assert.That(mixer.Trigger("hit", 0f, VibrationLevel.Strong, 0), Is.True);
            Assert.That(mixer.Trigger("hit", 0f, VibrationLevel.Strong, 0.05), Is.False, "cooldown");
            Assert.That(mixer.Trigger("hit", 0f, VibrationLevel.Strong, 0.2), Is.True);

            mixer.Preview(VibrationLevel.Weak, 0.2);
            mixer.ClearGameplay();
            mixer.Sample(0.21, out var low, out var high);
            Assert.That(low, Is.EqualTo(0.5f * 0.4f).Within(1e-4f), "pause keeps only the menu preview");
            Assert.That(high, Is.EqualTo(0.8f * 0.4f).Within(1e-4f));
        }

        [Test]
        public void Holds_LastOneSample_StrongClampsMotors()
        {
            var config = Config();
            config.Levels.Strong = 1.5f;
            config.Holds["charge"] = new RumbleEventConfig { Low = 0.8f, High = 0.3f };
            var mixer = new RumbleMixer(config);
            Assert.That(mixer.Hold("charge", 0.5f, VibrationLevel.Strong), Is.True);
            Assert.That(mixer.Hold("missing", 1f, VibrationLevel.Strong), Is.False);
            mixer.Sample(0, out var low, out var high);
            Assert.That(low, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(high, Is.EqualTo(0.225f).Within(1e-4f));
            mixer.Sample(0.02, out low, out high);
            Assert.That(low + high, Is.Zero, "not refreshed — silent");
            mixer.Hold("charge", 1f, VibrationLevel.Strong);
            mixer.Sample(0.04, out low, out _);
            Assert.That(low, Is.EqualTo(1f), "strong above 1 clamps at the motor limit");
            mixer.Trigger("hit", 0f, VibrationLevel.Strong, 0.04);
            mixer.Sample(0.05, out low, out _);
            Assert.That(low, Is.EqualTo(1f), "event 0.8 × 1.5 clamps too");
        }

        [Test]
        public void ChargeEnvelope_StartsBeforePeak_EndsAfterPerfectWindow()
        {
            Assert.That(RumbleMixer.ChargeEnvelope(0.5f, 1f, 0.15f, 0.25f), Is.Zero);
            Assert.That(RumbleMixer.ChargeEnvelope(0.75f, 1f, 0.15f, 0.25f), Is.Zero);
            Assert.That(RumbleMixer.ChargeEnvelope(0.875f, 1f, 0.15f, 0.25f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(RumbleMixer.ChargeEnvelope(1f, 1f, 0.15f, 0.25f), Is.EqualTo(1f));
            Assert.That(RumbleMixer.ChargeEnvelope(1.14f, 1f, 0.15f, 0.25f), Is.EqualTo(1f));
            Assert.That(RumbleMixer.ChargeEnvelope(1.2f, 1f, 0.15f, 0.25f), Is.Zero);
        }

        [Test]
        public void Settings_StepVibration_CyclesAndNormalizes()
        {
            Assert.That(new GameSettings().VibrationLevel, Is.EqualTo(VibrationLevel.Medium));
            Assert.That(GameSettings.StepVibration(VibrationLevel.Strong, 1), Is.EqualTo(VibrationLevel.Off));
            Assert.That(GameSettings.StepVibration(VibrationLevel.Off, -1), Is.EqualTo(VibrationLevel.Strong));
            Assert.That(GameSettings.StepVibration(VibrationLevel.Weak, 1), Is.EqualTo(VibrationLevel.Medium));
            Assert.That(new GameSettings { VibrationLevel = (VibrationLevel)9 }.Normalize().VibrationLevel, Is.EqualTo(VibrationLevel.Medium));
        }

        private static RumbleConfig Config()
        {
            var config = new RumbleConfig { Levels = new RumbleLevelsConfig { Weak = 0.4f, Medium = 0.7f, Strong = 1f } };
            config.Events["hit"] = new RumbleEventConfig { Low = 0.8f, High = 0.4f, Duration = 0.6f, Cooldown = 0.1f };
            config.Events["fade"] = new RumbleEventConfig { Low = 1f, High = 0.2f, Duration = 1f, Fade = 1f, MinDistance = 2f, MaxDistance = 12f };
            return config;
        }
    }
}
