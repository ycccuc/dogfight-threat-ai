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
    public sealed class PatrolHearingTests
    {
        const float Step = .02f;
        static readonly int ClueSteps = (int)MathF.Ceiling(PerceptionSettings.Default.HearingClueSeconds / Step);
        static readonly AircraftCombatFrame Far = Frame(FlightState.At(new Vec2(-80, -80)));

        static PatrolMission Mission(int players = 2, float hearingRange = 14f)
        {
            var perception = PerceptionSettings.Default;
            perception.HearingRange = hearingRange;
            return new PatrolMission(Bounds2D.Centered(new Vec2(200, 150)),
                new WeaponSpec("cannon", .45f, 46f, 1.5f, .09f, .85f),
                new AircraftSpec(2, 9, 18, 210, .1f, 8, .35f),
                new[] { new PatrolSector(Vec2.Zero, new Vec2(10, 10), 1) }, 5, 3,
                new PatrolProfile(perception, NavigationSettings.Default, EngagementSettings.Default),
                playerCount: players);
        }

        static AircraftCombatFrame Frame(FlightState state, bool fire = false) =>
            new AircraftCombatFrame(state, state, .42f, fire);

        static AircraftCombatFrame FireBehind(FlightState enemy, float distance = 8f) =>
            Frame(FlightState.At(enemy.Position - enemy.Forward * distance, enemy.Heading + MathF.PI), true);

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        public void OnlyShooterBecomesSuspiciousAndInvestigationStartsOnNextStep(int shooter)
        {
            int players = Math.Max(2, shooter);
            var mission = Mission(players);
            var frames = new AircraftCombatFrame[players];
            for (int i = 0; i < players; i++)
            {
                frames[i] = Far;
            }
            frames[shooter - 1] = FireBehind(mission.EnemyFrame(0).Current);
            mission.TickTeam(Step, frames);
            Assert.That(mission.Combat.Fired.Count, Is.EqualTo(1));
            Assert.That(mission.Combat.Fired[0].OwnerId, Is.EqualTo(shooter));
            for (int seat = 1; seat <= players; seat++)
            {
                var expected = seat == shooter ? PatrolContact.Suspicious : PatrolContact.None;
                Assert.That(mission.EnemyContactFor(0, seat), Is.EqualTo(expected), $"seat {seat}");
                Assert.That(mission.ContactForPlayer(seat), Is.EqualTo(expected));
            }
            Assert.That(mission.EnemyContact(0), Is.EqualTo(PatrolContact.Suspicious));
            Assert.That(mission.EnemyBehavior(0), Is.EqualTo(PatrolBehavior.Patrol));
            frames[shooter - 1] = Far;
            mission.TickTeam(Step, frames);
            Assert.That(mission.EnemyBehavior(0), Is.EqualTo(PatrolBehavior.Investigate));
            Assert.That(mission.EnemyFrame(0).Fire, Is.False);
            for (int i = 0; i < ClueSteps; i++)
            {
                mission.TickTeam(Step, frames);
            }
            Assert.That(mission.ContactForPlayer(shooter), Is.EqualTo(PatrolContact.None));
            Assert.That(mission.EnemyBehavior(0), Is.EqualTo(PatrolBehavior.Patrol));
        }

        [Test]
        public void LaterShotDoesNotExtendAnotherPlayersClue()
        {
            var mission = Mission();
            var quiet = new[] { Far, Far };
            mission.TickTeam(Step, new[] { FireBehind(mission.EnemyFrame(0).Current), Far });
            for (int i = 0; i < ClueSteps / 2; i++)
            {
                mission.TickTeam(Step, quiet);
            }
            mission.TickTeam(Step, new[] { Far, FireBehind(mission.EnemyFrame(0).Current) });
            for (int i = 0; i < ClueSteps / 2; i++)
            {
                mission.TickTeam(Step, quiet);
            }
            Assert.That(mission.ContactForPlayer(1), Is.EqualTo(PatrolContact.None));
            Assert.That(mission.ContactForPlayer(2), Is.EqualTo(PatrolContact.Suspicious));
        }

        [Test]
        public void HearingLostTargetNeverRefreshesVisualEvidenceOrLastSeen()
        {
            var sensor = new PatrolPerception(27f, 57f, 11f);
            var self = FlightState.At(Vec2.Zero);
            var last = FlightState.At(new Vec2(8, 0));
            sensor.Observe(self, last, .6f);
            sensor.Observe(self, null, .5f);
            var evidence = sensor.VisualEvidence;
            sensor.Hear(new Vec2(-9, 5));
            Assert.That(sensor.Contact, Is.EqualTo(PatrolContact.Lost));
            Assert.That(sensor.LastSeen, Is.EqualTo(last));
            Assert.That(sensor.TimeSinceSeen, Is.EqualTo(.5f));
            Assert.That(sensor.VisualEvidence, Is.EqualTo(evidence));
            Assert.That(sensor.Clue, Is.EqualTo(new Vec2(-10, 6)));
        }

        [Test]
        public void ConcurrentShotsRespectEachOwnersRangeAndLeaveEmptySeatAlone()
        {
            var mission = Mission(4);
            var enemy = mission.EnemyFrame(0).Current;
            mission.Combat.Forfeit(1);
            mission.TickTeam(Step, new[] { Far, FireBehind(enemy, 5), FireBehind(enemy, 9), FireBehind(enemy, 25) });
            Assert.That(mission.Combat.Fired.Count, Is.EqualTo(3));
            Assert.That(mission.ContactForPlayer(1), Is.EqualTo(PatrolContact.None));
            Assert.That(mission.ContactForPlayer(2), Is.EqualTo(PatrolContact.Suspicious));
            Assert.That(mission.ContactForPlayer(3), Is.EqualTo(PatrolContact.Suspicious));
            Assert.That(mission.ContactForPlayer(4), Is.EqualTo(PatrolContact.None));
        }

        [Test]
        public void HearingAnotherPlayerDoesNotReplaceConfirmedContactOrItsMemory()
        {
            var mission = Mission();
            for (int i = 0; i < 30; i++)
            {
                var enemy = mission.EnemyFrame(0).Current;
                var visible = Frame(FlightState.At(enemy.Position + enemy.Forward * 10f));
                mission.TickTeam(Step, new[] { visible, i == 29 ? FireBehind(enemy) : Far });
            }
            Assert.That(mission.ContactForPlayer(1), Is.EqualTo(PatrolContact.Confirmed));
            Assert.That(mission.ContactForPlayer(2), Is.EqualTo(PatrolContact.Suspicious));
            mission.TickTeam(Step, new[] { Far, Far });
            Assert.That(mission.EnemyContact(0), Is.EqualTo(PatrolContact.Lost));
            Assert.That(mission.EnemyBehavior(0), Is.EqualTo(PatrolBehavior.Chase));
            Assert.That(mission.EnemyFrame(0).Fire, Is.False);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void ImpactDirectionAloneDoesNotIdentifyAnArbitraryTeammate(int players)
        {
            var mission = Mission(players, hearingRange: 1f);
            var enemy = mission.EnemyFrame(0).Current;
            var frames = new AircraftCombatFrame[players];
            frames[0] = Far;
            frames[players - 1] = Frame(FlightState.At(enemy.Position - enemy.Forward * 2f, enemy.Heading), true);
            mission.TickTeam(Step, frames);
            Assert.That(mission.EnemyContact(0), Is.EqualTo(PatrolContact.None));
            frames[players - 1] = Far;
            mission.TickTeam(Step, frames);
            Assert.That(mission.EnemyHealth(0), Is.EqualTo(2));
            Assert.That(mission.EnemyContact(0), Is.EqualTo(PatrolContact.Suspicious));
            for (int seat = 1; seat <= players; seat++)
            {
                Assert.That(mission.ContactForPlayer(seat),
                    Is.EqualTo(players == 1 ? PatrolContact.Suspicious : PatrolContact.None));
            }
            mission.TickTeam(Step, frames);
            Assert.That(mission.EnemyBehavior(0), Is.EqualTo(PatrolBehavior.Investigate));
            for (int i = 0; i < ClueSteps; i++)
            {
                mission.TickTeam(Step, frames);
            }
            Assert.That(mission.EnemyContact(0), Is.EqualTo(PatrolContact.None));
        }
    }
}
