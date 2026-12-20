using DogfightThreatAI.Core.Session;
using NUnit.Framework;

namespace DogfightThreatAI.Tests.EditMode
{
    public sealed class RoomSessionTests
    {
        [Test]
        public void RemoteMembersCanStartWithoutConnectionZero()
        {
            var room = new RoomSession();
            room.Join(17);
            room.Join(31);
            room.SetReady(17, true);
            room.SetReady(31, true);
            Assert.That(room.CanStart(17, 2), Is.True);
            Assert.That(room.CanStart(31, 2), Is.False);
            Assert.That(room.CanStart(0, 2), Is.False);
        }

        [Test]
        public void OwnerLeavesDuringRoundAndOldestSurvivorInheritsPermission()
        {
            var room = new RoomSession();
            room.Join(8);
            room.Join(3);
            room.Join(5);
            room.Leave(8);
            Assert.That(room.IsOwner(3), Is.True);
            Assert.That(room.IsOwner(8), Is.False);
            Assert.That(room.IsOwner(5), Is.False);
            room.Join(8);
            Assert.That(room.IsOwner(8), Is.False);
        }

        [Test]
        public void NewMemberAndCancelledReadyPreventStarting()
        {
            var room = new RoomSession();
            room.Join(4);
            room.SetReady(4, true);
            Assert.That(room.CanStart(4, 2), Is.False);
            room.Join(9);
            Assert.That(room.CanStart(4, 2), Is.False);
            room.SetReady(9, true);
            Assert.That(room.CanStart(4, 2), Is.True);
            room.SetReady(4, false);
            Assert.That(room.CanStart(4, 2), Is.False);
        }

        [Test]
        public void ReturningToLobbyRequiresFreshReadyButPreservesOwner()
        {
            var room = new RoomSession();
            room.Join(11);
            room.Join(12);
            room.SetReady(11, true);
            room.SetReady(12, true);
            room.ResetReady();
            Assert.That(room.Owner, Is.EqualTo(11));
            Assert.That(room.Count, Is.EqualTo(2));
            Assert.That(room.ReadyCount, Is.Zero);
            Assert.That(room.CanStart(11, 2), Is.False);
        }

        [Test]
        public void ReconnectingMemberKeepsReadyWithoutTakingBackTransferredOwnership()
        {
            var room = new RoomSession();
            room.Join(11);
            room.Join(12);
            room.SetReady(11, true);
            room.TransferOwner(member => member != 11);

            Assert.That(room.Reconnect(11, 12), Is.False);
            Assert.That(room.Reconnect(11, 23), Is.True);
            Assert.That(room.Owner, Is.EqualTo(12));
            Assert.That(room.IsReady(23), Is.True);
            Assert.That(room.Contains(11), Is.False);
            Assert.That(room.Count, Is.EqualTo(2));
        }

        [Test]
        public void MemberKeepsSelectionAcrossReconnectAndReleasesItOnLeave()
        {
            var room = new RoomSession();
            room.Join(7, 3);
            Assert.That(room.SelectAircraft(7, 5), Is.True);
            Assert.That(room.TryGetMemberNumber(7, out int number), Is.True);
            room.SetReady(7, true);
            room.SetReady(7, true);
            Assert.That(room.Reconnect(7, 9), Is.True);
            Assert.That(room.SelectAircraft(9, 2), Is.False);
            Assert.That(room.TryGetAircraft(7, out _), Is.False);
            Assert.That(room.TryGetAircraft(9, out byte selection), Is.True);
            Assert.That(selection, Is.EqualTo(5));
            Assert.That(room.TryGetMemberNumber(9, out int restored), Is.True);
            Assert.That(restored, Is.EqualTo(number));
            Assert.That(room.ReadyCount, Is.EqualTo(1));
            room.ResetReady();
            Assert.That(room.SelectAircraft(9, 2), Is.True);
            room.SetReady(9, true);
            room.Leave(9);
            Assert.That(room.ReadyCount, Is.Zero);
            Assert.That(room.TryGetAircraft(9, out _), Is.False);
        }

        [Test]
        public void EmptyServerCanAcceptAnotherGroupWithoutOldPermissions()
        {
            var room = new RoomSession();
            room.Join(1);
            room.SetReady(1, true);
            room.Leave(1);
            Assert.That(room.Owner, Is.Null);
            Assert.That(room.ReadyCount, Is.Zero);
            Assert.That(room.SetReady(99, true), Is.False);
            room.Join(7);
            Assert.That(room.Owner, Is.EqualTo(7));
            Assert.That(room.ReadyCount, Is.Zero);
            Assert.That(room.Join(7), Is.False);
            Assert.That(room.Count, Is.EqualTo(1));
            room.Clear();
            Assert.That(room.Owner, Is.Null);
        }

        [Test]
        public void BattleSeatsFollowMembersUntilReturnToLobby()
        {
            var room = new RoomSession();
            room.Join(35);
            room.Join(0);
            room.Join(8);
            room.SetReady(35, true);
            room.BeginBattle();
            Assert.That(room.Owner, Is.EqualTo(35));
            Assert.That(room.BattleSeatOf(0), Is.EqualTo(1));
            room.Leave(0);
            room.TransferOwner(id => id == 8);
            Assert.That(room.Reconnect(8, 42), Is.True);
            Assert.That(room.BattleSeatCount, Is.EqualTo(3));
            Assert.That(room.TryGetBattleConnection(1, out _), Is.False);
            Assert.That(room.TryGetBattleConnection(2, out int id), Is.True);
            Assert.That(id, Is.EqualTo(42));
            Assert.That(room.BattleSeatOf(35), Is.EqualTo(3));
            Assert.That(room.BattleSeatOf(8), Is.Zero);
            room.EndBattle();
            Assert.That(room.BattleSeatCount, Is.Zero);
            Assert.That(room.BattleSeatOf(35), Is.Zero);
            Assert.That(room.ReadyCount, Is.Zero);
            room.BeginBattle();
            Assert.That(room.BattleSeatOf(35), Is.EqualTo(1));
            room.Clear();
            Assert.That(room.BattleSeatCount, Is.Zero);
        }
    }
}
