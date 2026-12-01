using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Столбы оград (<see cref="PropConfig.Post"/>, <see cref="PropBoxes"/>): по столбу на конец отрезка, общий столб
    /// на стыке и на углу, на углу — на пересечении осей (закрывает щель между двумя оградами).
    /// </summary>
    public class FencePostTests
    {
        private static readonly Dictionary<string, PropConfig> Catalog = Make();

        private static Dictionary<string, PropConfig> Make()
        {
            var fence = new PropConfig { Id = "fence", Blocking = true, Size = "1,0.25,1", Post = "fence_post" };
            var post = new PropConfig { Id = "fence_post", Blocking = true, Size = "0.25,0.25,1", Hidden = true };
            fence.OnConfigLoaded();
            post.OnConfigLoaded();
            return new Dictionary<string, PropConfig> { ["fence"] = fence, ["fence_post"] = post };
        }

        private static VoxelLevel Level(params LevelProp[] props)
        {
            var blocks = new List<KeyValuePair<Int3, Block>>();
            for (int x = 0; x < 8; x++)
            for (int z = 0; z < 8; z++)
                blocks.Add(new KeyValuePair<Int3, Block>(new Int3(x, -1, z), Block.Cube()));
            var level = new VoxelLevel();
            level.Reset("t", blocks, new Floor[0], new LevelObject[0], new InteractionPoint[0], props);
            return level;
        }

        private static LevelProp Fence(string id, int x, int z, float ox, float oz, float yaw) =>
            new LevelProp { Id = id, Type = "fence", Cell = new Int3(x, 0, z), OffsetX = ox, OffsetZ = oz, Yaw = yaw };

        private static List<PropBox> Posts(VoxelLevel level) =>
            PropBoxes.Build(level, Catalog).Where(b => b.Type == "fence_post").ToList();

        [Test]
        public void StraightLine_OnePostPerJoint()
        {
            var posts = Posts(Level(Fence("a", 2, 2, 0f, -0.5f, 0f), Fence("b", 3, 2, 0f, -0.5f, 0f), Fence("c", 4, 2, 0f, -0.5f, 0f)));
            Assert.That(posts.Select(p => p.CenterX).OrderBy(x => x), Is.EqualTo(new[] { 2f, 3f, 4f, 5f }).Within(1e-4f));
            Assert.That(posts.All(p => System.Math.Abs(p.CenterZ - 2f) < 1e-4f), "на оси ограды");
            Assert.That(posts.All(p => p.Blocking && p.Base == 0f && p.Size.H == 1f));
        }

        [Test]
        public void CornerOnCellBorders_SharedPostAtTheCorner()
        {
            // вдоль X по z = 2 (клетки 2, 3) и вдоль Z по x = 2 (клетки z 2, 3) — сходятся в точке (2, 2)
            var level = Level(Fence("a", 2, 2, 0f, -0.5f, 0f), Fence("b", 3, 2, 0f, -0.5f, 0f),
                Fence("c", 2, 2, -0.5f, 0f, 90f), Fence("d", 2, 3, -0.5f, 0f, 90f));
            var posts = Posts(level);
            Assert.That(posts.Count, Is.EqualTo(5), "угол, два стыка и два свободных конца");
            var corner = posts.Single(p => p.CenterX < 2.1f && p.CenterZ < 2.1f);
            Assert.That(corner.CenterX, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(corner.CenterZ, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(corner.Covers(2f - 0.1f, 2f - 0.1f), "наружный уголок между оградами закрыт");
        }

        [Test]
        public void CornerInsideCells_PostOnAxesCrossing()
        {
            // обе ограды у края клетки (2, 2) внутри неё: оси z = 2.25 и x = 2.25 (сдвиг 0.25 — шаг сетки реквизита)
            var level = Level(Fence("a", 2, 2, 0f, -0.25f, 0f), Fence("c", 2, 2, -0.25f, 0f, 90f));
            var corner = Posts(level).Single(p => p.CenterX < 2.4f && p.CenterZ < 2.4f);
            Assert.That(corner.CenterX, Is.EqualTo(2.25f).Within(1e-4f));
            Assert.That(corner.CenterZ, Is.EqualTo(2.25f).Within(1e-4f));
        }

        [Test]
        public void TwoFencesShareTheCornerCell_ButNotTheSamePlace()
        {
            var corner = Level(Fence("a", 2, 2, 0f, -0.5f, 0f), Fence("c", 2, 2, -0.5f, 0f, 90f));
            Assert.That(PropRules.Problems(corner, null, Catalog), Is.Empty, "угол двух оград в одной клетке — можно");
            var twice = Level(Fence("a", 2, 2, 0f, -0.5f, 0f), Fence("b", 2, 2, 0f, -0.5f, 0f));
            Assert.That(PropRules.Problems(twice, null, Catalog), Has.Count.EqualTo(1), "ограда на ограде — предупреждение");
        }

        [Test]
        public void PostsAreNotInTheMapAndOtherPropsHaveNone()
        {
            var level = Level(Fence("a", 2, 2, 0f, -0.5f, 0f));
            Assert.That(level.Props.Count, Is.EqualTo(1));
            Assert.That(PropBoxes.Build(level, Catalog).Count, Is.EqualTo(3));
            Assert.That(PropBoxes.Build(level, null).Count, Is.EqualTo(1), "без каталога столбов нет");
        }
    }
}
