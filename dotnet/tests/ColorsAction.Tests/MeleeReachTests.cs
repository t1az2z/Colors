using ColorsAction.Combat;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Досягаемость удара ближнего боя по высоте: соседняя ступень — да, 2–3 блока — нет.</summary>
    public sealed class MeleeReachTests
    {
        [TestCase(0f, true)]
        [TestCase(1f, true)]
        [TestCase(-1f, true)]
        [TestCase(2f, false)]
        [TestCase(-2f, false)]
        [TestCase(3f, false)]
        [TestCase(-3f, false)]
        public void CubeVsCube(float rise, bool reaches)
        {
            Assert.That(MeleeReach.VerticalOverlap(0f, 1f, rise, rise + 1f), Is.EqualTo(reaches));
        }

        [Test]
        public void BigEnemyBelowStillReachesWithItsBody()
        {
            // Элита 2 м стоит на 2 блока ниже игрока: макушка на уровне его ног — достаёт.
            Assert.That(MeleeReach.VerticalOverlap(0f, 2f, 2f, 3f), Is.True);
            // А на 3 блока ниже — уже нет.
            Assert.That(MeleeReach.VerticalOverlap(0f, 2f, 3f, 4f), Is.False);
        }

        [Test]
        public void SightRaysStayInsideBodies()
        {
            MeleeReach.SightHeights(0f, 1f, 1f, 2f, out var lowFrom, out var lowTo, out var highFrom, out var highTo);
            Assert.That(lowFrom, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(lowTo, Is.InRange(1f, 2f));
            // Цель на ступень выше: высокий луч идёт над краем уступа (выше 1 м) и не выше макушки + запас.
            Assert.That(highFrom, Is.GreaterThan(1f));
            Assert.That(highFrom, Is.LessThanOrEqualTo(1f + MeleeReach.Margin));
            Assert.That(highTo, Is.InRange(1f, 2f));
        }

        [Test]
        public void SameLevelRaysAreLevel()
        {
            MeleeReach.SightHeights(0f, 1f, 0f, 1f, out var lowFrom, out var lowTo, out var highFrom, out var highTo);
            Assert.That(lowTo, Is.EqualTo(lowFrom).Within(1e-4f));
            Assert.That(highTo, Is.EqualTo(highFrom).Within(1e-4f));
        }
    }
}
