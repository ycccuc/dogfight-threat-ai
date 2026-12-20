using DogfightThreatAI.Core.AI;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;
using NUnit.Framework;

namespace DogfightThreatAI.Tests
{
    public sealed class PatrolPilotTests
    {
        static PatrolPilot CreatePilot(int side = 1, int players = 1)
        {
            return new PatrolPilot(new Bounds2D(new Vec2(-100, -100), new Vec2(100, 100)),
                Vec2.Zero, new[] { Vec2.Zero, new Vec2(7, 0) }, side,
                new AircraftSpec(2, 9, 18, 210, .1f, 8, .35f),
                new WeaponSpec("cannon", .45f, 46, 1.5f, .09f, .85f), 27, 57, players);
        }

        [Test]
        public void EqualPriorityKeepsCurrentTargetUntilAnotherContactOutranksIt()
        {
            var pilot = CreatePilot(players: 2);
            var self = FlightState.At(Vec2.Zero);
            var slots = new FlightState?[] { null, FlightState.At(new Vec2(10, 0)) };
            pilot.Decide(self, slots, 2, false, .6f);
            var selected = pilot.Perception;
            slots[0] = FlightState.At(new Vec2(8, 0));
            pilot.Decide(self, slots, 2, false, .6f);
            Assert.That(pilot.ContactFor(0), Is.EqualTo(PatrolContact.Confirmed));
            Assert.That(pilot.Perception, Is.SameAs(selected));

            slots[1] = null;
            pilot.Decide(self, slots, 2, false, .02f);
            Assert.That(selected.Contact, Is.EqualTo(PatrolContact.Lost));
            Assert.That(pilot.Perception.LastSeen.Position, Is.EqualTo(new Vec2(8, 0)));
        }

        [TestCase(-1, true)]
        [TestCase(1, false)]
        public void AttackContinuesBetweenShotsWithIndependentCadence(int side, bool secondShot)
        {
            var pilot = CreatePilot(side);
            var self = FlightState.At(Vec2.Zero);
            var slots = new FlightState?[] { FlightState.At(new Vec2(8, 0)) };
            Assert.That(pilot.Decide(self, slots, 2, false, .6f).WantsFire, Is.True);
            Assert.That(pilot.Decide(self, slots, 2, false, 1f).WantsFire, Is.False);
            var command = pilot.Decide(self, slots, 2, false, .3f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Attack));
            Assert.That(command.WantsFire, Is.EqualTo(secondShot));
            Assert.That(command.Motion.MaxSpeed, Is.EqualTo(8.2f * .86f));
            Assert.That(command.Input.Steer, Is.Zero);
        }

        [Test]
        public void ReturnTakesPriorityAndUsesASmallerRadiusToResumePatrol()
        {
            var pilot = CreatePilot();
            var slots = new FlightState?[1];
            pilot.Decide(FlightState.At(new Vec2(56, 0)), slots, 1, true, .02f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Return));
            pilot.Decide(FlightState.At(new Vec2(40, 0)), slots, 1, false, .02f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Return));
            pilot.Decide(FlightState.At(new Vec2(35, 0)), slots, 1, false, .02f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Patrol));
        }

        [Test]
        public void RetreatKeepsItsDestinationThenRespectsCooldown()
        {
            var pilot = CreatePilot();
            var slots = new FlightState?[1];
            var first = pilot.Decide(FlightState.At(Vec2.Zero), slots, 1, true, .02f);
            Assert.That(first.Input.Steer, Is.Positive);
            var next = pilot.Decide(FlightState.At(new Vec2(0, 6)), slots, 1, false, 1f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Retreat));
            Assert.That(next.Input.Steer, Is.Negative);
            pilot.Decide(FlightState.At(Vec2.Zero), slots, 1, true, 1f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Patrol));
            pilot.Decide(FlightState.At(Vec2.Zero), slots, 1, true, 5f);
            Assert.That(pilot.Behavior, Is.EqualTo(PatrolBehavior.Retreat));
        }
    }
}
