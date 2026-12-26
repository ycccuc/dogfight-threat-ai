using System;
using DogfightThreatAI.Core.AI;
using DogfightThreatAI.Core.AI.Config;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;
using NUnit.Framework;

namespace DogfightThreatAI.Tests.EditMode
{
    public sealed class PatrolProfileTests
    {
        static readonly Bounds2D Arena = Bounds2D.Centered(new Vec2(200, 150));
        static readonly AircraftSpec Plane = new AircraftSpec(2, 9, 18, 210, .1f, 8, .35f);
        static readonly WeaponSpec Gun = new WeaponSpec("cannon", .45f, 46, 1.5f, .09f, .85f);

        static PatrolPilot Pilot(PatrolProfile profile) =>
            new PatrolPilot(Arena, Vec2.Zero, new[] { Vec2.Zero, new Vec2(7, 0) }, 1, Plane, Gun, profile);

        [Test]
        public void InvalidSettingsFailBeforeTheFirstDecision()
        {
            var vision = PerceptionSettings.Default;
            var nav = NavigationSettings.Default;
            var combat = EngagementSettings.Default;
            Assert.Throws<ArgumentException>(() => Pilot(default));
            vision.MemorySeconds = float.NaN;
            Assert.Throws<ArgumentOutOfRangeException>(() => new PatrolProfile(vision, nav, combat));
            vision = PerceptionSettings.Default;
            nav.CruiseSpeed = float.PositiveInfinity;
            Assert.Throws<ArgumentOutOfRangeException>(() => new PatrolProfile(vision, nav, combat));
            nav = NavigationSettings.Default;
            combat.MaxAttackDistance = combat.CloseDistance;
            Assert.Throws<ArgumentOutOfRangeException>(() => new PatrolProfile(vision, nav, combat));
        }

        [Test]
        public void PilotsShareSettingsButKeepIndependentMemoryAndFireTimers()
        {
            var combat = EngagementSettings.Default;
            combat.RightShotSpacingSeconds = .5f;
            var profile = new PatrolProfile(PerceptionSettings.Default, NavigationSettings.Default, combat);
            combat.RightShotSpacingSeconds = 5f;
            var first = Pilot(profile);
            var second = Pilot(profile);
            var self = FlightState.At(Vec2.Zero);
            var targets = new FlightState?[] { FlightState.At(new Vec2(8, 0)) };
            Assert.That(first.Decide(self, targets, 2, false, .6f).WantsFire, Is.True);
            Assert.That(second.Perception.Contact, Is.EqualTo(PatrolContact.None));
            Assert.That(second.Decide(self, targets, 2, false, .6f).WantsFire, Is.True);
            Assert.That(first.Decide(self, targets, 2, false, .5f).WantsFire, Is.True);
            Assert.That(second.Decide(self, targets, 2, false, .1f).WantsFire, Is.False);
        }

        [Test]
        public void CustomPredictionTimeChangesBothPursuitAndSearchTransition()
        {
            var nav = NavigationSettings.Default;
            nav.BlindPursuitSeconds = .25f;
            nav.PursuitSpeed = 6f;
            var pilot = Pilot(new PatrolProfile(PerceptionSettings.Default, nav, EngagementSettings.Default));
            var self = FlightState.At(Vec2.Zero);
            var moving = FlightState.At(new Vec2(8, 0));
            moving.Velocity = new Vec2(0, 4);
            pilot.Tick(self, moving, 2, false, .6f);
            var lost = new FlightState?[1];
            var chase = pilot.Decide(self, lost, 2, false, .1f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Chase));
            Assert.That(chase.Motion.MaxSpeed, Is.EqualTo(6f));
            // 目标在 (8, 0)，按每秒 4 个单位向上预测 0.25 秒，到达 (8, 1)。
            float turnWindow = nav.TurnRateDegPerSec * MathF.PI / 180f * nav.TurnResponseSeconds;
            Assert.That(chase.Input.Steer, Is.EqualTo(MathF.Atan2(1f, 8f) / turnWindow).Within(.0001f));
            pilot.Decide(self, lost, 2, false, .2f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Search));
        }

        [TestCase(3f, PatrolContact.None)]
        [TestCase(12f, PatrolContact.Suspicious)]
        public void MissionUsesConfiguredRouteAndHearingRange(float range, PatrolContact expected)
        {
            var perception = PerceptionSettings.Default;
            perception.HearingRange = range;
            var nav = NavigationSettings.Default;
            nav.OuterRouteRatio = .5f;
            var mission = new PatrolMission(Arena, Gun, Plane,
                new[] { new PatrolSector(Vec2.Zero, new Vec2(10, 10), 1) }, 5, 2,
                new PatrolProfile(perception, nav, EngagementSettings.Default));
            var enemy = mission.EnemyFrame(0).Current;
            Assert.That(enemy.Position, Is.EqualTo(new Vec2(5, 0)));
            var behind = FlightState.At(enemy.Position - enemy.Forward * 8f, enemy.Heading + MathF.PI);
            mission.Tick(.02f, new AircraftCombatFrame(behind, behind, .42f, true));
            Assert.That(mission.ContactForPlayer(1), Is.EqualTo(expected));
        }
    }
}
