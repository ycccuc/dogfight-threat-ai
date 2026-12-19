using System;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Input;
using DogfightThreatAI.Core.Math;

namespace DogfightThreatAI.Core.AI
{
    /// <summary>每架敌机独立维护巡逻航点、返航状态和失联搜索进度。</summary>
    internal struct PatrolNavigation
    {
        const float LeashMargin = 48f;
        const float ResumeRadiusRatio = .65f;
        const float WaypointRadius = 2.5f;
        const float SearchRadius = 3f;
        const float TurnResponseSeconds = .23f;
        internal const float BlindPursuitSeconds = 2.6f;

        readonly Bounds2D arena;
        readonly Vec2[] waypoints;
        readonly float leash;
        readonly int side;
        int waypoint;
        int searchLeg;
        bool wasLost;

        internal readonly Vec2 Center;
        internal readonly float Cruise;
        internal readonly float PursuitSpeed;
        internal readonly float TurnRate;
        internal bool Returning { get; private set; }

        internal PatrolNavigation(Bounds2D arena, Vec2 center, Vec2[] waypoints, int side, AircraftSpec aircraft)
        {
            if (waypoints == null || waypoints.Length < 2)
            {
                throw new ArgumentException("At least two patrol points are required.", nameof(waypoints));
            }

            this = default;
            this.arena = arena;
            Center = center;
            this.waypoints = (Vec2[])waypoints.Clone();
            this.side = side;
            float patrolRadius = 0f;
            foreach (Vec2 point in waypoints)
            {
                patrolRadius = MathF.Max(patrolRadius, Vec2.Distance(center, point));
            }
            leash = patrolRadius + LeashMargin;
            TurnRate = MathF.Min(95f, aircraft.TurnRateDegPerSec);
            PursuitSpeed = MathF.Min(aircraft.MaxSpeed, 8.2f);
            Cruise = MathF.Min(PursuitSpeed, 4.4f);
        }

        internal void Update(Vec2 position, PatrolContact contact, bool targetChanged)
        {
            bool lost = contact == PatrolContact.Lost;
            if (lost && (!wasLost || targetChanged))
            {
                searchLeg = 0;
            }
            wasLost = lost;
            Returning = Vec2.Distance(Center, position) > (Returning ? leash * ResumeRadiusRatio : leash);
        }

        internal Vec2 NextWaypoint(Vec2 position)
        {
            if (Vec2.Distance(position, waypoints[waypoint]) <= WaypointRadius)
            {
                waypoint = (waypoint + 1) % waypoints.Length;
            }
            return waypoints[waypoint];
        }

        internal Vec2 Investigate(in FlightState self, Vec2 clue)
        {
            if (Vec2.Distance(clue, self.Position) < SearchRadius)
            {
                clue += new Vec2(-self.Forward.Y, self.Forward.X) * (side * 5f);
            }
            return clue;
        }

        internal Vec2 LastKnownRouteEnd(in FlightState last)
        {
            Vec2 velocity = last.Velocity;
            return last.Position + (velocity.SqrMagnitude > 1f
                ? velocity.Normalized * MathF.Min(velocity.Magnitude, PursuitSpeed)
                : last.Forward * Cruise) * BlindPursuitSeconds;
        }

        internal Vec2 Search(Vec2 position, in FlightState last)
        {
            Vec2 predicted = LastKnownRouteEnd(last);
            Vec2 forward = last.Forward;
            Vec2 lateral = new Vec2(-forward.Y, forward.X) * side;
            Vec2 point = SearchPoint(predicted, forward, lateral);
            if (Vec2.Distance(position, point) < SearchRadius)
            {
                searchLeg = (searchLeg + 1) % 3;
                point = SearchPoint(predicted, forward, lateral);
            }
            return point;
        }

        Vec2 SearchPoint(Vec2 predicted, Vec2 forward, Vec2 lateral)
        {
            if (searchLeg == 1)
            {
                return predicted + lateral * 7f + forward * 6f;
            }
            return searchLeg == 2 ? predicted - lateral * 7f : predicted + forward * 3f;
        }

        internal FlightInput Steer(in FlightState self, Vec2 destination)
        {
            var delta = arena.Clamp(destination) - self.Position;
            float error = delta.SqrMagnitude > .01f
                ? Vec2.NormalizeAngle(delta.AngleRad - self.Heading) : 0f;
            float steer = error / MathF.Max(.1f, TurnRate * MathF.PI / 180f * TurnResponseSeconds);
            return new FlightInput(1f, MathF.Max(-1f, MathF.Min(1f, steer)));
        }
    }
}
