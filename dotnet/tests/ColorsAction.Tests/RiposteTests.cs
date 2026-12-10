using System.Collections.Generic;
using ColorsAction.Combat;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Бэкстаб после парирования: когда доступен, враг на мече, отложенная смерть, пауза атак, фазы и урон.</summary>
    public sealed class RiposteTests
    {
        private static readonly PoiseConfig Rules = new PoiseConfig { Hit = 25f, Parry = 100f, DecayDelay = 3f, DecayRate = 10f };

        private static EnemyConfig Enemy(float poise = 100f, float health = 100f)
        {
            var config = new EnemyConfig
            {
                Id = "test", MaxHealth = health, LoseRadius = 13, AlertDuration = 0.1f, MoveSpeed = 4f, WaitDistance = 3f,
                AttackCooldown = 0.5f, StaggerDuration = 0.3f, ParriedDuration = 1f, DeflectDuration = 0.4f, Poise = poise,
                Attacks = new List<EnemyAttackConfig>
                {
                    new EnemyAttackConfig
                    {
                        Motion = EnemyAttackMotion.Sweep, Windup = 1f, Strike = 0.1f, Hold = 0.3f, Recovery = 0.5f, Range = 2f,
                        ParryFrom = -0.3f, ParryTo = 0.1f
                    }
                }
            };
            config.OnConfigLoaded();
            return config;
        }

        private static CombatDirector Director() => new CombatDirector(new CombatConfig { MaxAttackers = 1, AttackerGap = 0.4f });

        private static EnemyBrain Brain(EnemyConfig config, CombatDirector director = null, int id = 1) =>
            new EnemyBrain(id, config, director ?? Director(), id, StatusEffectsConfig.CreateDefault(), poiseConfig: Rules);

        private static void Run(EnemyBrain brain, float seconds, float distance = 1f)
        {
            for (float t = 0; t < seconds - 0.0001f; t += 0.02f)
                brain.Tick(0.02f, distance);
        }

        /// <summary>Враг в окне парирования своей атаки.</summary>
        private static EnemyBrain InParryWindow(EnemyBrain brain)
        {
            for (int i = 0; i < 400 && !brain.InParryWindow; i++)
                brain.Tick(0.02f, 1f);
            Assert.That(brain.InParryWindow, Is.True);
            return brain;
        }

        [Test]
        public void Riposte_OnlyAfterParryThatFilledPoise()
        {
            var brain = InParryWindow(Brain(Enemy()));
            Assert.That(brain.CanBeRiposted(), Is.False, "attacking enemy");
            Assert.That(brain.TryParry(), Is.True);
            Assert.That(brain.ParryStunned, Is.True);
            Assert.That(brain.CanBeRiposted(), Is.True);

            // Шкала больше одного парирования: удар только поглощён — бэкстаба нет.
            var tough = InParryWindow(Brain(Enemy(poise: 300f)));
            Assert.That(tough.TryParry(), Is.True);
            Assert.That(tough.ParryStunned, Is.False);
            Assert.That(tough.CanBeRiposted(), Is.False);
            Assert.That(tough.BeginRiposte(), Is.False);
        }

        [Test]
        public void Riposte_AfterPoiseBreakByHits_OnlyWithFlag()
        {
            var brain = Brain(Enemy());
            Run(brain, 0.05f);
            brain.OnDamaged(100f);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Stunned));
            Assert.That(brain.CanBeRiposted(), Is.False);
            Assert.That(brain.CanBeRiposted(afterPoiseBreak: true), Is.True);
        }

        [Test]
        public void Riposted_EnemyHoldsStill_ThenStaggersWithEmptyPoise()
        {
            var brain = InParryWindow(Brain(Enemy()));
            brain.TryParry();
            Assert.That(brain.BeginRiposte(), Is.True);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Riposted));

            // На мече: не атакует и не выходит из бэкстаба сам, даже когда оглушение кончилось бы.
            Run(brain, 3f);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Riposted));
            Assert.That(brain.OnDamaged(50f), Is.False);

            brain.EndRiposte();
            Assert.That(brain.State, Is.EqualTo(EnemyState.Staggered));
            Assert.That(brain.Poise.Current, Is.EqualTo(0f));
            Assert.That(brain.Status.IsStunned, Is.False);
        }

        [Test]
        public void KilledOnSword_DiesOnlyWhenReleased()
        {
            var brain = InParryWindow(Brain(Enemy(health: 30f)));
            brain.TryParry();
            brain.BeginRiposte();
            brain.Health.TakeDamage(500f);
            Assert.That(brain.Health.IsDead, Is.True);
            Assert.That(brain.DeathPending, Is.True);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Riposted), "not shattered while on the sword");

            var died = false;
            brain.StateChanged += s => died |= s == EnemyState.Dead;
            Run(brain, 1f);
            Assert.That(died, Is.False);
            brain.EndRiposte();
            Assert.That(died, Is.True);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Dead));
        }

        [Test]
        public void SuspendedDirector_StopsOtherEnemiesAttacking()
        {
            var director = Director();
            var other = Brain(Enemy(), director, 2);
            for (int i = 0; i < 400 && other.State != EnemyState.Windup; i++)
                other.Tick(0.02f, 1f);
            Assert.That(other.State, Is.EqualTo(EnemyState.Windup));

            director.Suspended = true;
            other.Tick(0.02f, 1f);
            Assert.That(other.IsAttacking, Is.False, "windup dropped");
            Assert.That(director.Attackers, Is.Empty);
            for (float t = 0; t < 3f; t += 0.02f)
            {
                var intent = other.Tick(0.02f, 1f);
                Assert.That(intent.MoveSpeed, Is.EqualTo(0f), "others stand still during the riposte");
            }

            Assert.That(other.IsAttacking, Is.False, "no new attack while suspended");

            director.Suspended = false;
            var attacked = false;
            for (int i = 0; i < 200 && !attacked; i++)
            {
                other.Tick(0.02f, 1f);
                attacked = other.IsAttacking;
            }

            Assert.That(attacked, Is.True, "attacks resume after the riposte");
        }

        [Test]
        public void Timeline_PhasesAndEventsFireOnce()
        {
            var config = new RiposteConfig { Align = 0.1f, Windup = 0.3f, Thrust = 0.1f, Impale = 0.7f, Shove = 0.2f, Recovery = 0.5f };
            config.Validate("sword");
            var timeline = new RiposteTimeline();
            timeline.Start(config);
            Assert.That(timeline.Phase, Is.EqualTo(RipostePhase.Align));
            Assert.That(config.Duration, Is.EqualTo(1.9f).Within(1e-4));

            int stabs = 0, shoves = 0;
            var stabAt = -1f;
            var shoveAt = -1f;
            var finished = false;
            for (int i = 0; i < 200 && timeline.Active; i++)
            {
                timeline.Tick(0.02f);
                if (timeline.Stabbed) { stabs++; stabAt = timeline.Time; }
                if (timeline.Shoved) { shoves++; shoveAt = timeline.Time; }
                if (timeline.Phase == RipostePhase.Impale)
                    Assert.That(stabs, Is.EqualTo(1), "impaled after the stab");
                finished |= timeline.Finished;
            }

            Assert.That((stabs, shoves, finished), Is.EqualTo((1, 1, true)));
            Assert.That(stabAt, Is.EqualTo(0.5f).Within(0.021f));
            Assert.That(shoveAt, Is.EqualTo(1.4f).Within(0.021f));
            Assert.That(timeline.Active, Is.False);
        }

        [Test]
        public void Timeline_LongFrame_StillFiresBothEvents()
        {
            var timeline = new RiposteTimeline();
            timeline.Start(new RiposteConfig());
            timeline.Tick(10f);
            Assert.That(timeline.Stabbed, Is.True);
            Assert.That(timeline.Shoved, Is.True);
            Assert.That(timeline.Finished, Is.True);
        }

        [Test]
        public void Damage_IsBaseStepTimesMultiplier()
        {
            var rules = new DamageRules(new CombatConfig());
            var sword = new ItemConfig
            {
                Id = "sword", Color = "blue", Damage = 5f, Kind = ItemKind.Weapon,
                Combo = new List<AttackStepConfig>
                {
                    new AttackStepConfig { DamageMultiplier = 1f }, new AttackStepConfig { DamageMultiplier = 1f },
                    new AttackStepConfig { DamageMultiplier = 1.4f }
                }
            };
            var normal = rules.Calculate(sword, sword.Combo[2], "nope");
            var riposte = RiposteTimeline.Damage(rules, sword, new RiposteConfig { DamageMultiplier = 8f }, "nope");
            Assert.That(riposte.Damage, Is.EqualTo(normal.Damage * 8f).Within(1e-4));
            Assert.That(normal.Damage, Is.EqualTo(7f).Within(1e-4));

            // Рипост спереди — свой множитель.
            var config = new RiposteConfig { DamageMultiplier = 8f, FrontDamageMultiplier = 5f };
            var front = RiposteTimeline.Damage(rules, sword, config, "nope", RiposteSide.Front);
            Assert.That(front.Damage, Is.EqualTo(normal.Damage * 5f).Within(1e-4));
            Assert.That(RiposteTimeline.Damage(rules, sword, config, "nope", RiposteSide.Back).Damage, Is.EqualTo(normal.Damage * 8f).Within(1e-4));
        }

        [Test]
        public void UpgradeLevel_AddsTenPercentDamagePerLevel()
        {
            var rules = new DamageRules(new CombatConfig());
            var hit = new HitResult(10f, 1f, ColorEffect.Neutral);
            Assert.That(rules.Upgraded(hit, 0).Damage, Is.EqualTo(10f).Within(1e-4));
            Assert.That(rules.Upgraded(hit, 1).Damage, Is.EqualTo(11f).Within(1e-4));
            Assert.That(rules.Upgraded(hit, 3).Damage, Is.EqualTo(13f).Within(1e-4));
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            Assert.That(configs.Load<CombatConfig>(ConfigKeys.Combat).UpgradeDamagePerLevel, Is.EqualTo(0.1f).Within(1e-4), "Combat.json: +10% per level");
        }

        [Test]
        public void Riposte_OnlyFromBehind_WithinNarrowCone()
        {
            // Враг смотрит в +Z: спина — в -Z.
            Assert.That(RiposteRules.IsBehind(0f, 1f, 0f, -1f, 30f), Is.True, "straight behind");
            var in14 = (float)System.Math.Tan(14.0 * System.Math.PI / 180.0);
            var out16 = (float)System.Math.Tan(16.0 * System.Math.PI / 180.0);
            Assert.That(RiposteRules.IsBehind(0f, 1f, in14, -1f, 30f), Is.True, "14° off the back axis");
            Assert.That(RiposteRules.IsBehind(0f, 1f, out16, -1f, 30f), Is.False, "16° off the back axis");
            Assert.That(RiposteRules.IsBehind(0f, 1f, 1f, 0f, 30f), Is.False, "from the side");
            Assert.That(RiposteRules.IsBehind(0f, 1f, 0f, 1f, 30f), Is.False, "from the front");
            Assert.That(RiposteRules.IsBehind(0f, 1f, 0f, 1f, 360f), Is.True, "360 — from anywhere");
        }

        [Test]
        public void FrontRiposte_FromTheFace_WithinNarrowCone_BackstabWins()
        {
            // Враг смотрит в +Z: лицо — в +Z.
            var config = new RiposteConfig { BehindAngle = 30f, FrontAngle = 30f };
            var in14 = (float)System.Math.Tan(14.0 * System.Math.PI / 180.0);
            var out16 = (float)System.Math.Tan(16.0 * System.Math.PI / 180.0);
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, 1f), Is.EqualTo(RiposteSide.Front), "straight in front");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, in14, 1f), Is.EqualTo(RiposteSide.Front), "14° off the face axis");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, out16, 1f), Is.Null, "16° off the face axis");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 1f, 0f), Is.Null, "from the side");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, -1f), Is.EqualTo(RiposteSide.Back), "from behind");

            config.FrontAngle = 0f;
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, 1f), Is.Null, "frontAngle 0 — no front riposte");
            config.FrontAngle = 360f;
            config.BehindAngle = 360f;
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, 1f), Is.EqualTo(RiposteSide.Back), "overlap — backstab");
        }

        [Test]
        public void UnstunnedBackstab_AnyLivingEnemy_CalmOrAttacking()
        {
            // Спокойный враг: без флага — нельзя, с флагом — можно; висит на мече, не думает.
            var calm = Brain(Enemy());
            Assert.That(calm.State, Is.EqualTo(EnemyState.Idle));
            Assert.That(calm.CanBeRiposted(), Is.False);
            Assert.That(calm.CanBeBackstabbed, Is.True);
            Assert.That(calm.BeginRiposte(), Is.False, "without unstunned flag only stunned enemies");
            Assert.That(calm.BeginRiposte(unstunned: true), Is.True);
            Assert.That(calm.Riposted, Is.True);
            Assert.That(calm.RipostedUnstunned, Is.True);
            Assert.That(calm.CanBeBackstabbed, Is.False, "already on the sword");

            // Ошеломлённый — обычный бэкстаб, флаг неошеломлённого снят.
            var stunned = InParryWindow(Brain(Enemy(), id: 2));
            Assert.That(stunned.TryParry(), Is.True);
            Assert.That(stunned.BeginRiposte(unstunned: true), Is.True);
            Assert.That(stunned.RipostedUnstunned, Is.False);
        }

        [Test]
        public void UnstunnedBackstab_InterruptsWindup_AndReleasesAttackRight()
        {
            var director = Director();
            var attacker = Brain(Enemy(), director, 1);
            for (int i = 0; i < 400 && attacker.State != EnemyState.Windup; i++)
                attacker.Tick(0.02f, 1f);
            Assert.That(attacker.State, Is.EqualTo(EnemyState.Windup));
            Assert.That(director.Attackers, Does.Contain(1));

            Assert.That(attacker.BeginRiposte(unstunned: true), Is.True);
            Assert.That(attacker.State, Is.EqualTo(EnemyState.Riposted));
            Assert.That(attacker.Attack, Is.Null, "the swing is dropped");
            Assert.That(attacker.IsAttacking, Is.False);
            Assert.That(attacker.CanBeParried, Is.False);
            Assert.That(director.Attackers, Does.Not.Contain(1), "attack right released");
            Run(attacker, 2f);
            Assert.That(attacker.State, Is.EqualTo(EnemyState.Riposted), "holds still on the sword");

            // Выжил — встаёт и идёт в бой.
            attacker.EndRiposte();
            Assert.That(attacker.State, Is.EqualTo(EnemyState.Staggered));
            Run(attacker, 1f);
            Assert.That(attacker.IsAggro, Is.True);
        }

        [Test]
        public void UnstunnedBackstab_OnlyFromBehind_StunnedAlsoFromFront()
        {
            var config = new RiposteConfig { BehindAngle = 30f, FrontAngle = 30f, UnstunnedDamageMultiplier = 3f };
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, -1f, stunned: false), Is.EqualTo(RiposteSide.Back), "behind");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, 1f, stunned: false), Is.Null, "no front riposte on an unstunned enemy");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 1f, 0f, stunned: false), Is.Null, "side");
            var out16 = (float)System.Math.Tan(16.0 * System.Math.PI / 180.0);
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, out16, -1f, stunned: false), Is.Null, "16° off the back axis");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, 1f, stunned: true), Is.EqualTo(RiposteSide.Front));

            config.UnstunnedDamageMultiplier = 0f;
            Assert.That(config.AllowsUnstunned, Is.False);
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, -1f, stunned: false), Is.Null, "multiplier 0 — no unstunned backstab");
            Assert.That(RiposteRules.SideOf(config, 0f, 1f, 0f, -1f, stunned: true), Is.EqualTo(RiposteSide.Back));
        }

        [Test]
        public void UnstunnedBackstab_Damage_UsesOwnMultiplier()
        {
            var rules = new DamageRules(new CombatConfig());
            var sword = new ItemConfig
            {
                Id = "sword", Color = "blue", Damage = 5f, Kind = ItemKind.Weapon,
                Combo = new List<AttackStepConfig>
                {
                    new AttackStepConfig { DamageMultiplier = 1f }, new AttackStepConfig { DamageMultiplier = 1f },
                    new AttackStepConfig { DamageMultiplier = 1.4f }
                }
            };
            var normal = rules.Calculate(sword, sword.Combo[2], "nope").Damage;
            var config = new RiposteConfig { DamageMultiplier = 8f, FrontDamageMultiplier = 5f, UnstunnedDamageMultiplier = 3f };
            Assert.That(RiposteTimeline.Damage(rules, sword, config, "nope", RiposteSide.Back, stunned: false).Damage,
                Is.EqualTo(normal * 3f).Within(1e-4));
            Assert.That(RiposteTimeline.Damage(rules, sword, config, "nope", RiposteSide.Back, stunned: true).Damage,
                Is.EqualTo(normal * 8f).Within(1e-4));
            Assert.That(RiposteRules.DamageMultiplier(config, RiposteSide.Front, true), Is.EqualTo(5f));
            Assert.That(RiposteRules.DamageMultiplier(config, RiposteSide.Back, false), Is.EqualTo(3f));
        }

        [Test]
        public void UnstunnedBackstab_OnlyDaggers()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            var items = configs.LoadTable<ItemConfig>(ConfigKeys.Items);
            var sword = items.Get("sword").Riposte;
            Assert.That(sword.UnstunnedDamageMultiplier, Is.EqualTo(0f), "Items.json sword.riposte.unstunnedDamageMultiplier: no backstab with the sword");
            var daggers = items.Get("daggers").Riposte;
            Assert.That(daggers.UnstunnedDamageMultiplier, Is.GreaterThan(0f), "Items.json daggers.riposte.unstunnedDamageMultiplier");
        }

        [Test]
        public void SwordConfig_HasRiposte()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            var riposte = configs.LoadTable<ItemConfig>(ConfigKeys.Items).Get("sword").Riposte;
            Assert.That(riposte, Is.Not.Null);
            Assert.That(riposte.DamageMultiplier, Is.GreaterThan(1f));
            Assert.That(riposte.Duration, Is.InRange(1.5f, 3f), "about two seconds");
            Assert.That(riposte.BehindAngle, Is.EqualTo(30f), "backstab from a narrow cone behind the enemy");
            Assert.That(riposte.FrontAngle, Is.EqualTo(30f), "front riposte from a narrow cone in front of the enemy");
            Assert.That(riposte.FrontDamageMultiplier, Is.GreaterThan(1f), "front riposte deals extra damage");
        }
    }
}
