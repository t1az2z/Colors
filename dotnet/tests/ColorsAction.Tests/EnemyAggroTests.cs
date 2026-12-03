using System.Collections.Generic;
using System.Linq;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Радиус агро — у каждого врага на карте; враг не замечает игрока, до которого не может дойти.</summary>
    public class EnemyAggroTests
    {
        private static EnemyConfig Club() => new EnemyConfig
        {
            Id = "club_cube", MaxHealth = 40, LoseRadius = 13, AlertDuration = 0.1f,
            Attacks = new List<EnemyAttackConfig> { new EnemyAttackConfig { Windup = 1f, Strike = 0.1f, Range = 1.5f } }
        };

        private static CombatDirector Director() => new CombatDirector(new CombatConfig { MaxAttackers = 1, AttackerGap = 0.4f });

        private static readonly MovementProfile Walker = new MovementProfile
        {
            Id = "walker", StepHeight = 0.3f, JumpHeight = 0f, MaxDrop = 1f, Height = 1f, Diagonal = true
        };

        [Test]
        public void AggroRadius_IsPerEnemy()
        {
            var near = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 3f);
            var far = new EnemyBrain(2, Club(), Director(), 2, aggroRadius: 10f);
            near.Tick(0.02f, 5f);
            far.Tick(0.02f, 5f);
            Assert.That(near.State, Is.EqualTo(EnemyState.Idle));
            Assert.That(far.State, Is.EqualTo(EnemyState.Alerted));
        }

        [Test]
        public void AggroRadius_DefaultsAndLoseRadiusNotSmaller()
        {
            Assert.That(new EnemyBrain(1, Club(), Director(), 1).AggroRadius, Is.EqualTo(LevelEnemy.DefaultAggroRadius));
            Assert.That(new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 20f).LoseRadius, Is.EqualTo(20f));
            Assert.That(new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 5f).LoseRadius, Is.EqualTo(13f));
        }

        [Test]
        public void UnreachablePlayer_DoesNotAggro_ButChaseContinues()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1);
            brain.Tick(0.02f, 3f, true, false);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Idle));
            brain.Tick(0.02f, 3f, true, true);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Alerted));
            for (int i = 0; i < 10; i++)
                brain.Tick(0.02f, 5f, true, false);
            Assert.That(brain.IsAggro, Is.True, "already aggroed enemy is not reset by reachability");
        }

        [Test]
        public void VoxelLevel_SavesAggroRadiusOnEnemiesOnly()
        {
            var level = new VoxelLevel();
            level.PutObject(new LevelObject { Id = "e1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(1, 0, 1), Item = "club_cube", AggroRadius = 4.5f });
            level.PutObject(new LevelObject { Id = "d1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(2, 0, 1), Item = VoxelPlayLayout.DummyType });
            var data = VoxelLevelData.From(level);
            Assert.That(data.Objects.Single(o => o.Id == "e1").AggroRadius, Is.EqualTo(4.5f));
            Assert.That(data.Objects.Single(o => o.Id == "d1").AggroRadius, Is.Null);

            var loaded = data.ToLevel();
            Assert.That(loaded.FindObject("e1").AggroRadius, Is.EqualTo(4.5f));
            var config = VoxelPlayLayout.ToLevelConfig(loaded);
            Assert.That(config.Enemies.Single().AggroRadius, Is.EqualTo(4.5f));
        }

        [Test]
        public void Boss_AggroRadiusFromMap_OrBossesJson()
        {
            var data = new VoxelLevelData
            {
                Objects =
                {
                    new VoxelLevelData.ObjectData { Id = "b1", Kind = LevelObjectKind.Boss, Cell = "0,0,0", Item = "golem", AggroRadius = 12f },
                    new VoxelLevelData.ObjectData { Id = "b2", Kind = LevelObjectKind.Boss, Cell = "9,0,9", Item = "golem" }
                }
            };
            var level = data.ToLevel();
            Assert.That(level.FindObject("b2").AggroRadius, Is.EqualTo(0f), "no field — radius from Bosses.json");
            var saved = VoxelLevelData.From(level);
            Assert.That(saved.Objects.Single(o => o.Id == "b1").AggroRadius, Is.EqualTo(12f));
            Assert.That(saved.Objects.Single(o => o.Id == "b2").AggroRadius, Is.Null);
            var config = VoxelPlayLayout.ToLevelConfig(level);
            Assert.That(config.Bosses.Single(b => b.Id == "b1").WakeRadius, Is.EqualTo(12f));
            Assert.That(config.Bosses.Single(b => b.Id == "b2").WakeRadius, Is.Null);

            var golem = new BossConfig { WakeRadius = 7f };
            var brain = new BossBrain(golem) { WakeRadius = 12f };
            brain.Tick(0.02f, 10f);
            Assert.That(brain.State, Is.EqualTo(BossState.Waking), "map radius wakes it from 10 m");
        }

        [Test]
        public void OldLevelWithoutAggroRadius_GetsDefault()
        {
            var data = new VoxelLevelData
            {
                Objects = { new VoxelLevelData.ObjectData { Id = "e1", Kind = LevelObjectKind.EnemySpawn, Cell = "0,0,0", Item = "club_cube" } }
            };
            Assert.That(data.ToLevel().FindObject("e1").AggroRadius, Is.EqualTo(LevelEnemy.DefaultAggroRadius));
        }

        /// <summary>Коридор вдоль X: 0..length-1, ширина 1, пол на y = -1.</summary>
        private static VoxelLevel Corridor(int length, params int[] gaps)
        {
            var level = new VoxelLevel();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int x = 0; x < length; x++)
            {
                if (gaps.Contains(x))
                    continue;
                for (int z = 0; z < 2; z++)
                    blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, -1, z), Block.Cube()));
            }

            level.SetMany(blocks);
            return level;
        }

        [Test]
        public void CratesBlockUntilBroken()
        {
            var level = Corridor(10);
            level.PutObject(new LevelObject { Id = "crates_1", Kind = LevelObjectKind.CrateStack, Cell = new Int3(5, 0, 0), Yaw = CrateStackShape.AlongZ, Height = 2 });
            var open = new HashSet<string>();
            var reach = new EnemyReach(level, open.Contains, () => open.Count);
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 3.5f, 0.1f, 0.5f), Is.True, "same side");
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 8.5f, 0.1f, 0.5f), Is.False, "behind crates");
            open.Add("crates_1");
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 8.5f, 0.1f, 0.5f), Is.True, "crates broken");
        }

        [Test]
        public void ClosedShortcutDoorBlocks()
        {
            var level = Corridor(10);
            level.PutObject(new LevelObject { Id = "door_1", Kind = LevelObjectKind.ShortcutDoor, Cell = new Int3(5, 0, 0), Height = 3 });
            level.PutObject(new LevelObject { Id = "door_2", Kind = LevelObjectKind.ShortcutDoor, Cell = new Int3(5, 0, 1), Height = 3 });
            var open = new HashSet<string>();
            var reach = new EnemyReach(level, open.Contains, () => open.Count);
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 8.5f, 0.1f, 0.5f), Is.False);
            open.Add("door_1");
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 8.5f, 0.1f, 0.5f), Is.True);
        }

        [Test]
        public void RaisedBridgeBlocks_LoweredBridgeConnectsBanks()
        {
            // Берег 0..2, пропасть 3..10 под мостом 8×3, берег 11..13. Мост от x=3 вдоль +X, якорь на дальнем берегу (x=11).
            var level = Corridor(14, 3, 4, 5, 6, 7, 8, 9, 10);
            level.PutObject(new LevelObject { Id = "bridge_1", Kind = LevelObjectKind.DrawBridge, Cell = new Int3(11, 0, 0), Yaw = 0f });
            var open = new HashSet<string>();
            var reach = new EnemyReach(level, open.Contains, () => open.Count);
            Assert.That(reach.CanReach(Walker, 12.5f, 0.1f, 0.5f, 1.5f, 0.1f, 0.5f), Is.False, "raised leaf");
            open.Add("bridge_1");
            Assert.That(reach.CanReach(Walker, 12.5f, 0.1f, 0.5f, 1.5f, 0.1f, 0.5f), Is.True, "lowered bridge");
        }

        [Test]
        public void RaisedBridge_PitUnderFarLeafIsNotFloor()
        {
            // Пропасть под мостом; поднятая дальняя створка стоит в клетке 7 (x=10), под клетками 4–6 (x=7..9) пусто.
            var level = Corridor(14, 3, 4, 5, 6, 7, 8, 9, 10);
            level.PutObject(new LevelObject { Id = "bridge_1", Kind = LevelObjectKind.DrawBridge, Cell = new Int3(11, 0, 0), Yaw = 0f });
            var open = new HashSet<string>();
            var reach = new EnemyReach(level, open.Contains, () => open.Count);
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 5.5f, 0.1f, 0.5f), Is.True, "near leaf is always down");
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 8.5f, 0.1f, 0.5f), Is.False, "pit under the raised leaf");
            open.Add("bridge_1");
            Assert.That(reach.CanReach(Walker, 1.5f, 0.1f, 0.5f, 8.5f, 0.1f, 0.5f), Is.True, "lowered far leaf");
        }

        // ------------------------------------------------------------------ зрение, слух, высота, тревога

        [Test]
        public void ViewAngle_DefaultsTo120_AlertRadiusToAggro()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 6f);
            Assert.That(brain.ViewAngle, Is.EqualTo(LevelEnemy.DefaultViewAngle).And.EqualTo(120f));
            Assert.That(brain.AlertRadius, Is.EqualTo(6f), "alert radius = aggro radius by default");
            var custom = new EnemyBrain(2, Club(), Director(), 2, aggroRadius: 6f, alertRadius: 10f, viewAngle: 90f);
            Assert.That(custom.AlertRadius, Is.EqualTo(10f));
            Assert.That(custom.ViewAngle, Is.EqualTo(90f));
        }

        [Test]
        public void Perceives_OnlyInFrontWithinViewAngle()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 7f);
            Assert.That(brain.Perceives(5f, 0f, 0f, true, false), Is.True, "straight ahead");
            Assert.That(brain.Perceives(5f, 0f, 59f, true, false), Is.True, "edge of 120° cone");
            Assert.That(brain.Perceives(5f, 0f, 61f, true, false), Is.False, "just outside the cone");
            Assert.That(brain.Perceives(2f, 0f, 180f, true, false), Is.False, "walked up quietly from behind");
        }

        [Test]
        public void Hearing_StepsHeardAboveHalfWalkSpeed_RunAlways()
        {
            var hearing = new HearingConfig { WalkFraction = 0.51f };
            Assert.That(hearing.Audible(false, 1f), Is.True, "normal walk");
            Assert.That(hearing.Audible(false, 0.6f), Is.True, "60% of walk speed");
            Assert.That(hearing.Audible(false, 0.5f), Is.False, "slow walk (Ctrl, 50%)");
            Assert.That(hearing.Audible(false, 0.3f), Is.False, "light stick tilt");
            Assert.That(hearing.Audible(false, 0f), Is.False, "standing");
            Assert.That(hearing.Audible(true, 0f), Is.True, "running is always heard");

            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 7f, hearing: hearing);
            Assert.That(brain.Perceives(5f, 0f, 180f, true, false, 1f), Is.True, "walking behind — heard");
            Assert.That(brain.Perceives(5f, 0f, 180f, true, false, 0.5f), Is.False, "sneaking behind — not heard");
            Assert.That(brain.Perceives(5f, 0f, 180f, true, true, 0.5f), Is.True, "running behind — heard");
            Assert.That(brain.Perceives(5f, 0f, 180f, false, false, 1f), Is.False, "walking behind a wall");
            Assert.That(brain.Perceives(8f, 0f, 180f, true, false, 1f), Is.False, "walking outside aggro radius");
            Assert.That(brain.Perceives(5f, 3f, 180f, true, false, 1f), Is.False, "walking 3 cubes above");
        }

        [Test]
        public void Touch_NoticesPlayerUpClose_ButNotThroughWalls()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 7f, hearing: new HearingConfig { TouchRadius = 1.2f });
            Assert.That(brain.TouchRadius, Is.EqualTo(1.2f).Within(1e-4), "size 0.9 — no growth");
            Assert.That(brain.Perceives(1.1f, 0f, 180f, true, false, 0f), Is.True, "standing right behind");
            Assert.That(brain.Perceives(1.1f, 0f, 180f, true, false, 0.4f), Is.True, "sneaking right behind");
            Assert.That(brain.Perceives(1.3f, 0f, 180f, true, false, 0.4f), Is.False, "sneaking a bit further");
            Assert.That(brain.Perceives(1.1f, 0f, 180f, false, false, 0f), Is.False, "wall between");
            Assert.That(brain.Perceives(1.1f, 2.5f, 180f, true, false, 0f), Is.False, "far above");

            // Крупный враг — дальше на половину разницы размеров.
            var big = Club();
            big.Size = 1.4f;
            var elite = new EnemyBrain(2, big, Director(), 2, aggroRadius: 7f, hearing: new HearingConfig { TouchRadius = 1.2f });
            Assert.That(elite.TouchRadius, Is.EqualTo(1.4f).Within(1e-4));
            Assert.That(elite.Perceives(1.35f, 0f, 180f, true, false, 0f), Is.True);

            var off = new EnemyBrain(3, Club(), Director(), 3, aggroRadius: 7f, hearing: new HearingConfig { TouchRadius = 0f });
            Assert.That(off.Perceives(0.9f, 0f, 180f, true, false, 0f), Is.False, "touchRadius 0 — off");
        }

        [Test]
        public void Hearing_SneakingBehindCalmEnemy_LetsBackstab_WalkingWakesIt()
        {
            // Спокойный враг: игрок подкрадывается сзади медленным шагом до дистанции бэкстаба — враг спокоен.
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 7f);
            foreach (var d in new[] { 6f, 4f, 2.4f, 1.6f })
            {
                var noticed = brain.Perceives(d, 0f, 180f, true, false, 0.5f);
                Assert.That(noticed, Is.False, $"sneaking at {d} m");
                brain.Tick(0.1f, d, true, noticed);
            }

            Assert.That(brain.State, Is.EqualTo(EnemyState.Idle));
            Assert.That(brain.BeginRiposte(unstunned: true), Is.True, "stealth backstab");

            // Обычным шагом — услышал и поднялся.
            var other = new EnemyBrain(2, Club(), Director(), 2, aggroRadius: 7f);
            other.Tick(0.1f, 5f, true, other.Perceives(5f, 0f, 180f, true, false, 1f));
            Assert.That(other.State, Is.EqualTo(EnemyState.Alerted));
        }

        [Test]
        public void CombatJson_HasHearing()
        {
            var configs = new GameCore.Config.ConfigService(new GameCore.Config.FileConfigSource(TestPaths.ConfigsRoot()),
                new GameCore.Newtonsoft.NewtonsoftConfigSerializer());
            var hearing = configs.Load<CombatConfig>(ConfigKeys.Combat).Hearing;
            Assert.That(hearing.WalkFraction, Is.EqualTo(0.51f).Within(1e-4));
            Assert.That(hearing.TouchRadius, Is.InRange(0.9f, 1.6f), "about one cube");
            var player = configs.Load<PlayerConfig>(ConfigKeys.Player);
            Assert.That(player.SlowWalkMultiplier, Is.EqualTo(0.5f).Within(1e-4));
            Assert.That(hearing.Audible(false, player.SlowWalkMultiplier), Is.False, "slow walk (Ctrl) is silent");
            Assert.That(hearing.Audible(false, 1f), Is.True, "normal walk is heard");
        }

        [Test]
        public void StepVolume_QuieterWhenSlower()
        {
            var player = new PlayerConfig { SlowWalkMultiplier = 0.5f, SlowStepVolume = 0.35f };
            Assert.That(player.StepVolume(1f), Is.EqualTo(1f).Within(1e-4));
            Assert.That(player.StepVolume(1.3f), Is.EqualTo(1f).Within(1e-4));
            Assert.That(player.StepVolume(0.5f), Is.EqualTo(0.35f).Within(1e-4));
            Assert.That(player.StepVolume(0.2f), Is.EqualTo(0.35f).Within(1e-4));
            Assert.That(player.StepVolume(0.75f), Is.EqualTo(0.675f).Within(1e-4));
        }

        [Test]
        public void StepRate_SlowerWalk_RarerSteps()
        {
            var cycle = new ColorsAction.Animation.StepCycle(new StepCycleConfig { WalkStepRate = 3.2f, RunStepRate = 4.2f, SlowStepRate = 0.4f });
            Assert.That(cycle.StepRate(6.2f, 6.2f, 8f), Is.EqualTo(3.2f).Within(1e-4));
            Assert.That(cycle.StepRate(3.1f, 6.2f, 8f), Is.EqualTo(3.2f * 0.7f).Within(1e-4), "half speed — 70%");
            Assert.That(cycle.StepRate(3.1f, 6.2f, 8f), Is.LessThan(new ColorsAction.Animation.StepCycle(new StepCycleConfig()).StepRate(3.1f, 6.2f, 8f)));
        }

        [Test]
        public void Perceives_RunningPlayerHeardBehind_ButNotThroughWalls()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 7f);
            Assert.That(brain.Perceives(6f, 0f, 180f, true, true), Is.True, "running behind — heard");
            Assert.That(brain.Perceives(8f, 0f, 0f, true, true), Is.False, "running outside aggro radius");
            Assert.That(brain.Perceives(3f, 0f, 0f, false, false), Is.False, "wall in front");
            Assert.That(brain.Perceives(3f, 0f, 180f, false, true), Is.False, "running behind a wall");
        }

        [Test]
        public void Perceives_NotMoreThanTwoCubesAboveOrBelow()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 7f);
            Assert.That(brain.Perceives(3f, 2f, 0f, true, false), Is.True, "2 cubes up");
            Assert.That(brain.Perceives(3f, -2f, 0f, true, true), Is.True, "2 cubes down");
            Assert.That(brain.Perceives(3f, 2.5f, 0f, true, false), Is.False, "higher than 2 cubes");
            Assert.That(brain.Perceives(3f, -3f, 0f, true, true), Is.False, "lower than 2 cubes, even running");
        }

        [Test]
        public void Alarm_WakesIdleEnemy_AndMarksIt()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 3f);
            Assert.That(brain.Alarm(), Is.True);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Alerted));
            Assert.That(brain.Alarmed, Is.True, "alarmed enemies do not pass the alarm on");
            Assert.That(brain.Alarm(), Is.False, "already aggro");
            for (int i = 0; i < 10; i++)
                brain.Tick(0.02f, 10f);
            Assert.That(brain.IsAggro, Is.True, "chases the player outside its own aggro radius (within lose radius)");
            for (int i = 0; i < 10; i++)
                brain.Tick(0.02f, 50f);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Idle), "lost the player");
            Assert.That(brain.Alarmed, Is.False, "calm again — can raise the alarm next time");
        }

        [Test]
        public void SelfNoticedEnemy_IsNotAlarmed()
        {
            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 7f);
            brain.Tick(0.02f, 3f);
            Assert.That(brain.State, Is.EqualTo(EnemyState.Alerted));
            Assert.That(brain.Alarmed, Is.False);
        }

        [Test]
        public void VoxelLevel_SavesAlertRadiusAndViewAngle()
        {
            var level = new VoxelLevel();
            level.PutObject(new LevelObject { Id = "e1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(1, 0, 1), Item = "club_cube", AlertRadius = 11f, ViewAngle = 90f });
            level.PutObject(new LevelObject { Id = "e2", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(3, 0, 1), Item = "club_cube" });
            level.PutObject(new LevelObject { Id = "d1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(2, 0, 1), Item = VoxelPlayLayout.DummyType });
            var data = VoxelLevelData.From(level);
            Assert.That(data.Objects.Single(o => o.Id == "e1").AlertRadius, Is.EqualTo(11f));
            Assert.That(data.Objects.Single(o => o.Id == "e1").ViewAngle, Is.EqualTo(90f));
            Assert.That(data.Objects.Single(o => o.Id == "e2").AlertRadius, Is.Null, "not set — same as aggro");
            Assert.That(data.Objects.Single(o => o.Id == "d1").ViewAngle, Is.Null);

            var config = VoxelPlayLayout.ToLevelConfig(data.ToLevel());
            var e1 = config.Enemies.Single(e => e.Id == "e1");
            var e2 = config.Enemies.Single(e => e.Id == "e2");
            Assert.That(e1.AlertRadius, Is.EqualTo(11f));
            Assert.That(e1.ViewAngle, Is.EqualTo(90f));
            Assert.That(e2.AlertRadius, Is.Null);
            Assert.That(e2.ViewAngle, Is.EqualTo(LevelEnemy.DefaultViewAngle));
        }

        [Test]
        public void OldLevelWithoutViewAngle_Gets120()
        {
            var data = new VoxelLevelData
            {
                Objects = { new VoxelLevelData.ObjectData { Id = "e1", Kind = LevelObjectKind.EnemySpawn, Cell = "0,0,0", Item = "club_cube" } }
            };
            var o = data.ToLevel().FindObject("e1");
            Assert.That(o.ViewAngle, Is.EqualTo(120f));
            Assert.That(o.AlertRadius, Is.Null);
        }
    }
}
