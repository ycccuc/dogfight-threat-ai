using System;
using DogfightThreatAI.Core.AI.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;

namespace DogfightThreatAI.Core.AI
{
    /// <summary>一架巡逻机的感知记录。玩家索引从零开始，始终与输入槽位对应。</summary>
    internal struct PatrolContacts
    {
        readonly PatrolPerception[] players;
        readonly PatrolPerception anonymousImpact;
        readonly float hearingRangeSquared;
        readonly float impactClueDistance;
        PatrolPerception selected;

        // 有玩家线索时优先处理它，匿名受击只引导调查，不计入任何玩家的警戒提示。
        internal PatrolPerception Current =>
            selected.Contact == PatrolContact.None && anonymousImpact?.Contact == PatrolContact.Suspicious
                ? anonymousImpact : selected;

        internal PatrolContacts(int playerCount, PerceptionSettings settings)
        {
            if (playerCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(playerCount));
            }
            players = new PatrolPerception[playerCount];
            for (int i = 0; i < playerCount; i++)
            {
                players[i] = new PatrolPerception(settings);
            }
            selected = players[0];
            anonymousImpact = playerCount > 1 ? new PatrolPerception(settings) : null;
            hearingRangeSquared = settings.HearingRange * settings.HearingRange;
            impactClueDistance = settings.ImpactClueDistance;
        }

        internal PatrolContact ContactFor(int playerIndex) => players[playerIndex].Contact;

        internal void HearShot(int playerIndex, Vec2 listener, Vec2 origin)
        {
            if ((listener - origin).SqrMagnitude <= hearingRangeSquared)
            {
                var shooter = players[playerIndex];
                shooter.Hear(origin);
                if (selected.Contact == PatrolContact.None)
                {
                    selected = shooter;
                }
            }
        }

        internal void HearImpact(Vec2 position, Vec2 direction)
        {
            // 战斗结算只提供来袭方向。单人任务沿用唯一玩家的记录。
            var contact = anonymousImpact ?? players[0];
            contact.Hear(position + direction * impactClueDistance);
        }

        internal void ObserveSelected(in FlightState self, in FlightState target, float dt)
        {
            selected.Observe(self, target, dt);
            anonymousImpact?.AdvanceMemory(dt);
        }

        internal bool Observe(in FlightState self, ReadOnlySpan<FlightState?> targets, float dt)
        {
            if (targets.Length != players.Length)
            {
                throw new ArgumentException("One target slot per player is required.", nameof(targets));
            }
            for (int i = 0; i < players.Length; i++)
            {
                players[i].Observe(self, targets[i], dt);
            }
            anonymousImpact?.AdvanceMemory(dt);

            // 所有席位都完成本步观测后再比较，同级保留当前目标。
            var previous = selected;
            foreach (var candidate in players)
            {
                if (PatrolPerception.Priority(candidate.Contact) > PatrolPerception.Priority(selected.Contact))
                {
                    selected = candidate;
                }
            }
            return selected != previous;
        }
    }
}
