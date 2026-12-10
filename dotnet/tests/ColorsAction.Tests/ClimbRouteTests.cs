using System.Linq;
using ColorsAction.Level;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Дорожки лазания на кинжалах (формат 7, раздел climbs).</summary>
    public class ClimbRouteTests
    {
        private static readonly NewtonsoftConfigSerializer Serializer = new NewtonsoftConfigSerializer();

        /// <summary>
        /// Пол y=0 на x 0..9, z 0..9; стена — столбец x 0..9, z=5, y 1..4 (верх стены на высоте 5). Перед стеной (z&lt;5)
        /// пол, за ней (z&gt;5) — тоже пол. Выступы на грани −Z (face 2): куб висит в клетках z=4.
        /// </summary>
        private static VoxelLevel Wall(int height = 4)
        {
            var level = new VoxelLevel();
            for (int x = 0; x < 10; x++)
            for (int z = 0; z < 10; z++)
                level.Set(new Int3(x, 0, z), Block.Cube());
            for (int x = 0; x < 10; x++)
            for (int y = 1; y <= height; y++)
                level.Set(new Int3(x, y, 5), Block.Cube());
            return level;
        }

        private static ClimbRoute Route(string id, int face, params (int x, int y, int z)[] holds)
        {
            var r = new ClimbRoute { Id = id, Face = face };
            r.Holds.AddRange(holds.Select(h => new Int3(h.x, h.y, h.z)));
            return r;
        }

        [Test]
        public void Order_ChainFromLowerEnd_AnyInputOrder()
        {
            var order = ClimbRules.Order(new[] { new Int3(2, 3, 5), new Int3(2, 1, 5), new Int3(3, 3, 5), new Int3(2, 2, 5) }, 2, out var problem);
            Assert.That(problem, Is.Null);
            Assert.That(order, Is.EqualTo(new[] { new Int3(2, 1, 5), new Int3(2, 2, 5), new Int3(2, 3, 5), new Int3(3, 3, 5) }));
        }

        [Test]
        public void Order_RejectsGapsForksAndOtherPlanes()
        {
            Assert.That(ClimbRules.Order(new[] { new Int3(2, 1, 5), new Int3(2, 3, 5) }, 2, out var gap), Is.Null);
            Assert.That(gap, Does.Contain("разрыв"));
            Assert.That(ClimbRules.Order(new[] { new Int3(2, 2, 5), new Int3(1, 2, 5), new Int3(3, 2, 5), new Int3(2, 3, 5) }, 2, out var fork), Is.Null);
            Assert.That(fork, Does.Contain("развилка"));
            Assert.That(ClimbRules.Order(new[] { new Int3(2, 1, 5), new Int3(2, 2, 6) }, 2, out var plane), Is.Null);
            Assert.That(plane, Does.Contain("стене"));
            Assert.That(ClimbRules.Adjacent(new Int3(2, 1, 5), new Int3(3, 2, 5), 2), Is.False, "по диагонали — не соседи");
        }

        [Test]
        public void Vertical_GroundBelow_LedgeOnTop()
        {
            var level = Wall();
            var path = ClimbRules.Build(level, Route("climb_1", 2, (3, 1, 5), (3, 2, 5), (3, 3, 5), (3, 4, 5)));
            Assert.That(path.Start.Kind, Is.EqualTo(ClimbExitKind.Ground));
            Assert.That(path.Start.Stand, Is.EqualTo(new Int3(3, 1, 4)));
            Assert.That(path.Start.StandY, Is.EqualTo(1f));
            Assert.That(path.End.Kind, Is.EqualTo(ClimbExitKind.Ledge));
            Assert.That(path.End.Stand, Is.EqualTo(new Int3(3, 5, 5)), "на верх стены");
            Assert.That(path.End.StandY, Is.EqualTo(5f));
        }

        [Test]
        public void FirstHoldOneAboveGround_StandsOneCellLower()
        {
            var level = Wall();
            var path = ClimbRules.Build(level, Route("climb_1", 2, (3, 2, 5), (3, 3, 5), (3, 4, 5)));
            Assert.That((path.Start.Kind, path.Start.Stand), Is.EqualTo((ClimbExitKind.Ground, new Int3(3, 1, 4))));
            Assert.That(path.End.Kind, Is.EqualTo(ClimbExitKind.Ledge));
        }

        [Test]
        public void ShortVerticalRoute_TopEndDoesNotStandOnLowerHang()
        {
            // Две нижние клетки: верхний конец не должен «встать» в клетку куба у нижнего выступа.
            var level = Wall(6);
            var path = ClimbRules.Build(level, Route("climb_1", 2, (3, 1, 5), (3, 2, 5)));
            Assert.That(path.Start.Kind, Is.EqualTo(ClimbExitKind.Ground));
            Assert.That(path.End.Kind, Is.EqualTo(ClimbExitKind.Drop), "стена выше, встать негде");
        }

        [Test]
        public void Horizontal_SideExitOntoPlatform()
        {
            // Пол перед стеной убран (обрыв), у правого конца — платформа на высоте выступов.
            var level = Wall(6);
            for (int x = 0; x < 10; x++)
            for (int z = 0; z < 5; z++)
                level.Set(new Int3(x, 0, z), null);
            level.Set(new Int3(7, 2, 4), Block.Cube());
            level.Set(new Int3(1, 2, 4), Block.Cube());
            var path = ClimbRules.Build(level, Route("climb_1", 2, (2, 3, 5), (3, 3, 5), (4, 3, 5), (5, 3, 5)));
            Assert.That((path.Start.Kind, path.Start.Stand), Is.EqualTo((ClimbExitKind.Side, new Int3(1, 3, 4))));
            Assert.That((path.End.Kind, path.End.Stand), Is.EqualTo((ClimbExitKind.Drop, new Int3(5, 3, 4))), "у (6,3,4) нет опоры");
            level.Set(new Int3(6, 2, 4), Block.Cube());
            path = ClimbRules.Build(level, Route("climb_1", 2, (2, 3, 5), (3, 3, 5), (4, 3, 5), (5, 3, 5)));
            Assert.That((path.End.Kind, path.End.Stand), Is.EqualTo((ClimbExitKind.Side, new Int3(6, 3, 4))));
        }

        [Test]
        public void Waypoints_HugWall_AndMantleOverTheTop()
        {
            var level = Wall();
            var path = ClimbRules.Build(level, Route("climb_1", 2, (3, 1, 5), (3, 2, 5), (3, 3, 5), (3, 4, 5)));
            var up = ClimbRules.Waypoints(path, false, 0.4f);
            Assert.That(up.Count, Is.EqualTo(1 + 4 + 2));
            Assert.That(up[0].Z, Is.EqualTo(4.5f).Within(1e-4f), "стоит в центре клетки перед стеной");
            Assert.That(up[1].Z, Is.EqualTo(5f - 0.4f).Within(1e-4f), "висит вплотную к грани z=5");
            Assert.That(up[4].Y, Is.EqualTo(4f));
            Assert.That(up[5].Y, Is.EqualTo(5f), "подтянулся над краем");
            Assert.That((up[6].X, up[6].Y, up[6].Z), Is.EqualTo((3.5f, 5f, 5.5f)), "стоит на верху стены");

            var down = ClimbRules.Waypoints(path, true, 0.4f);
            Assert.That((down[0].Y, down[0].Z), Is.EqualTo((5f, 5.5f)), "с уступа");
            Assert.That(down[1].Y, Is.EqualTo(5f));
            Assert.That(down[down.Count - 1].Z, Is.EqualTo(4.5f), "спустился на землю");
        }

        [Test]
        public void Problems_ReportsBadMarkup()
        {
            var level = Wall();
            level.PutClimb(Route("climb_1", 2, (3, 1, 5), (3, 2, 5), (3, 3, 5), (3, 4, 5)));
            Assert.That(ClimbRules.Problems(level), Is.Empty);
            level.PutClimb(Route("climb_2", 2, (3, 2, 5)));
            level.PutClimb(Route("climb_3", 0, (5, 1, 5), (5, 3, 5)));
            level.PutClimb(Route("climb_4", 2, (8, 6, 5)));
            var problems = ClimbRules.Problems(level);
            Assert.That(problems, Has.Some.Contains("climb_2: выступ 3,2,5 уже на дорожке climb_1"));
            Assert.That(problems, Has.Some.Contains("climb_3: разрыв"));
            Assert.That(problems, Has.Some.Contains("climb_4: выступ 8,6,5 не на полном блоке"));
        }

        [Test]
        public void File_RoundTrip_KeepsFaceAndOrder_OldFilesLoad()
        {
            var level = Wall();
            level.PutClimb(Route("climb_1", 2, (3, 3, 5), (3, 1, 5), (3, 2, 5)));
            var data = VoxelLevelData.From(level);
            Assert.That(data.Format, Is.EqualTo(7));
            Assert.That(data.Climbs[0].Cells, Is.EqualTo(new[] { "3,1,5", "3,2,5", "3,3,5" }), "пишется по порядку дорожки");
            var json = Serializer.Serialize(data);
            var loaded = ((VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData))).ToLevel();
            Assert.That(loaded.Climbs.Select(c => (c.Id, c.Face, c.Holds.Count)), Is.EqualTo(new[] { ("climb_1", 2, 3) }));

            Assert.That(Serializer.Serialize(VoxelLevelData.From(new VoxelLevel())), Does.Not.Contain("Climbs"));
            var v6 = @"{ ""format"": 6, ""name"": ""Old"", ""blocks"": [ ""0,0,0,F,0"" ] }";
            Assert.That(((VoxelLevelData)Serializer.Deserialize(v6, typeof(VoxelLevelData))).ToLevel().Climbs, Is.Empty);
            var editor = @"{ ""format"": 7, ""name"": ""E"", ""blocks"": [], ""climbs"": [ { ""id"": ""climb_1"", ""face"": 1, ""cells"": [ ""0,1,0"", ""0,2,0"" ] } ] }";
            var fromEditor = ((VoxelLevelData)Serializer.Deserialize(editor, typeof(VoxelLevelData))).ToLevel();
            Assert.That((fromEditor.Climbs[0].Face, fromEditor.Climbs[0].Holds[1]), Is.EqualTo((1, new Int3(0, 2, 0))));
        }
        [Test]
        public void ClimbTestMap_RoutesHaveExpectedExits()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            var level = configs.Load<VoxelLevelData>(LevelKeys.VoxelFolder + "/ClimbTest").ToLevel();
            Assert.That(ClimbRules.Problems(level), Is.Empty);
            var up = ClimbRules.Build(level, level.FindClimb("climb_1"));
            Assert.That((up.Start.Kind, up.End.Kind), Is.EqualTo((ClimbExitKind.Ground, ClimbExitKind.Ledge)), "стена на плато");
            var pit = ClimbRules.Build(level, level.FindClimb("climb_2"));
            Assert.That((pit.Start.Kind, pit.Start.Stand, pit.End.Kind, pit.End.Stand),
                Is.EqualTo((ClimbExitKind.Side, new Int3(11, 1, 11), ClimbExitKind.Side, new Int3(17, 1, 11))), "через яму вдоль стены");
        }
    }
}
