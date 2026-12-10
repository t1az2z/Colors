using System.Linq;
using ColorsAction.Level;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Зоны среза перекрытий (формат 6, раздел cutZones; Docs/Floors.html).</summary>
    public class CutZoneTests
    {
        private static readonly NewtonsoftConfigSerializer Serializer = new NewtonsoftConfigSerializer();

        private static CutZone Zone(string id, int from, int to, int? height, params (int x, int z)[] cells)
        {
            var z = new CutZone { Id = id, FloorFrom = from, FloorTo = to, HeightAbove = height };
            foreach (var c in cells)
                z.Cells.Add(new Column(c.x, c.z));
            return z;
        }

        [Test]
        public void At_MatchesColumnAndFloorRange()
        {
            var cave = Zone("cut_1", 1, 1, 1, (10, 10), (11, 10));
            var zones = new[] { cave };
            Assert.That(CutZones.At(zones, 10.5f, 10.9f, 1), Is.SameAs(cave));
            Assert.That(CutZones.At(zones, 11.2f, 10.1f, 1), Is.SameAs(cave));
            Assert.That(CutZones.At(zones, 10.5f, 10.5f, 5), Is.Null, "на холме над пещерой — не в зоне");
            Assert.That(CutZones.At(zones, 12.5f, 10.5f, 1), Is.Null, "соседний столбец");
            Assert.That(CutZones.At(null, 10.5f, 10.5f, 1), Is.Null);
        }

        [Test]
        public void At_FirstZoneWins()
        {
            var a = Zone("cut_1", 0, 3, 1, (0, 0));
            var b = Zone("cut_2", 2, 6, 2, (0, 0));
            Assert.That(CutZones.At(new[] { a, b }, 0.5f, 0.5f, 2), Is.SameAs(a));
            Assert.That(CutZones.At(new[] { a, b }, 0.5f, 0.5f, 5), Is.SameAs(b));
        }

        [Test]
        public void File_RoundTrip_KeepsRangeHeightAndCells()
        {
            var level = new VoxelLevel();
            level.PutCutZone(Zone("cut_2", 1, 2, 1, (3, 3), (4, 3), (4, 4)));
            level.PutCutZone(Zone("cut_1", 5, 5, null, (0, 0)));
            var data = VoxelLevelData.From(level);
            Assert.That(data.Format, Is.EqualTo(VoxelLevelData.CurrentFormat));
            Assert.That(data.CutZones[0].Cells, Is.EqualTo(new[] { "3,3,2", "4,4,1" }));
            var json = Serializer.Serialize(data);
            var loaded = ((VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData))).ToLevel();
            Assert.That(loaded.CutZones.Select(z => (z.Id, z.FloorFrom, z.FloorTo, z.HeightAbove, z.Cells.Count)),
                Is.EqualTo(new[] { ("cut_2", 1, 2, (int?)1, 3), ("cut_1", 5, 5, (int?)null, 1) }));
        }

        [Test]
        public void File_NoCutZones_SectionNotWritten_OldFilesLoad()
        {
            var json = Serializer.Serialize(VoxelLevelData.From(new VoxelLevel()));
            Assert.That(json, Does.Not.Contain("CutZones"));
            var v5 = @"{ ""format"": 5, ""name"": ""Old"", ""blocks"": [ ""0,0,0,F,0,,grass"" ] }";
            var level = ((VoxelLevelData)Serializer.Deserialize(v5, typeof(VoxelLevelData))).ToLevel();
            Assert.That(level.CutZones, Is.Empty);
        }

        [Test]
        public void File_ReadsEditorJson()
        {
            var json = @"{ ""format"": 6, ""name"": ""C"", ""blocks"": [],
  ""cutZones"": [ { ""id"": ""cut_1"", ""floorFrom"": 1, ""floorTo"": 1, ""heightAbove"": 1, ""cells"": [ ""0,0,4"" ] },
                  { ""id"": ""cut_2"", ""floorFrom"": 5, ""floorTo"": 6, ""cells"": [ ""9,9"" ] } ] }";
            var level = ((VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData))).ToLevel();
            Assert.That(level.CutZones.Count, Is.EqualTo(2));
            Assert.That(level.CutZones[0].Cells.Count, Is.EqualTo(4));
            Assert.That(level.CutZones[1].HeightAbove, Is.Null, "нет поля — высота из конфига");
            Assert.That(level.CutZones[1].Contains(new Column(9, 9), 6), Is.True);
        }

        [Test]
        public void Problems_OverlapOnlyWithIntersectingFloors()
        {
            var level = new VoxelLevel();
            level.PutCutZone(Zone("cut_1", 1, 1, 1, (0, 0), (1, 0)));
            level.PutCutZone(Zone("cut_2", 5, 5, 1, (0, 0)));
            Assert.That(CutZones.Problems(level), Is.Empty, "пещера и холм над ней — разные полы");
            level.PutCutZone(Zone("cut_3", 0, 2, 1, (1, 0)));
            level.PutCutZone(Zone("cut_4", 3, 2, 0));
            var problems = CutZones.Problems(level);
            Assert.That(problems, Has.Some.Contains("cut_1 и cut_3 пересекаются: 1"));
            Assert.That(problems, Has.Some.Contains("cut_4: нет клеток"));
            Assert.That(problems, Has.Some.Contains("cut_4: пол от 3 выше"));
            Assert.That(problems, Has.Some.Contains("cut_4: высота среза 0"));
        }
    }
}
