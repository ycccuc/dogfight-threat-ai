using System;
using DogfightThreatAI.Core.AI.BehaviorTree;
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
        const float MemorySeconds = 11f;
        const float AttackSpeedRatio = .86f;
        readonly IBehaviorNode<PatrolPilot> tree;
        readonly PatrolPerception[] contacts;
        PatrolNavigation navigation;
        PatrolEngagement engagement;
        int targetIndex;
        FlightState self;
        Vec2 destination;
        float speed;

        public PatrolPerception Perception => contacts[targetIndex];
        public PatrolContact ContactFor(int playerIndex) => contacts[playerIndex].Contact;
        public PatrolBehavior Behavior { get; private set; }
        public bool WantsFire { get; private set; }
        public FlightMotionCommand Motion => FlightMotionCommand.SpeedOverride(speed, navigation.TurnRate);

        bool HasTarget => Perception.Contact == PatrolContact.Confirmed;
        FlightState? ConfirmedTarget => HasTarget ? Perception.LastSeen : (FlightState?)null;

        public PatrolPilot(Bounds2D arena, Vec2 center, Vec2[] waypoints, int side,
            AircraftSpec aircraft, WeaponSpec weapon, float sightRange, float sightHalfAngle, int players = 1)
        {
            int searchSide = side < 0 ? -1 : 1;
            navigation = new PatrolNavigation(arena, center, waypoints, searchSide, aircraft);
            engagement = new PatrolEngagement(weapon, searchSide);
            contacts = new PatrolPerception[players];
            for (int i = 0; i < contacts.Length; i++)
            {
                contacts[i] = new PatrolPerception(sightRange, sightHalfAngle, MemorySeconds);
            }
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
                    p.Perception.TimeSinceSeen < PatrolNavigation.BlindPursuitSeconds, p => p.FollowLastHeading()),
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

        public FlightInput Tick(in FlightState current, in FlightState target,
            int currentHealth, bool tookHit, float dt)
        {
            Perception.Observe(current, target, dt);
            return Plan(current, currentHealth, tookHit, dt);
        }

        public PilotCommand Decide(in FlightState self, ReadOnlySpan<FlightState?> targets,
            int health, bool tookHit, float dt)
        {
            if (targets.Length != contacts.Length)
            {
                throw new ArgumentException("One target slot per player is required.", nameof(targets));
            }
            var input = TickTeam(self, targets, health, tookHit, dt);
            return new PilotCommand(input, Motion, WantsFire);
        }

        public FlightInput TickTeam(in FlightState current, ReadOnlySpan<FlightState?> targets,
            int currentHealth, bool tookHit, float dt)
        {
            for (int i = 0; i < contacts.Length; i++)
            {
                contacts[i].Observe(current, targets[i], dt);
            }
            int previous = targetIndex;
            targetIndex = SelectTarget();
            return Plan(current, currentHealth, tookHit, dt, previous != targetIndex);
        }

        // 同级接触保持当前目标，只有更高优先级的接触才切换席位。
        int SelectTarget()
        {
            int next = targetIndex;
            int priority = PatrolPerception.Priority(contacts[next].Contact);
            for (int i = 0; i < contacts.Length; i++)
            {
                int candidate = PatrolPerception.Priority(contacts[i].Contact);
                if (candidate > priority)
                {
                    next = i;
                    priority = candidate;
                }
            }
            return next;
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
                MathF.Max(navigation.Cruise, navigation.PursuitSpeed * AttackSpeedRatio));
            WantsFire = engagement.RequestFire();
        }

        void Retreat() =>
            Go(PatrolBehavior.Retreat, engagement.Retreat(self, ConfirmedTarget), navigation.PursuitSpeed);

        void Return() => Go(PatrolBehavior.Return, navigation.Center, navigation.PursuitSpeed);
    }
}
