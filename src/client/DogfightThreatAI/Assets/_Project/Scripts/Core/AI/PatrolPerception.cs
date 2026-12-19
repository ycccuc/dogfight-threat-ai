using System;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;

namespace DogfightThreatAI.Core.AI
{
    public enum PatrolContact
    {
        None,
        Suspicious,
        Confirmed,
        Lost
    }

    /// <summary>感知只在视锥内积累确认。失联时保留最后一次确认的飞行状态。</summary>
    public sealed class PatrolPerception
    {
        const float HearingClueSeconds = 3f;
        const float VisualClueSeconds = 1.4f;
        const float ClueCellSize = 4f;
        const float EvidenceAfterLoss = .45f;
        const float EvidenceDecayPerSecond = .8f;

        readonly float range;
        readonly float coneDot;
        readonly float searchSeconds;
        float visualEvidence;
        float memoryRemaining;
        float clueRemaining;

        public PatrolContact Contact { get; private set; }
        public float VisualEvidence => visualEvidence;
        public FlightState LastSeen { get; private set; }
        public Vec2 Clue { get; private set; }
        public float TimeSinceSeen => searchSeconds - memoryRemaining;

        internal static int Priority(PatrolContact contact) => contact == PatrolContact.Confirmed ? 3 :
            contact == PatrolContact.Lost ? 2 : contact == PatrolContact.Suspicious ? 1 : 0;

        public PatrolPerception(float range, float halfAngleDegrees, float searchSeconds)
        {
            if (!(range > 0f) || !(halfAngleDegrees > 0f && halfAngleDegrees < 180f) ||
                !(searchSeconds > 0f))
            {
                throw new ArgumentOutOfRangeException(nameof(range));
            }
            this.range = range;
            coneDot = MathF.Cos(halfAngleDegrees * MathF.PI / 180f);
            this.searchSeconds = searchSeconds;
        }

        // 声音只产生区域线索，不能触发确认或刷新已确认的目标位置。
        public void Hear(Vec2 origin)
        {
            Clue = CoarsePosition(origin);
            clueRemaining = HearingClueSeconds;
            if (Contact == PatrolContact.None)
            {
                Contact = PatrolContact.Suspicious;
            }
        }

        public void Observe(in FlightState self, FlightState? observation, float dt)
        {
            if (observation.HasValue && InSight(self, observation.Value.Position, out float distance, out float dot))
            {
                AccumulateEvidence(distance, dot, dt);
                if (visualEvidence >= 1f || Contact == PatrolContact.Confirmed)
                {
                    LastSeen = observation.Value;
                    memoryRemaining = searchSeconds;
                    Contact = PatrolContact.Confirmed;
                    return;
                }
                Clue = CoarsePosition(observation.Value.Position);
                clueRemaining = VisualClueSeconds;
            }
            else
            {
                // 失联后保留部分证据，重回视锥时仍需确认。
                if (Contact == PatrolContact.Confirmed)
                {
                    visualEvidence = EvidenceAfterLoss;
                }
                visualEvidence = MathF.Max(0f, visualEvidence - dt * EvidenceDecayPerSecond);
            }

            memoryRemaining = MathF.Max(0f, memoryRemaining - dt);
            clueRemaining = MathF.Max(0f, clueRemaining - dt);
            Contact = memoryRemaining > 0f ? PatrolContact.Lost :
                clueRemaining > 0f ? PatrolContact.Suspicious : PatrolContact.None;
        }

        bool InSight(in FlightState self, Vec2 position, out float distance, out float dot)
        {
            var offset = position - self.Position;
            distance = offset.Magnitude;
            dot = 1f;
            if (!(distance <= range))
            {
                return false;
            }
            if (distance > .001f)
            {
                dot = Vec2.Dot(self.Forward, offset / distance);
            }
            return dot >= coneDot;
        }

        void AccumulateEvidence(float distance, float dot, float dt)
        {
            float closeness = 1f - distance / range;
            float alignment = MathF.Min(1f, (dot - coneDot) / (1f - coneDot));
            visualEvidence = MathF.Min(1f, visualEvidence +
                dt * (.65f + 1.65f * closeness + .8f * alignment));
        }

        static float CellCenter(float value) =>
            MathF.Floor(value / ClueCellSize) * ClueCellSize + ClueCellSize * .5f;

        static Vec2 CoarsePosition(Vec2 point) => new Vec2(CellCenter(point.X), CellCenter(point.Y));
    }
}
