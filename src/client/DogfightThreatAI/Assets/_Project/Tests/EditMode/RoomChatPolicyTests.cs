using DogfightThreatAI.Core.Session;
using NUnit.Framework;

namespace DogfightThreatAI.Tests.EditMode
{
    public sealed class RoomChatPolicyTests
    {
        [Test]
        public void ThrottleFollowsReconnectAndCountsRejectedMessages()
        {
            var chat = new RoomChatPolicy();
            Assert.That(chat.TryAccept(1, "\n", 0, out _), Is.False);
            Assert.That(chat.TryAccept(2, " hello ", 0, out var text), Is.True);
            Assert.That(text, Is.EqualTo("hello"));
            chat.Reconnect(1, 8);
            Assert.That(chat.TryAccept(8, "hi", .74, out _), Is.False);
            Assert.That(chat.TryAccept(8, "hi", .75, out _), Is.True);
            chat.Forget(8);
            Assert.That(chat.TryAccept(8, "hi", .76, out _), Is.True);
        }

        [Test]
        public void SingleLineLimitAppliesBeforeTrimming()
        {
            string limit = new string('x', RoomChatPolicy.CharacterLimit);
            Assert.That(RoomChatPolicy.TryNormalize(limit, out _), Is.True);
            Assert.That(RoomChatPolicy.TryNormalize(limit + " ", out _), Is.False);
            Assert.That(RoomChatPolicy.TryNormalize("a\u2028b", out _), Is.False);
            Assert.That(RoomChatPolicy.TryNormalize("   ", out _), Is.False);
        }
    }
}
