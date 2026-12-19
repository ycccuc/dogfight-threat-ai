using System;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Input;

namespace DogfightThreatAI.Core.AI
{
    /// <summary>每个固定步只决策一次。目标按席位排列，暂不可用的席位传 null。</summary>
    public interface IPilot
    {
        PilotCommand Decide(in FlightState self, ReadOnlySpan<FlightState?> targets,
            int health, bool tookHit, float dt);
    }

    /// <summary>同一步产生的三个意图一起交给调用方，不持有模拟或视图的引用。</summary>
    public readonly struct PilotCommand
    {
        public readonly FlightInput Input;
        public readonly FlightMotionCommand Motion;
        public readonly bool WantsFire;

        public PilotCommand(FlightInput input, FlightMotionCommand motion, bool wantsFire)
        {
            Input = input;
            Motion = motion;
            WantsFire = wantsFire;
        }
    }
}
