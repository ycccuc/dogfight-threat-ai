using System;
using DogfightThreatAI.Core.AI.BehaviorTree;
using DogfightThreatAI.Core.AI.Config;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Input;
using DogfightThreatAI.Core.Math;

namespace DogfightThreatAI.Core.AI
{
    public enum PatrolBehavior
    {
        Patrol,
        Investigate,
        Search,
        Chase,
        Attack,
        Retreat,
        Return
    }

    /// <summary>由感知驱动的巡逻驾驶员，只输出飞行和开火意图。</summary>
    public sealed class PatrolPilot : IPilot
    {
        readonly float attackSpeedRatio;
        readonly IBehaviorNode<PatrolPilot> tree;
        PatrolContacts contacts;
        PatrolNavigation navigation;
        PatrolEngagement engagement;
        FlightState self;
        Vec2 destination;
        float speed;

        public PatrolPerception Perception => contacts.Current;
        public PatrolContact ContactFor(int playerIndex) => contacts.ContactFor(playerIndex);
        public PatrolBehavior Behavior { get; private set; }
        public bool WantsFire { get; private set; }
        public FlightMotionCommand Motion => FlightMotionCommand.SpeedOverride(speed, navigation.TurnRate);

        bool HasTarget => Perception.Contact == PatrolContact.Confirmed;
        FlightState? ConfirmedTarget => HasTarget ? Perception.LastSeen : (FlightState?)null;

        public PatrolPilot(Bounds2D arena, Vec2 center, Vec2[] waypoints, int side,
            AircraftSpec aircraft, WeaponSpec weapon, float sightRange, float sightHalfAngle, int players = 1)
            : this(arena, center, waypoints, side, aircraft, weapon,
                PatrolProfile.WithSight(sightRange, sightHalfAngle), players)
        {
        }

        public PatrolPilot(Bounds2D arena, Vec2 center, Vec2[] waypoints, int side,
            AircraftSpec aircraft, WeaponSpec weapon, PatrolProfile profile, int players = 1)
        {
            profile.EnsureInitialized();
            attackSpeedRatio = profile.Engagement.AttackSpeedRatio;
            int searchSide = side < 0 ? -1 : 1;
            navigation = new PatrolNavigation(arena, center, waypoints, searchSide, aircraft, profile.Navigation);
            engagement = new PatrolEngagement(weapon, searchSide, profile.Engagement);
            contacts = new PatrolContacts(players, profile.Perception);
            tree = CreateBehaviorTree();
        }

        static IBehaviorNode<PatrolPilot> CreateBehaviorTree()
        {
            return new SelectorNode<PatrolPilot>(
                Branch(p => p.navigation.Returning, p => p.Return()),
                Branch(p => p.engagement.ShouldRetreat, p => p.Retreat()),
                Branch(p => p.engagement.CanShoot, p => p.Attack()),
                Branch(p => p.HasTarget, p => p.Chase()),
                Branch(p => p.Perception.Contact == PatrolContact.Lost &&
                    p.Perception.TimeSinceSeen < p.navigation.BlindPursuitSeconds, p => p.FollowLastHeading()),
                Branch(p => p.Perception.Contact == PatrolContact.Lost, p => p.Search()),
                Branch(p => p.Perception.Contact == PatrolContact.Suspicious, p => p.Investigate()),
                Run(p => p.Patrol()));
        }

        static IBehaviorNode<PatrolPilot> Branch(Func<PatrolPilot, bool> condition, Action<PatrolPilot> action) =>
            new SequenceNode<PatrolPilot>(new ConditionNode<PatrolPilot>(condition), Run(action));

        static IBehaviorNode<PatrolPilot> Run(Action<PatrolPilot> action) =>
            new ActionNode<PatrolPilot>(p =>
            {
                action(p);
                return NodeStatus.Running;
            });

        internal void HearShot(int playerIndex, Vec2 listener, Vec2 origin) =>
            contacts.HearShot(playerIndex, listener, origin);

        internal void HearImpact(Vec2 position, Vec2 direction) => contacts.HearImpact(position, direction);

        public FlightInput Tick(in FlightState current, in FlightState target,
            int currentHealth, bool tookHit, float dt)
        {
            contacts.ObserveSelected(current, target, dt);
            return Plan(current, currentHealth, tookHit, dt);
        }

        public PilotCommand Decide(in FlightState self, ReadOnlySpan<FlightState?> targets,
            int health, bool tookHit, float dt)
        {
            var input = TickTeam(self, targets, health, tookHit, dt);
            return new PilotCommand(input, Motion, WantsFire);
        }

        public FlightInput TickTeam(in FlightState current, ReadOnlySpan<FlightState?> targets,
            int currentHealth, bool tookHit, float dt)
        {
            bool targetChanged = contacts.Observe(current, targets, dt);
            return Plan(current, currentHealth, tookHit, dt, targetChanged);
        }

        FlightInput Plan(in FlightState current, int health, bool tookHit, float dt, bool targetChanged = false)
        {
            self = current;
            WantsFire = false;
            navigation.Update(self.Position, Perception.Contact, targetChanged);
            engagement.Update(self, ConfirmedTarget, health, tookHit, dt);
            tree.Tick(this);
            return navigation.Steer(self, destination);
        }

        void Go(PatrolBehavior behavior, Vec2 point, float targetSpeed)
        {
            Behavior = behavior;
            destination = point;
            speed = targetSpeed;
        }

        void Patrol() =>
            Go(PatrolBehavior.Patrol, navigation.NextWaypoint(self.Position), navigation.Cruise);

        void Investigate() =>
            Go(PatrolBehavior.Investigate, navigation.Investigate(self, Perception.Clue), navigation.Cruise);

        void Search() =>
            Go(PatrolBehavior.Search, navigation.Search(self.Position, Perception.LastSeen), navigation.Cruise);

        void FollowLastHeading() =>
            Go(PatrolBehavior.Chase, navigation.LastKnownRouteEnd(Perception.LastSeen), navigation.PursuitSpeed);

        void Chase() => Go(PatrolBehavior.Chase, engagement.Aim, navigation.PursuitSpeed);

        void Attack()
        {
            Go(PatrolBehavior.Attack, engagement.Aim,
                MathF.Max(navigation.Cruise, navigation.PursuitSpeed * attackSpeedRatio));
            WantsFire = engagement.RequestFire();
        }

        void Retreat() =>
            Go(PatrolBehavior.Retreat, engagement.Retreat(self, ConfirmedTarget), navigation.PursuitSpeed);

        void Return() => Go(PatrolBehavior.Return, navigation.Center, navigation.PursuitSpeed);
    }
}
