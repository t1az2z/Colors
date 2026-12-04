using System.Collections.Generic;
using ColorsAction.Combat;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    public class LockOnTests
    {
        [Test]
        public void Pick_TakesNearestToPlayer_RegardlessOfView()
        {
            // Цель сзади на 3 м ближе цели впереди на 4 м — она и берётся.
            var c = new List<LockOnCandidate> { new LockOnCandidate(0, 4), new LockOnCandidate(0, -3) };
            Assert.That(LockOnRules.Pick(0, 0, c, 12), Is.EqualTo(1));
        }

        [Test]
        public void Pick_IgnoresTargetsOutOfRange()
        {
            var c = new List<LockOnCandidate> { new LockOnCandidate(0, 20) };
            Assert.That(LockOnRules.Pick(0, 0, c, 12), Is.EqualTo(-1));
        }

        [Test]
        public void SwitchToward_TakesNearestToCurrentTargetInInputDirection()
        {
            // Текущая — (0, 5). Справа от неё (5, 5) и (9, 5), впереди (0, 9), сзади-слева (-3, 2).
            var c = new List<LockOnCandidate>
            {
                new LockOnCandidate(0, 5),
                new LockOnCandidate(5, 5),
                new LockOnCandidate(9, 5),
                new LockOnCandidate(0, 9),
                new LockOnCandidate(-3, 2)
            };
            Assert.That(LockOnRules.SwitchToward(0, 0, 0, c, 1, 0, 12, 60), Is.EqualTo(1), "right: the nearer of the two");
            Assert.That(LockOnRules.SwitchToward(0, 0, 0, c, 0, 1, 12, 60), Is.EqualTo(3), "up (away from the camera)");
            Assert.That(LockOnRules.SwitchToward(0, 0, 0, c, -1, -1, 12, 60), Is.EqualTo(4), "diagonal down-left");
            Assert.That(LockOnRules.SwitchToward(0, 0, 0, c, 0, 0, 12, 60), Is.EqualTo(-1), "no input");
        }

        [Test]
        public void SwitchToward_WidensToHalfPlane_AndIgnoresOutOfRange()
        {
            // Текущая — (0, 5). Справа почти вбок, но чуть вперёд под 80° от направления «вправо» нет —
            // единственная другая цель под 70°: в конусе ±60° её нет, в полуплоскости есть.
            var c = new List<LockOnCandidate>
            {
                new LockOnCandidate(0, 5),
                new LockOnCandidate(1.03f, 7.82f),
                new LockOnCandidate(-30, 5)
            };
            Assert.That(LockOnRules.SwitchToward(0, 0, 0, c, 1, 0, 12, 60), Is.EqualTo(1), "70° off: taken by the half-plane");
            Assert.That(LockOnRules.SwitchToward(0, 0, 0, c, -1, 0, 12, 60), Is.EqualTo(-1), "left one is out of range");
            Assert.That(LockOnRules.SwitchToward(0, 0, 0, c, 0, -1, 12, 60), Is.EqualTo(-1), "nothing behind");
        }
    }
}
