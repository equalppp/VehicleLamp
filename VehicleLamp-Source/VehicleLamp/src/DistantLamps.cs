using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace VehicleLamp
{
    // Only vehicles submitted to the normal CS1 render pass are considered.
    internal static class DistantLamps
    {
        internal const int MaxVertices=64000;
        internal enum Detail { Hidden, Full, Lod }

        // Vehicle.RenderInstance has already passed the game's visibility checks.
        // Do not reapply m_maxRenderDistance here: the game adjusts it for camera
        // height and LOD settings. Only a user-selected limit can shorten it.
        internal static Detail Select(RenderManager.CameraInfo camera,Vector3 position,
                                      float vehicleLodDistance,Settings settings,out Vector3 toCamera)
        {
            toCamera=camera.m_position-position;
            if(!settings.FollowVehicleDistance && toCamera.sqrMagnitude>settings.Distance*settings.Distance)
                return Detail.Hidden;
            // Same call, interpolated position and per-prefab threshold as the
            // game's choice between the detailed mesh and the combined LOD.
            return camera.CheckRenderDistance(position,vehicleLodDistance) ? Detail.Full : Detail.Lod;
        }

        internal struct Lens
        {
            internal readonly Vector3 Center;
            internal readonly float HalfWidth,HalfHeight;
            internal readonly bool Front;

            internal Lens(Vector3 center,float area,bool front)
            {
                Center=center;
                Front=front;
                float radius=(float)Math.Sqrt(area);
                HalfWidth=Math.Max(0.065f,Math.Min(0.24f,radius*0.65f));
                HalfHeight=Math.Max(0.045f,Math.Min(0.14f,radius*0.39f));
            }

            // Only measure how far the simplified body covers the anchor. Never
            // project the lamp onto that body or change its vehicle-local XYZ.
            internal float Cover(Vector3[] vertices,int[] indices)
            {
                float sign=Front ? 1 : -1, best=0;
                for(int i=0;i+2<indices.Length;i+=3)
                {
                    int ia=indices[i],ib=indices[i+1],ic=indices[i+2];
                    if((uint)ia>=vertices.Length || (uint)ib>=vertices.Length || (uint)ic>=vertices.Length) continue;
                    Vector3 a=vertices[ia], b=vertices[ib]-a, c=vertices[ic]-a;
                    float det=b.x*c.y-b.y*c.x;
                    if(Math.Abs(det)<0.000001f) continue;
                    float dx=Center.x-a.x,dy=Center.y-a.y;
                    float u=(dx*c.y-dy*c.x)/det,v=(dy*b.x-dx*b.y)/det;
                    if(u<0 || v<0 || u+v>1) continue;
                    float delta=(a.z+u*b.z+v*c.z-Center.z)*sign;
                    if(delta>best && delta<0.75f) best=delta;
                }
                return best;
            }
        }

        // Cluster the source triangles per physical lens at prefab load. Averaging
        // disjoint lights on the same side creates an artificial light in the gap.
        private struct Region
        {
            internal Vector3 Low,High,Weighted;
            internal float Area;

            internal bool Touches(Region other)
            {
                const float gap=0.015f;
                return Low.x<=other.High.x+gap && other.Low.x<=High.x+gap &&
                       Low.y<=other.High.y+gap && other.Low.y<=High.y+gap &&
                       Low.z<=other.High.z+gap && other.Low.z<=High.z+gap;
            }

            internal void Merge(Region other)
            {
                Low=Vector3.Min(Low,other.Low);
                High=Vector3.Max(High,other.High);
                Weighted+=other.Weighted;
                Area+=other.Area;
            }
        }

        private static readonly Lens[] Empty=new Lens[0];
        internal static Lens[] Split(LampGeometry.Surface surface,bool front)
        {
            if(surface==null || surface.Points.Count<3) return Empty;
            const int maxRegions=32, maxLenses=8;
            var regions=new List<Region>(4);
            var points=surface.Points;
            for(int i=0;i+2<points.Count;i+=3)
            {
                Vector3 a=points[i],b=points[i+1],c=points[i+2];
                float area=Vector3.Cross(b-a,c-a).magnitude*0.5f;
                if(!(area>0)) continue;
                Region next=new Region {
                    Low=Vector3.Min(a,Vector3.Min(b,c)), High=Vector3.Max(a,Vector3.Max(b,c)),
                    Weighted=(a+b+c)*(area/3f), Area=area
                };
                // Revisit skipped regions when a strip bridges two earlier fragments.
                int j=regions.Count-1;
                while(j>=0)
                {
                    if(!next.Touches(regions[j])) { j--; continue; }
                    next.Merge(regions[j]);
                    regions.RemoveAt(j);
                    j=regions.Count-1;
                }
                if(regions.Count<maxRegions) regions.Add(next);
                else
                {
                    int smallest=0;
                    for(j=1;j<regions.Count;j++)
                        if(regions[j].Area<regions[smallest].Area) smallest=j;
                    if(next.Area>regions[smallest].Area) regions[smallest]=next;
                }
            }
            if(regions.Count==0) return Empty;
            if(regions.Count>maxLenses)
                regions.Sort(delegate(Region a,Region b) { return b.Area.CompareTo(a.Area); });
            var result=new Lens[Math.Min(maxLenses,regions.Count)];
            for(int i=0;i<result.Length;i++)
            {
                Region r=regions[i];
                result[i]=new Lens(r.Weighted/r.Area,r.Area,front);
            }
            return result;
        }

        internal static Lens[][] Map(LampGeometry.Surface[] surfaces)
        {
            var lenses=new Lens[surfaces.Length][];
            for(int i=0;i<lenses.Length;i++)
                lenses[i]=Split(surfaces[i],i==(int)Lamp.FrontLeft || i==(int)Lamp.FrontRight);
            return lenses;
        }

        internal static float Clearance(Lens[][] lenses,Vector3[] vertices,int[] indices)
        {
            // The simplified mesh may no longer be readable once the game has built its atlas.
            if(vertices==null || indices==null || indices.Length<3) return 0.06f;
            float cover=0;
            foreach(var group in lenses)
                foreach(Lens lens in group) cover=Math.Max(cover,lens.Cover(vertices,indices));
            return Math.Min(0.55f,cover+0.04f);
        }

        // Move every vertex along its own camera ray. For perspective this is a
        // uniform scale about the camera, so x/z and y/z (and the silhouette)
        // stay unchanged. Orthographic views have parallel rays instead.
        internal static float BiasDepth(ref Matrix4x4 m,Vector3 eye,Vector3 forward,
                                        bool parallel,float distance,float bias)
        {
            if(bias<=0 || distance<1f) return 1;
            bias=Math.Min(0.55f,bias);
            if(parallel)
            {
                m.m03-=forward.x*bias; m.m13-=forward.y*bias; m.m23-=forward.z*bias;
                return 1;
            }
            float t=Math.Min(0.05f,bias/distance), scale=1-t;
            m.m03+=(eye.x-m.m03)*t; m.m13+=(eye.y-m.m13)*t; m.m23+=(eye.z-m.m23)*t;
            m.m00*=scale; m.m01*=scale; m.m02*=scale;
            m.m10*=scale; m.m11*=scale; m.m12*=scale;
            m.m20*=scale; m.m21*=scale; m.m22*=scale;
            return scale;
        }

        // About one pixel on typical street views, clamped for narrow vehicles and distant views.
        internal static float MinRadius(float distance)
        {
            return Math.Min(0.34f,Math.Max(0.055f,distance*0.00055f));
        }

        internal static bool Visible(Lens lens,float facing)
        {
            return lens.HalfWidth>0 && (lens.Front ? facing>0 : facing<0);
        }

        internal sealed class Geometry
        {
            internal readonly List<Vector3> Points=new List<Vector3>();
            internal readonly List<int> Indices=new List<int>();
            internal readonly List<Color32> White=new List<Color32>();
            internal readonly List<Vector2> Uv=new List<Vector2>();

            internal void Clear()
            {
                Points.Clear(); Indices.Clear(); White.Clear(); Uv.Clear();
            }

            internal void AddLens(Lens lens,ref Matrix4x4 matrix,Vector3 right,Vector3 up,float radius,float scale)
            {
                Add(matrix.MultiplyPoint3x4(lens.Center),right*(scale*Math.Max(radius,lens.HalfWidth)),
                    up*(scale*Math.Max(radius*0.8f,lens.HalfHeight)));
            }

            internal void Add(Vector3 center,Vector3 right,Vector3 up)
            {
                int n=Points.Count;
                Points.Add(center-right-up); Points.Add(center-right+up);
                Points.Add(center+right+up); Points.Add(center+right-up);
                Indices.Add(n); Indices.Add(n+1); Indices.Add(n+2);
                Indices.Add(n); Indices.Add(n+2); Indices.Add(n+3);
                for(int i=0;i<4;i++) { White.Add(new Color32(255,255,255,255)); Uv.Add(Vector2.zero); }
            }
        }

        private sealed class Batch
        {
            internal readonly Geometry Data=new Geometry();
            internal int Layer, Property;
            internal Vector4 Color;
            internal Material Material;
            internal Mesh Mesh;

            internal void Submit(MaterialPropertyBlock properties)
            {
                if(Data.Points.Count==0 || !Material) return;
                if(!Mesh)
                {
                    Mesh=new Mesh();
                    Mesh.name="Vehicle Lamp distant lights";
                    Mesh.hideFlags=HideFlags.HideAndDontSave;
                    Mesh.MarkDynamic();
                }
                Mesh.Clear();
                Mesh.SetVertices(Data.Points);
                Mesh.SetColors(Data.White);
                Mesh.SetUVs(0,Data.Uv);
                Mesh.SetTriangles(Data.Indices,0,true);
                properties.Clear();
                properties.SetVector(Property,Color);
                Graphics.DrawMesh(Mesh,Matrix4x4.identity,Material,Layer,null,0,properties,false,false);
            }
        }

        private static readonly List<Batch> pool=new List<Batch>();
        private static int used;
        private static RenderManager.CameraInfo view;
        private static Vector3 right,up;
        private static bool orthographic;
        private static MaterialPropertyBlock properties;
        private static bool failed;

        internal static void Begin(RenderManager.CameraInfo camera)
        {
            used=0;
            view=null;
            if(!LampRenderer.Active || failed || camera==null) return;
            orthographic=camera.m_camera && camera.m_camera.orthographic;
            right=camera.m_right.normalized;
            up=camera.m_up.normalized;
            if(right.sqrMagnitude>0.5f && up.sqrMagnitude>0.5f) view=camera;
        }

        internal static bool Collecting(RenderManager.CameraInfo camera)
        {
            return view!=null && ReferenceEquals(view,camera);
        }

        internal static bool Parallel(RenderManager.CameraInfo camera)
        {
            return Collecting(camera) ? orthographic : camera.m_camera && camera.m_camera.orthographic;
        }

        internal static void Add(Lens[] group,float facing,float radius,float scale,ref Matrix4x4 matrix,
                                 int layer,Material material,int property,Vector4 color)
        {
            if(group.Length==0 || !Visible(group[0],facing)) return;
            Batch b=null;
            for(int i=0;i<used;i++)
            {
                Batch candidate=pool[i];
                if(candidate.Layer==layer && ReferenceEquals(candidate.Material,material) &&
                   candidate.Property==property && candidate.Color==color && candidate.Data.Points.Count+group.Length*4<=MaxVertices)
                { b=candidate; break; }
            }
            if(b==null)
            {
                if(used==pool.Count) pool.Add(new Batch());
                b=pool[used++];
                b.Data.Clear();
                b.Layer=layer; b.Color=color; b.Material=material; b.Property=property;
            }
            foreach(Lens lens in group)
                b.Data.AddLens(lens,ref matrix,right,up,radius,scale);
        }

        internal static void End()
        {
            if(view==null) return;
            view=null;
            try
            {
                if(used>0 && properties==null) properties=new MaterialPropertyBlock();
                for(int i=0;i<used;i++) pool[i].Submit(properties);
            }
            catch(Exception e)
            {
                // Switch to the regular draw path if a graphics backend rejects a dynamic mesh.
                failed=true;
                LampRenderer.Report(e);
            }
        }

        internal static void Close()
        {
            view=null; properties=null; used=0; failed=false;
            foreach(Batch b in pool) if(b.Mesh) Object.Destroy(b.Mesh);
            pool.Clear();
        }
    }
}
