using System;
using UnityEngine;

namespace VehicleLamp
{
    [Flags]
    internal enum Signal { None = 0, Left = 1, Right = 2, Both = 3 }

    internal struct LampLogic
    {
        internal bool Braking;
        internal Signal Direction;
        private double holdUntil, signalUntil, started;

        internal static float Deceleration(float delta) { return -delta * 3.75f * (60f / 16f); }

        // JapaneseTrafficAI writes simultaneous positive z,w pulses for queues
        // and courtesy. Read them before applying our local render mask.
        internal static Signal Read(Vector4 lights)
        {
            return (lights.z>0.01f ? Signal.Left : Signal.None) |
                   (lights.w>0.01f ? Signal.Right : Signal.None);
        }

        internal static void Mask(ref Vector4 lights, bool tailPair, bool hasIndicators, bool suppress)
        {
            if(suppress && tailPair) lights.y=0;
            // A missing i-map must never light one side of the brake lens.
            if(suppress || !hasIndicators) lights.z=lights.w=0;
        }

        internal void Step(Settings s,double now,float speed,float deceleration,Signal route,Signal native,
                           double clock,double period)
        {
            if(speed<=s.Stop || deceleration>=(Braking ? s.BrakeOff : s.BrakeOn))
            {
                Braking=true;
                holdUntil=now+s.Hold;
            }
            else if(now>=holdUntil) Braking=false;

            // Latch both sides through the off half of the original 16/32-frame pulse.
            // A brief thank-you signal gets two synchronized visible flashes.
            if(native==Signal.Both || route==Signal.Both)
            {
                if(Direction!=Signal.Both) started=clock;
                Direction=Signal.Both;
                signalUntil=Math.Max(started+1.5*period,clock+0.40);
                return;
            }
            if(Direction==Signal.Both && clock<signalUntil) return;
            Signal request=route!=Signal.None ? route : native;
            if(request!=Signal.None && (request==Direction || clock>=signalUntil ||
                                        route!=Signal.None || Direction==Signal.None))
            {
                if(Direction!=request) started=clock;
                Direction=request;
                signalUntil=clock+(route==Signal.None ? 0.44 : 0.82);
            }
            else if(clock>=signalUntil) Direction=Signal.None;
        }

        internal float Red(Settings s,bool night) { return Braking ? s.Brake : (night ? s.Tail : 0); }

        internal Signal Blink(double clock,double period)
        {
            double cycles=(clock-started)/period;
            return cycles-Math.Floor(cycles)<0.5 ? Direction : Signal.None;
        }
    }
}
