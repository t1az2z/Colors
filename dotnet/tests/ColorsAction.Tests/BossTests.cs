using System;
using System.Collections.Generic;
using System.Linq;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Level;
using ColorsAction.Save;
using GameCore.Config;
using GameCore.Events;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Босс «Chroma A» (GDD, раздел 11): пробуждение, три атаки и пауза после каждой, руки со своим здоровьем, стан,
    /// превращение в ромб, залп лучей и отражение, падение ромба, смерть; объект карты, костёр перед боссом, сохранение.
    /// </summary>
    public class BossTests
    {
        private const float Dt = 0.02f;
        private static readonly NewtonsoftConfigSerializer Serializer = new NewtonsoftConfigSerializer();

        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static BossConfig Golem() => Configs().LoadTable<BossConfig>(BossConfig.Key).Get("golem");

        private static BossBrain Brain(BossConfig config = null, int seed = 3) =>
            new BossBrain(config ?? Golem(), seed, new PoiseConfig());

        /// <summary>Тикать, пока условие не выполнится (или не кончится время).</summary>
        private static void RunUntil(BossBrain brain, Func<bool> done, float distance = 2f, float limit = 30f, bool available = true)
        {
            for (float t = 0f; t < limit; t += Dt)
            {
                if (done())
                    return;
                brain.Tick(Dt, distance, available);
            }

            Assert.That(done(), Is.True, $"condition not reached in {limit} s, state {brain.State}");
        }

        private static void WakeAndRest(BossBrain brain, float distance = 2f)
        {
            brain.Tick(Dt, Math.Min(distance, brain.Config.WakeRadius - 0.1f));
            Assert.That(brain.State, Is.EqualTo(BossState.Waking));
            RunUntil(brain, () => brain.State == BossState.Rest, distance);
        }

        // ------------------------------------------------------------------ конфиг

        [Test]
        public void Config_Loads_GolemFromBossesJson()
        {
            var c = Golem();
            Assert.That(c, Is.Not.Null);
            Assert.That(c.Name, Is.EqualTo("boss.golem.name"));
            // Размеры и числа атак — тюнинг из Bosses.json, тест проверяет только, что они прочитались.
            Assert.That(c.BodySize, Is.GreaterThan(c.HandSize));
            Assert.That(c.HandSize, Is.GreaterThan(0f));
            Assert.That(c.HandColor, Is.EqualTo("orange"));
            Assert.That(c.CrystalColor, Is.EqualTo("green"));
            // Руки — по четверти общего здоровья.
            Assert.That(c.HandHealth, Is.EqualTo(c.MaxHealth * 0.25f).Within(1e-3));
            Assert.That(c.BodyHealth + 2f * c.HandHealth, Is.EqualTo(c.MaxHealth).Within(1e-3));
            Assert.That(c.Slam.Steps, Is.GreaterThan(1));
            Assert.That(c.Punch.Steps, Is.GreaterThan(0));
            Assert.That(c.Jump.MinDistance, Is.GreaterThan(0f).And.LessThan(c.Jump.MaxDistance));
            Assert.That(c.Crystal.Volley, Is.GreaterThan(0));
            Assert.That(c.RestMin, Is.GreaterThan(0f));
            Assert.That(c.RestMax, Is.GreaterThanOrEqualTo(c.RestMin));
            // Окно парирования кулака закрывается до удара — урон не ждёт парирования.
            Assert.That(c.Punch.ParryTo, Is.LessThanOrEqualTo(c.Punch.Strike));
            var drop = new ItemDatabase(Configs()).Get(c.Drop);
            Assert.That(drop, Is.Not.Null, "drop item is in Items.json");
            Assert.That(drop.Kind, Is.EqualTo(ItemKind.Resource));
        }

        // ------------------------------------------------------------------ пробуждение

        [Test]
        public void Dormant_WakesOnlyWhenPlayerComesClose()
        {
            var brain = Brain();
            brain.Tick(Dt, 20f);
            Assert.That(brain.State, Is.EqualTo(BossState.Dormant));
            Assert.That(brain.Fighting, Is.False);
            brain.Tick(Dt, brain.Config.WakeRadius - 0.1f, playerAvailable: false);
            Assert.That(brain.State, Is.EqualTo(BossState.Dormant), "dead player does not wake it");
            brain.Tick(Dt, brain.Config.WakeRadius - 0.1f);
            Assert.That(brain.State, Is.EqualTo(BossState.Waking));
            Assert.That(brain.Fighting, Is.True);
            Assert.That(brain.Vulnerable, Is.True, "rising boss can already be hit");
            Assert.That(brain.HitHand(0, 10f, 1000f), Is.EqualTo(10f));
            Assert.That(brain.State, Is.EqualTo(BossState.Waking), "hits do not stun it out of the rise");
        }

        [Test]
        public void HitOnDormantBoss_WakesItWithoutDamage()
        {
            var brain = Brain();
            Assert.That(brain.HitHand(0, 50f, 25f), Is.EqualTo(0f));
            Assert.That(brain.State, Is.EqualTo(BossState.Waking));
            Assert.That(brain.HealthFraction, Is.EqualTo(1f));
        }

        // ------------------------------------------------------------------ атаки

        [Test]
        public void FarPlayer_GetsJumpAttack_Unblockable()
        {
            var brain = Brain();
            WakeAndRest(brain, 9f);
            var impacts = new List<BossAttack>();
            var takeoffs = 0;
            brain.Impact += (a, h, s) => impacts.Add(a);
            brain.JumpTakeoff += () => takeoffs++;
            RunUntil(brain, () => brain.State == BossState.JumpCrouch, 9f);
            Assert.That(brain.UnblockableTelegraph, Is.True);
            RunUntil(brain, () => brain.State == BossState.JumpLand, 9f);
            Assert.That(takeoffs, Is.EqualTo(1));
            Assert.That(impacts, Is.EqualTo(new[] { BossAttack.Jump }));
            var count = brain.Config.Jump.Count;
            Assert.That(count, Is.EqualTo(3), "three jumps in a row");
            Assert.That(brain.UnblockableTelegraph, Is.True, "sign stays between the jumps of the series");
            RunUntil(brain, () => brain.State == BossState.Rest, 9f);
            Assert.That(takeoffs, Is.EqualTo(count));
            Assert.That(impacts, Has.Count.EqualTo(count).And.All.EqualTo(BossAttack.Jump));
            Assert.That(brain.StateDuration, Is.InRange(brain.Config.RestMin, brain.Config.RestMax), "pause after every attack");
        }

        [Test]
        public void SlamCombo_AllStepsAlternatingHands_TelegraphWholeCombo_ThenRest()
        {
            var config = Golem();
            config.PunchWeight = 0f;
            var brain = Brain(config);
            WakeAndRest(brain);
            var hands = new List<int>();
            var telegraphAlways = true;
            brain.Impact += (a, h, s) => { Assert.That(a, Is.EqualTo(BossAttack.Slam)); hands.Add(h); };
            RunUntil(brain, () => brain.State == BossState.Slam);
            RunUntil(brain, () =>
            {
                if (brain.State == BossState.Slam)
                    telegraphAlways &= brain.UnblockableTelegraph;
                return brain.State == BossState.Rest;
            });
            Assert.That(hands, Is.EqualTo(Enumerable.Range(0, config.Slam.Steps).Select(i => i % 2).ToArray()));
            Assert.That(telegraphAlways, Is.True);
            Assert.That(brain.StateDuration, Is.InRange(config.RestMin, config.RestMax));
            Assert.That(brain.InParryWindow(1f), Is.False, "slams cannot be parried");
        }

        [Test]
        public void Rest_DoesNotTurnToPlayer()
        {
            var brain = Brain();
            WakeAndRest(brain);
            for (int i = 0; i < 20 && brain.State == BossState.Rest; i++)
            {
                var intent = brain.Tick(Dt, 2f);
                if (brain.State != BossState.Rest)
                    break;
                Assert.That(intent.FacePlayer, Is.False, "the boss stands still between attacks");
                Assert.That(intent.MoveSpeed, Is.EqualTo(0f));
            }
        }

        [Test]
        public void SlamWindup_WalksTowardPlayer()
        {
            var config = Golem();
            config.PunchWeight = 0f;
            var brain = Brain(config);
            WakeAndRest(brain, 5f);
            RunUntil(brain, () => brain.State == BossState.Slam && brain.StepPhase == BossStepPhase.Windup, 5f);
            var intent = brain.Tick(Dt, 5f);
            Assert.That(intent.MoveSpeed, Is.GreaterThan(0f));
            Assert.That(intent.FacePlayer, Is.True);
        }

        [Test]
        public void PunchCombo_ThreeHits_LeftRightLeft()
        {
            var config = Golem();
            config.SlamWeight = 0f;
            var brain = Brain(config);
            WakeAndRest(brain);
            var hands = new List<int>();
            brain.Impact += (a, h, s) => { Assert.That(a, Is.EqualTo(BossAttack.Punch)); hands.Add(h); };
            RunUntil(brain, () => brain.State == BossState.Punch);
            Assert.That(brain.UnblockableTelegraph, Is.False);
            RunUntil(brain, () => brain.State == BossState.Rest);
            Assert.That(hands, Is.EqualTo(new[] { 0, 1, 0 }));
        }

        [Test]
        public void PunchFromMidRange_ApproachesFirst()
        {
            var config = Golem();
            config.SlamWeight = 0f;
            var brain = Brain(config);
            WakeAndRest(brain, 5f);
            RunUntil(brain, () => brain.State == BossState.Approach, 5f);
            var intent = brain.Tick(Dt, 5f);
            Assert.That(intent.MoveSpeed, Is.EqualTo(config.MoveSpeed).Within(1e-4));
            brain.Tick(Dt, 2f);
            Assert.That(brain.State, Is.EqualTo(BossState.Punch));
        }

        [Test]
        public void ParriedPunch_NoImpact_ComboContinues_FullPoiseStuns()
        {
            var config = Golem();
            config.SlamWeight = 0f;
            config.Poise = 250f; // 3 парирования по 100 — стан на третьем
            var brain = Brain(config);
            WakeAndRest(brain);
            var impacts = 0;
            var broken = 0;
            brain.Impact += (a, h, s) => impacts++;
            brain.PoiseBroken += () => broken++;
            RunUntil(brain, () => brain.State == BossState.Punch);
            for (int i = 0; i < 3; i++)
            {
                RunUntil(brain, () => brain.InParryWindow());
                Assert.That(brain.Parry(), Is.True);
                if (i < 2)
                {
                    Assert.That(brain.StepPhase, Is.EqualTo(BossStepPhase.Deflected));
                    RunUntil(brain, () => brain.StepPhase == BossStepPhase.Windup && brain.StepIndex == i + 1);
                }
            }

            Assert.That(impacts, Is.EqualTo(0), "parried punches deal no damage");
            Assert.That(brain.State, Is.EqualTo(BossState.Stunned));
            Assert.That(broken, Is.EqualTo(1));
            Assert.That(brain.HandDamageMultiplier, Is.EqualTo(config.StunDamageMultiplier).Within(1e-4));
            Assert.That(brain.BodyDamageMultiplier, Is.GreaterThan(config.BodyArmor), "stunned body takes more damage");
            RunUntil(brain, () => brain.State != BossState.Stunned);
            Assert.That(brain.Poise.Current, Is.EqualTo(0f));
        }

        // ------------------------------------------------------------------ здоровье

        [Test]
        public void Body_AlmostImmuneInPhase1_AndHasFloor()
        {
            var config = Golem();
            config.Phase1BodyDamage = 0f; // старый режим: броня множителем
            var brain = Brain(config);
            WakeAndRest(brain);
            Assert.That(brain.BodyDamageMultiplier, Is.EqualTo(brain.Config.BodyArmor).Within(1e-4));
            for (int i = 0; i < 1000; i++)
                brain.HitBody(50f, 0f);
            Assert.That(brain.BodyHealth, Is.EqualTo(brain.Config.BodyHealth * brain.Config.Phase1BodyFloor).Within(1e-2));
            Assert.That(brain.Phase, Is.EqualTo(1));
        }

        [Test]
        public void Body_Phase1_TakesFixedDamagePerHit()
        {
            var brain = Brain();
            WakeAndRest(brain);
            Assert.That(brain.Config.Phase1BodyDamage, Is.EqualTo(1f));
            var before = brain.BodyHealth;
            Assert.That(brain.HitBody(500f, 0f), Is.EqualTo(1f).Within(1e-4));
            Assert.That(brain.HitBody(3f, 0f), Is.EqualTo(1f).Within(1e-4));
            Assert.That(brain.BodyHealth, Is.EqualTo(before - 2f).Within(1e-4));
        }

        [Test]
        public void Phase2_StartsAtHalfHealth_EvenWithHandsAlive()
        {
            var brain = Brain();
            WakeAndRest(brain);
            Assert.That(brain.Config.Phase2At, Is.EqualTo(0.5f).Within(1e-4));
            var broken = new List<int>();
            var phases = new List<int>();
            brain.HandBroken += h => broken.Add(h);
            brain.PhaseChanged += p => phases.Add(p);
            // Обе руки ранены почти до конца, но целы: суммарно здоровье опускается до половины.
            // Тело по 1 за удар, руки ранены, но целы: суммарно здоровье опускается до половины.
            for (int i = 0; i < 30; i++)
                brain.HitBody(100f, 0f);
            var hand = brain.Config.HandHealth;
            brain.HitHand(0, hand - 10f, 0f);
            Assert.That(brain.Phase, Is.EqualTo(1));
            var toHalf = brain.Health - brain.MaxHealth * 0.5f;
            Assert.That(toHalf, Is.LessThan(hand - 1f), "second hand survives the hit");
            brain.HitHand(1, toHalf + 0.5f, 0f);
            Assert.That(brain.HandsAlive, Is.EqualTo(0), "remaining hands crumble with the shell");
            Assert.That(broken, Is.EquivalentTo(new[] { 0, 1 }));
            Assert.That(phases, Is.EqualTo(new[] { 2 }));
            Assert.That(brain.State, Is.EqualTo(BossState.Transform));
            Assert.That(brain.HealthFraction, Is.EqualTo(0.5f).Within(0.01f), "bar does not jump: hand leftovers go to the crystal");
        }

        [Test]
        public void HandHits_LowerTotalBar_BrokenHandLeavesOneHandAttacks()
        {
            var config = Golem();
            config.PunchWeight = 0f;
            var brain = Brain(config);
            WakeAndRest(brain);
            var before = brain.Health;
            Assert.That(brain.HitHand(0, 10f, 0f), Is.EqualTo(10f));
            Assert.That(brain.Health, Is.EqualTo(before - 10f).Within(1e-3), "one bar for the whole fight");
            var broken = new List<int>();
            brain.HandBroken += h => broken.Add(h);
            brain.HitHand(0, 10000f, 0f);
            Assert.That(broken, Is.EqualTo(new[] { 0 }));
            Assert.That(brain.HandAlive(0), Is.False);
            Assert.That(brain.State, Is.EqualTo(BossState.HandBreak));
            Assert.That(brain.HealthFraction, Is.EqualTo(0.75f).Within(1e-3));
            var hands = new List<int>();
            brain.Impact += (a, h, s) => hands.Add(h);
            RunUntil(brain, () => brain.State == BossState.Slam);
            RunUntil(brain, () => brain.State == BossState.Rest);
            Assert.That(hands, Has.Count.EqualTo(config.Slam.Steps));
            Assert.That(hands.All(h => h == 1), Is.True, "only the right hand is left");
        }

        [Test]
        public void BothHandsBroken_TransformIntoCrystal_Phase2()
        {
            var brain = Brain();
            WakeAndRest(brain);
            var phases = new List<int>();
            brain.PhaseChanged += p => phases.Add(p);
            brain.HitHand(0, 10000f, 0f);
            RunUntil(brain, () => brain.State != BossState.HandBreak);
            brain.HitHand(1, 10000f, 0f);
            RunUntil(brain, () => brain.State == BossState.Transform);
            Assert.That(phases, Is.EqualTo(new[] { 2 }));
            Assert.That(brain.Phase, Is.EqualTo(2));
            Assert.That(brain.Vulnerable, Is.False);
            Assert.That(brain.HealthFraction, Is.EqualTo(0.5f).Within(1e-3), "phase 2 has the body pool left");
            RunUntil(brain, () => brain.State == BossState.CrystalWindow);
            Assert.That(brain.CrystalAirborne, Is.True, "sword from the ground cannot reach it");
            Assert.That(brain.SpinSpeed, Is.EqualTo(brain.Config.Crystal.SlowSpin).Within(1e-3));
        }

        private static BossBrain Phase2(BossConfig config = null)
        {
            var brain = Brain(config);
            WakeAndRest(brain);
            brain.HitHand(0, 10000f, 0f);
            RunUntil(brain, () => brain.State != BossState.HandBreak);
            brain.HitHand(1, 10000f, 0f);
            RunUntil(brain, () => brain.State == BossState.CrystalWindow);
            return brain;
        }

        [Test]
        public void Crystal_Cycle_WindowSpinUpFullVolleySpinDown()
        {
            var config = Golem();
            config.Crystal.Spiral.Weight = 0f; // только залп: спираль проверяют свои тесты
            var brain = Phase2(config);
            var beams = new List<int>();
            brain.BeamFired += i => beams.Add(i);
            RunUntil(brain, () => brain.State == BossState.CrystalSpinUp);
            RunUntil(brain, () => brain.State == BossState.CrystalVolley);
            Assert.That(brain.SpinSpeed, Is.EqualTo(brain.Config.Crystal.FastSpin).Within(1e-3));
            RunUntil(brain, () => brain.State == BossState.CrystalSpinDown);
            Assert.That(beams, Is.EqualTo(Enumerable.Range(0, config.Crystal.Volley).ToArray()));
            RunUntil(brain, () => brain.State == BossState.CrystalWindow);
        }

        [Test]
        public void ReflectedBeams_FillPoise_CrystalFalls_TakesMoreDamage_ThenRises()
        {
            var brain = Phase2();
            var startHealth = brain.BodyHealth;
            var fell = 0;
            brain.PoiseBroken += () => fell++;
            var hits = (int)Math.Ceiling(brain.Config.Crystal.Poise / brain.Config.Crystal.ReflectPoise);
            for (int i = 0; i < hits; i++)
                Assert.That(brain.ReflectHit(), Is.EqualTo(brain.Config.Crystal.ReflectDamage).Within(1e-3));
            Assert.That(brain.BodyHealth, Is.EqualTo(startHealth - hits * brain.Config.Crystal.ReflectDamage).Within(1e-3));
            Assert.That(fell, Is.EqualTo(1));
            Assert.That(brain.State, Is.EqualTo(BossState.CrystalFall));
            RunUntil(brain, () => brain.State == BossState.CrystalFallen);
            Assert.That(brain.CrystalAirborne, Is.False, "lying crystal can be hit with the sword");
            Assert.That(brain.Stunned, Is.True);
            Assert.That(brain.BodyDamageMultiplier, Is.EqualTo(brain.Config.StunDamageMultiplier).Within(1e-4));
            RunUntil(brain, () => brain.State == BossState.CrystalWindow);
            Assert.That(brain.Poise.Current, Is.EqualTo(0f));
        }

        // ------------------------------------------------------------------ спираль (вторая атака ромба)

        private static BossConfig SpiralOnly()
        {
            var c = Golem();
            c.Crystal.VolleyWeight = 0f;
            c.Crystal.Spiral.Weight = 1f;
            c.Crystal.Spiral.Lower = 1.2f;
            c.Crystal.Spiral.Tilt = 0.8f;
            c.Crystal.Spiral.Duration = 15f;
            c.Crystal.Spiral.Rise = 1.2f;
            c.Crystal.Spiral.Spin = 45f;
            c.Crystal.Spiral.ReverseAt = 0.5f;
            c.Crystal.Spiral.ReverseBlend = 0.6f;
            c.Crystal.Spiral.Interval = 0.3f;
            return c;
        }

        [Test]
        public void Spiral_LowersLiesDown_FifteenSecondsOfShotPairs_ThenRisesToWindow()
        {
            var brain = Phase2(SpiralOnly());
            var s = brain.Config.Crystal.Spiral;
            var shots = new List<int>();
            var shotTimes = new List<float>();
            brain.SpiralShot += i =>
            {
                shots.Add(i);
                shotTimes.Add(brain.StateTime);
            };
            RunUntil(brain, () => brain.State == BossState.CrystalSpiralDown);
            Assert.That(brain.InSpiral, Is.True);
            Assert.That(brain.StateDuration, Is.EqualTo(s.Lower + s.Tilt).Within(1e-4));
            Assert.That(brain.CrystalAirborne, Is.True, "still high while lowering");
            RunUntil(brain, () => brain.State == BossState.CrystalSpiral);
            Assert.That(shots, Is.EqualTo(new[] { 0 }), "first pair fires as soon as it lies down");
            Assert.That(brain.CrystalAirborne, Is.False, "lying low: the sword reaches it");
            Assert.That(brain.StateDuration, Is.EqualTo(15f).Within(1e-4));
            RunUntil(brain, () => brain.State == BossState.CrystalSpiralUp, limit: 16f);
            Assert.That(shots, Is.EqualTo(Enumerable.Range(0, 50).ToArray()), "a pair every 0.3 s for 15 s");
            for (int i = 1; i < shotTimes.Count; i++)
                Assert.That(shotTimes[i] - shotTimes[i - 1], Is.EqualTo(0.3f).Within(Dt + 1e-4));
            Assert.That(brain.StateDuration, Is.EqualTo(s.Tilt + s.Rise).Within(1e-4));
            RunUntil(brain, () => brain.State == BossState.CrystalWindow);
            Assert.That(brain.InSpiral, Is.False);
            Assert.That(brain.CrystalAirborne, Is.True);
        }

        [Test]
        public void Spiral_SpinReversesHalfway_SlowingThroughZero()
        {
            var brain = Brain(SpiralOnly());
            Assert.That(brain.SpiralSpin(0f), Is.EqualTo(45f).Within(1e-3));
            Assert.That(brain.SpiralSpin(5f), Is.EqualTo(45f).Within(1e-3));
            Assert.That(brain.SpiralSpin(7.2f), Is.EqualTo(22.5f).Within(1e-2), "slowing before the turn");
            Assert.That(brain.SpiralSpin(7.5f), Is.EqualTo(0f).Within(1e-3));
            Assert.That(brain.SpiralSpin(7.8f), Is.EqualTo(-22.5f).Within(1e-2));
            Assert.That(brain.SpiralSpin(14f), Is.EqualTo(-45f).Within(1e-3));
            brain.Config.Crystal.Spiral.ReverseAt = 0f;
            Assert.That(brain.SpiralSpin(14f), Is.EqualTo(45f).Within(1e-3), "reverse off");
        }

        [Test]
        public void Spiral_PlayerUnavailable_NoShots_ButAttackRunsToTheEnd()
        {
            var brain = Phase2(SpiralOnly());
            var shots = 0;
            brain.SpiralShot += _ => shots++;
            RunUntil(brain, () => brain.State == BossState.CrystalSpiral);
            RunUntil(brain, () => brain.State == BossState.CrystalSpiralUp, limit: 16f, available: false);
            Assert.That(shots, Is.EqualTo(1), "only the pair fired on lying down, while the player was there");
        }

        [Test]
        public void Spiral_SwordHitsFillPoise_CrystalFallsFromTheSpiral()
        {
            var brain = Phase2(SpiralOnly());
            RunUntil(brain, () => brain.State == BossState.CrystalSpiral);
            var multiplier = brain.Config.Crystal.HitPoiseMultiplier;
            var hits = 0;
            while (brain.State == BossState.CrystalSpiral && hits < 100)
            {
                brain.HitBody(1f, brain.Config.Crystal.Poise / multiplier / 4f);
                hits++;
            }

            Assert.That(brain.State, Is.EqualTo(BossState.CrystalFall));
            RunUntil(brain, () => brain.State == BossState.CrystalWindow);
        }

        [Test]
        public void CrystalAttacks_AlternateBetweenVolleyAndSpiral()
        {
            var config = SpiralOnly();
            config.Crystal.VolleyWeight = 1f;
            var brain = Phase2(config);
            var picks = new List<BossState>();
            brain.StateChanged += st =>
            {
                if (st == BossState.CrystalSpinUp || st == BossState.CrystalSpiralDown)
                    picks.Add(st);
            };
            RunUntil(brain, () => picks.Count >= 12, limit: 600f);
            Assert.That(picks, Has.Some.EqualTo(BossState.CrystalSpinUp));
            Assert.That(picks, Has.Some.EqualTo(BossState.CrystalSpiralDown));
        }

        [Test]
        public void SpiralConfig_LoadsFromBossesJson()
        {
            var c = Golem().Crystal;
            Assert.That(c.Spiral, Is.Not.Null);
            Assert.That(c.Spiral.Duration, Is.GreaterThan(0f));
            Assert.That(c.Spiral.Interval, Is.GreaterThan(0f));
            Assert.That(c.Spiral.ShotSpeed, Is.GreaterThan(0f));
            Assert.That(c.Spiral.Weight, Is.GreaterThan(0f), "spiral is in the phase 2 cycle");
            Assert.That(c.Spiral.ShotEnds, Is.EqualTo(4), "shots fly out of four ends: a cross");
        }

        [Test]
        public void CrystalDestroyed_Dies_AfterDyingShake()
        {
            var brain = Phase2();
            var died = 0;
            brain.Died += () => died++;
            brain.HitBody(100000f, 0f);
            Assert.That(brain.State, Is.EqualTo(BossState.Dying));
            Assert.That(brain.Health, Is.EqualTo(0f));
            RunUntil(brain, () => brain.State == BossState.Dead);
            Assert.That(died, Is.EqualTo(1));
            Assert.That(brain.Fighting, Is.False);
        }

        [Test]
        public void Reset_RestoresDormantFullHealthPhase1()
        {
            var brain = Phase2();
            brain.ReflectHit();
            brain.Reset();
            Assert.That(brain.State, Is.EqualTo(BossState.Dormant));
            Assert.That(brain.Phase, Is.EqualTo(1));
            Assert.That(brain.HealthFraction, Is.EqualTo(1f));
            Assert.That(brain.HandAlive(0) && brain.HandAlive(1), Is.True);
        }

        [Test]
        public void Return_IsInvulnerable_AndNotFighting()
        {
            var brain = Brain();
            WakeAndRest(brain);
            brain.BeginReturn();
            Assert.That(brain.State, Is.EqualTo(BossState.Returning));
            Assert.That(brain.Fighting, Is.False);
            Assert.That(brain.HitHand(0, 50f, 0f), Is.EqualTo(0f));
        }

        // ------------------------------------------------------------------ карта и сохранение

        [Test]
        public void LevelObject_BossAndBonfireBeforeBoss_ReachGameAndSurviveRoundTrip()
        {
            const string json = @"{
  ""format"": 5, ""name"": ""boss"",
  ""floors"": [ { ""id"": ""f0"", ""name"": ""0"" } ],
  ""blocks"": [ ""0,0,0,F,0"", ""1,0,0,F,0"", ""2,0,0,F,0"" ],
  ""objects"": [
    { ""id"": ""spawn"", ""kind"": ""PlayerSpawn"", ""cell"": ""0,1,0"" },
    { ""id"": ""bonfire_1"", ""kind"": ""Bonfire"", ""cell"": ""1,1,0"", ""beforeBoss"": true },
    { ""id"": ""bonfire_2"", ""kind"": ""Bonfire"", ""cell"": ""0,1,0"" },
    { ""id"": ""boss_1"", ""kind"": ""Boss"", ""cell"": ""2,1,0"", ""yaw"": 270, ""item"": ""golem"" }
  ]
}";
            var level = ((VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData))).ToLevel();
            var config = VoxelPlayLayout.ToLevelConfig(level);
            Assert.That(config.Bosses, Has.Count.EqualTo(1));
            Assert.That(config.Bosses[0].Type, Is.EqualTo("golem"));
            Assert.That(config.Bosses[0].Id, Is.EqualTo("boss_1"));
            Assert.That(config.Bosses[0].Yaw, Is.EqualTo(270f));
            Assert.That(config.Bosses[0].Y, Is.EqualTo(1f).Within(1e-4));
            Assert.That(config.Bonfires.Single(b => b.Id == "bonfire_1").BeforeBoss, Is.True);
            Assert.That(config.Bonfires.Single(b => b.Id == "bonfire_2").BeforeBoss, Is.False);

            var text = Serializer.Serialize(VoxelLevelData.From(level));
            var again = ((VoxelLevelData)Serializer.Deserialize(text, typeof(VoxelLevelData))).ToLevel();
            Assert.That(again.Objects.Single(o => o.Id == "bonfire_1").BeforeBoss, Is.True);
            Assert.That(again.Objects.Single(o => o.Id == "bonfire_2").BeforeBoss, Is.False);
            Assert.That(again.Objects.Single(o => o.Id == "boss_1").Kind, Is.EqualTo(LevelObjectKind.Boss));
            Assert.That(RevealTriggers.CanTrigger(again.Objects.Single(o => o.Id == "boss_1")), Is.True,
                "boss death can reveal a zone");
        }

        [Test]
        public void DefeatedBoss_IsSaved()
        {
            var configs = Configs();
            var session = new GameSession(configs, new ItemDatabase(configs), new EventBus());
            session.DefeatedBosses.Add("boss_1");
            var data = SaveSnapshot.Capture(session, null, "VoxelLevels/Test");
            Assert.That(data.LevelOf("VoxelLevels/Test", false).Bosses, Is.EqualTo(new[] { "boss_1" }));

            var fresh = new GameSession(configs, new ItemDatabase(configs), new EventBus());
            SaveSnapshot.Apply(data, fresh, null, "VoxelLevels/Test", new ItemDatabase(configs));
            Assert.That(fresh.DefeatedBosses, Does.Contain("boss_1"));
        }
    }
}
