using System.Collections.Generic;

namespace DogfightThreatAI.Core.Session
{
    /// <summary>收发两端使用相同的文本规则，发送间隔只由服务端按会话时间判定。</summary>
    public sealed class RoomChatPolicy
    {
        public const int CharacterLimit = 120;
        private const double IntervalSeconds = .75;
        private readonly Dictionary<int, double> nextTimes = new Dictionary<int, double>();

        public bool TryAccept(int sender, string message, double now, out string text)
        {
            text = null;
            if (nextTimes.TryGetValue(sender, out double next) && now < next)
            {
                return false;
            }
            // 无效消息也消耗一次发送机会。
            nextTimes[sender] = now + IntervalSeconds;
            return TryNormalize(message, out text);
        }

        public void Forget(int sender) => nextTimes.Remove(sender);

        public void Reconnect(int previous, int current)
        {
            if (nextTimes.TryGetValue(previous, out double next))
            {
                nextTimes.Remove(previous);
                nextTimes[current] = next;
            }
        }

        public static bool TryNormalize(string message, out string text)
        {
            text = null;
            if (message == null || message.Length > CharacterLimit)
            {
                return false;
            }
            foreach (char character in message)
            {
                if (char.IsControl(character) || character == '\u2028' || character == '\u2029')
                {
                    return false;
                }
            }
            text = message.Trim();
            return text.Length > 0;
        }
    }
}
