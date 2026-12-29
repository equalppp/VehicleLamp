using System;
using ColossalFramework;
using UnityEngine;

namespace VehicleLamp
{
    // Keep only a confirmed junction turn through gaps in the path snapshot.
    // Lane changes and hazard flashes are never stored as a waiting turn.
    internal struct WaitingTurn
    {
        private uint path;
        private Signal turn;
        private double seen;
        private Vector3 anchor;
        private bool waiting;

        internal Signal Update(uint currentPath,Vector3 position,float speed,double now,
                               Signal planned,bool junction)
        {
            if(path!=currentPath || currentPath==0 || now<seen || (anchor-position).sqrMagnitude>36f*36f)
                this=new WaitingTurn();
            if(currentPath==0) return Signal.None;
            bool slow=speed<=1.5f;
            if(junction)
            {
                path=currentPath;
                anchor=position;
                seen=now;
                turn=planned==Signal.Left || planned==Signal.Right ? planned : Signal.None;
                waiting=slow && turn!=Signal.None;
            }
            else if(!slow && waiting)
            {
                // The ordinary blink hold covers departure from the stop line.
                this=new WaitingTurn();
            }
            else if(!waiting && now-seen>2.5) turn=Signal.None;
            if(slow && turn!=Signal.None)
            {
                waiting=true;
                return turn;
            }
            return planned;
        }
    }

    internal static class RouteSignals
    {
        private static Signal Side(float x) { return x < 0 ? Signal.Left : Signal.Right; }
        private static float Lateral(Vector3 forward, Vector3 delta)
        {
            return forward.z * delta.x - forward.x * delta.z;
        }

        internal static Signal JunctionTurn(Vector3 incoming,Vector3 outgoing)
        {
            float cross=Lateral(incoming,outgoing);
            if(Vector3.Dot(incoming,outgoing)<0.87f && Math.Abs(cross)>0.48f) return Side(cross);
            return Signal.None;
        }

        internal static Signal Classify(Vector3 incoming, Vector3 outgoing, Vector3 separation, bool junction)
        {
            float dot = Vector3.Dot(incoming, outgoing);
            if(junction) return JunctionTurn(incoming,outgoing);
            if (dot < 0.965f) return Signal.None;
            float shift = Lateral((incoming + outgoing).normalized, separation);
            if (Math.Abs(shift) >= 1.55f && Math.Abs(shift) <= 8.5f) return Side(shift);
            return Signal.None;
        }

        // Read a path snapshot only. Never write to path units, vehicle AI or lane flags.
        internal static Signal Predict(ref Vehicle car, Vector3 position, Vector3 forward, float distance,
                                       bool slow, out bool junction)
        {
            junction=false;
            uint path = car.m_path;
            int index = car.m_pathPositionIndex >> 1;
            if (path == 0 || index >= 12 || (car.m_flags & Vehicle.Flags.WaitingPath) != 0) return Signal.None;
            var paths = Singleton<PathManager>.instance.m_pathUnits.m_buffer;
            if (path >= paths.Length) return Signal.None;
            PathUnit unit = paths[path];
            PathUnit.Position a,b;
            if(!unit.GetPosition(index,out a) || a.m_segment==0) return Signal.None;
            // Some AIs commit the destination lane before the body moves. A target
            // converging on that lane is independent evidence of lateral movement.
            uint lane=PathManager.GetLaneID(a);
            var buffer=Singleton<NetManager>.instance.m_lanes.m_buffer;
            if(!slow && lane!=0 && lane<buffer.Length && buffer[lane].m_segment==a.m_segment)
            {
                NetLane active=buffer[lane];
                Vector3 nearest, tangent;
                float t;
                active.GetClosestPosition(position,out nearest,out t);
                if(t>0.01f && t<0.99f && (nearest-position).sqrMagnitude>1.6f)
                {
                    active.CalculatePositionAndDirection(t,out nearest,out tangent);
                    Vector3 target=car.m_targetPos2;
                    if((target-position).sqrMagnitude<4) target=car.m_targetPos3;
                    Vector3 goal;
                    float u;
                    active.GetClosestPosition(target,out goal,out u);
                    if(Vector3.Dot(tangent,forward)<0) tangent=-tangent;
                    Signal tracking=Converging(forward,tangent.normalized,nearest-position,target-position,goal-target);
                    if(tracking!=Signal.None) return tracking;
                }
            }

            // CS1 can already point at the outgoing lane at a stop line.
            // Check the preceding pair only while facing into that intersection.
            if(slow && index>0 && unit.GetPosition(index-1,out b))
            {
                bool previousJunction;
                Signal prior=Transition(b,a,position,forward,18f,out previousJunction);
                if(previousJunction && prior!=Signal.None)
                {
                    junction=true;
                    return prior;
                }
            }

            // Include short road pieces before the first actual junction.
            Signal laneChange=Signal.None;
            for(int step=0;step<(slow ? 4 : 2);step++)
            {
                if(++index>=unit.m_positionCount)
                {
                    uint nextUnit=unit.m_nextPathUnit;
                    if(nextUnit==0 || nextUnit>=paths.Length) break;
                    unit=paths[nextUnit];
                    index=0;
                }
                if(index>=unit.m_positionCount || !unit.GetPosition(index,out b) || b.m_segment==0) break;
                bool reached;
                Signal indication=Transition(a,b,position,forward,distance,out reached,!slow);
                if(reached)
                {
                    junction=true;
                    return indication;
                }
                if(indication!=Signal.None)
                {
                    if(!slow) return indication;
                    if(laneChange==Signal.None) laneChange=indication;
                }
                a=b;
            }
            return laneChange;
        }

        internal static Signal Converging(Vector3 forward,Vector3 tangent,Vector3 offset,Vector3 target,Vector3 remaining)
        {
            float side=Lateral(tangent,offset);
            float along=Vector3.Dot(tangent,target);
            if(Vector3.Dot(forward,tangent)<0.90f || Math.Abs(offset.y)>1.6f ||
                Math.Abs(side)<1.35f || Math.Abs(side)>6.5f || along<1 || along>45 ||
                Math.Abs(Lateral(tangent,remaining))>Math.Abs(side)-0.5f ||
                Lateral(tangent,target)*Math.Sign(side)<0.45f) return Signal.None;
            return Side(side);
        }

        private static Signal Transition(PathUnit.Position a,PathUnit.Position b,
                                         Vector3 position,Vector3 forward,float distance,out bool reached,bool allowLaneShift=false)
        {
            reached=false;
            var net = Singleton<NetManager>.instance;
            uint la = PathManager.GetLaneID(a), lb = PathManager.GetLaneID(b);
            var lanes = net.m_lanes.m_buffer;
            if (la == 0 || lb == 0 || la == lb || la >= lanes.Length || lb >= lanes.Length) return Signal.None;
            NetLane first = lanes[la], next = lanes[lb];
            if (first.m_segment != a.m_segment || next.m_segment != b.m_segment) return Signal.None;
            Vector3 start, end, d1, d2;
            bool junction = false;
            if (a.m_segment == b.m_segment)
            {
                float t = a.m_offset / 255f;
                first.CalculatePositionAndDirection(t,out start,out d1);
                next.CalculatePositionAndDirection(t,out end,out d2);
                if (Vector3.Dot(d1,forward) < 0) { d1 = -d1; d2 = -d2; }
            }
            else
            {
                NetSegment sa = net.m_segments.m_buffer[a.m_segment], sb = net.m_segments.m_buffer[b.m_segment];
                ushort node = sa.m_endNode == sb.m_startNode || sa.m_endNode == sb.m_endNode ?
                    sa.m_endNode : sa.m_startNode;
                if (node == 0 || (node != sb.m_startNode && node != sb.m_endNode)) return Signal.None;
                bool exitEnd = node == sa.m_endNode, enterStart = node == sb.m_startNode;
                first.CalculatePositionAndDirection(exitEnd ? 1 : 0,out start,out d1);
                next.CalculatePositionAndDirection(enterStart ? 0 : 1,out end,out d2);
                if (!exitEnd) d1 = -d1;
                if (!enterStart) d2 = -d2;
                junction = (net.m_nodes.m_buffer[node].m_flags & NetNode.Flags.Junction) != 0;
            }
            Vector3 ahead = start - position;
            if (ahead.sqrMagnitude > distance * distance || Vector3.Dot(ahead, forward) < -5f) return Signal.None;
            d1.y = d2.y = 0;
            d1.Normalize(); d2.Normalize();
            if (Vector3.Dot(d1,forward) < 0.4f) return Signal.None;
            if(junction)
            {
                Signal turn=JunctionTurn(d1,d2);
                if(allowLaneShift && turn==Signal.None)
                {
                    Signal change=Classify(d1,d2,end-start,false);
                    if(change!=Signal.None) return change;
                }
                reached=true;
                return turn;
            }
            return Classify(d1,d2,end-start,false);
        }
    }
}
