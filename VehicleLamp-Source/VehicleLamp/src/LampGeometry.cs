using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VehicleLamp
{
    // Each accepted fragment follows its original triangle. The source mesh and
    // material are never edited. Triangle lists are combined by lighting state.
    internal sealed class LampGeometry
    {
        internal sealed class Surface
        {
            internal readonly List<Vector3> Points = new List<Vector3>();
            internal float Area;
            internal void Add(Vector3 a, Vector3 b, Vector3 c)
            {
                float area = Vector3.Cross(b-a,c-a).magnitude * 0.5f;
                if (area < 0.00000001f) return;
                Area += area;
                if (Points.Count < 15000) { Points.Add(a); Points.Add(b); Points.Add(c); }
            }
        }

        private struct Corner
        {
            internal Vector3 P;
            internal float U,V;
            internal Corner(Vector3 p, float u, float v) { P=p; U=u; V=v; }
        }

        internal readonly Surface[] Parts = new Surface[7];
        private readonly Corner[] triangle = new Corner[3], tmp = new Corner[10],
            row = new Corner[10], polygon = new Corner[10];
        private readonly Vector3 center, ext;
        private int width, height;
        private Color32[] pixels;
        private bool repeat;
        private int budget;
        private Vector3[] body;
        private int[] faces;

        internal void SetBody(Vector3[] vertices, int[] indices)
        {
            body=vertices;
            faces=indices;
        }

        internal LampGeometry(Bounds bounds)
        {
            center = bounds.center;
            ext = bounds.extents;
            for (int i=0;i<Parts.Length;i++) Parts[i]=new Surface();
        }

        // Copy the packed ACI texture at most once per prefab, including non-readable textures.
        internal void Detect(VehicleInfo info)
        {
            Material mat=info.m_material;
            if (!mat || !mat.HasProperty("_ACIMap") || !info.m_mesh || !info.m_mesh.isReadable) return;
            Texture source=mat.GetTexture("_ACIMap");
            if (!source || source.width < 8 || source.height < 8) return;
            int w=Math.Min(1024,source.width), h=Math.Min(1024,source.height);
            RenderTexture previous=RenderTexture.active;
            RenderTexture rt=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            Texture2D cpu=null;
            try
            {
                Graphics.Blit(source,rt);
                RenderTexture.active=rt;
                cpu=new Texture2D(w,h,TextureFormat.RGBA32,false,true);
                cpu.ReadPixels(new Rect(0,0,w,h),0,0,false);
                pixels=cpu.GetPixels32();
            }
            finally
            {
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(rt);
                if (cpu) Object.Destroy(cpu);
            }
            Mesh mesh=info.m_mesh;
            Scan(body,mesh.uv,faces,pixels,w,h,source.wrapMode==TextureWrapMode.Repeat);
        }

        private static int Clip(Corner[] input,int n,Corner[] output,bool horizontal,float limit,bool lower)
        {
            if (n==0) return 0;
            int count=0;
            Corner a=input[n-1];
            float da=(horizontal ? a.U : a.V)-limit;
            for (int i=0;i<n;i++)
            {
                Corner b=input[i];
                float db=(horizontal ? b.U : b.V)-limit;
                if ((da<0 && db>0) || (da>0 && db<0))
                {
                    float t=da/(da-db);
                    output[count++]=new Corner(a.P+(b.P-a.P)*t,a.U+(b.U-a.U)*t,a.V+(b.V-a.V)*t);
                }
                if (lower ? db>=0 : db<=0) output[count++]=b;
                a=b; da=db;
            }
            return count;
        }

        private static int Pixel(int i,int size,bool wrap)
        {
            return wrap ? (i%size+size)%size : Math.Min(size-1,Math.Max(i,0));
        }

        private int Mask(int x,int y)
        {
            Color32 pixel=pixels[Pixel(y,height,repeat)*width+Pixel(x,width,repeat)];
            if(pixel.r>=245) return 0; // packed ACI contains inverted opacity
            int value=pixel.b;
            // CS1 default road vehicle shader: white = main lights, black = indicators.
            return value>=192 ? 1 : (value<=48 ? -1 : 0);
        }

        internal void Scan(Vector3[] vertices, Vector2[] uv, int[] indices, Color32[] data, int w,int h,bool wrap)
        {
            if (uv.Length!=vertices.Length || ext.x<0.08f || ext.z<0.25f || ext.y<0.05f) return;
            width=w; height=h; pixels=data; repeat=wrap; budget=4500000;
            int neutral=0;
            for (int i=0;i<data.Length;i++) if(data[i].b>48 && data[i].b<192) neutral++;
            if (neutral<Math.Max(1,data.Length/100)) return;
            for (int i=0;i+2<indices.Length;i+=3)
            {
                Vector3 a=vertices[indices[i]], b=vertices[indices[i+1]], c=vertices[indices[i+2]];
                if (Math.Max(Math.Abs(a.z-center.z),Math.Max(Math.Abs(b.z-center.z),Math.Abs(c.z-center.z)))<ext.z*0.48f) continue;
                Vector3 normal=Vector3.Cross(b-a,c-a).normalized;
                if (Math.Abs(normal.y)>0.91f) continue;
                // Some mirrored panels have opposite winding. Offset toward the exterior.
                Vector3 mid=(a+b+c)/3f-center;
                bool flipped=Math.Abs(normal.z)>0.4f ? normal.z*mid.z<0 : normal.x*mid.x<0;
                if(flipped) normal=-normal;
                float low=float.MaxValue, high=float.MinValue;
                for (int k=0;k<3;k++)
                {
                    int ix=indices[i+(flipped && k!=0 ? 3-k : k)];
                    float u=uv[ix].x*w,v=uv[ix].y*h;
                    if (!(Math.Abs(u)<8*w && Math.Abs(v)<8*h)) { low=1; high=0; break; }
                    triangle[k]=new Corner(vertices[ix]+normal*0.009f,u,v);
                    low=Math.Min(low,v); high=Math.Max(high,v);
                }
                if(low>high) continue;
                // Small lens polygons sometimes sample a single texel or a horizontal strip.
                if(low==high)
                {
                    int x=(int)Math.Floor((triangle[0].U+triangle[1].U+triangle[2].U)/3);
                    int kind=Mask(x,(int)Math.Floor(low));
                    if(kind!=0) Accept(triangle[0].P,triangle[1].P,triangle[2].P,kind);
                    continue;
                }
                for (int y=(int)Math.Floor(low);y<high;y++)
                {
                    int n=Clip(triangle,3,tmp,false,y,true);
                    n=Clip(tmp,n,row,false,y+1,false);
                    if(n<3) continue;
                    float left=row[0].U,right=left;
                    for (int k=1;k<n;k++) { left=Math.Min(left,row[k].U); right=Math.Max(right,row[k].U); }
                    budget-=(int)(right-left)+1;
                    if(budget<0) throw new InvalidOperationException("UV scan limit reached");
                    if(left==right)
                    {
                        int mask=Mask((int)Math.Floor(left),y);
                        if(mask!=0) for(int j=2;j<n;j++) Accept(row[0].P,row[j-1].P,row[j].P,mask);
                        continue;
                    }
                    for(int x=(int)Math.Floor(left);x<right;)
                    {
                        int kind=Mask(x,y), from=x++;
                        if(kind==0) continue;
                        while(x<right && Mask(x,y)==kind) x++;
                        int count=Clip(row,n,tmp,true,from,true);
                        count=Clip(tmp,count,polygon,true,x,false);
                        for (int j=2;j<count;j++) Accept(polygon[0].P,polygon[j-1].P,polygon[j].P,kind);
                    }
                }
            }
            pixels=null;
        }

        private void Accept(Vector3 a,Vector3 b,Vector3 c,int kind)
        {
            Vector3 p=(a+b+c)/3f-center;
            float x=p.x/ext.x, z=p.z/ext.z, y=p.y/ext.y;
            if(y < -0.78f || y > 0.97f) return;
            Lamp part;
            if (kind>0)
            {
                if(z > -0.48f) return; // preserve front headlamps
                if(Math.Abs(x)<0.39f && y>0.07f) part=Lamp.High;
                else if(Math.Abs(x)>0.15f) part=x<0 ? Lamp.TailLeft : Lamp.TailRight;
                else return;
            }
            else
            {
                if(Math.Abs(x)<0.25f || Math.Abs(z)<0.48f) return;
                if(z<0) part=x<0 ? Lamp.RearLeft : Lamp.RearRight;
                else part=x<0 ? Lamp.FrontLeft : Lamp.FrontRight;
            }
            if(kind<0)
            {
                // Add 6 mm beyond the normal 9 mm lift for coplanar lens details.
                Vector3 lift=Vector3.Cross(b-a,c-a).normalized*0.006f;
                a+=lift; b+=lift; c+=lift;
            }
            Parts[(int)part].Add(a,b,c);
        }

        // Intersect the estimated lens centre with the outer panel along local Z.
        // This keeps fallback lenses on sloping boots and rounded bumpers.
        private void Project(ref Vector3 p,bool front,ref Vector3 axisX,ref Vector3 axisY)
        {
            if(body==null || faces==null) return;
            float sign=front ? 1 : -1;
            float best=ext.z*0.52f;
            Vector3 outward=Vector3.zero;
            for(int i=0;i+2<faces.Length;i+=3)
            {
                Vector3 a=body[faces[i]], b=body[faces[i+1]]-a, c=body[faces[i+2]]-a;
                float det=b.x*c.y-b.y*c.x;
                if(Math.Abs(det)<0.000001f) continue;
                float x=p.x-a.x, y=p.y-a.y;
                float u=(x*c.y-y*c.x)/det, v=(y*b.x-x*b.y)/det;
                if(u<0 || v<0 || u+v>1) continue;
                float distance=(a.z+u*b.z+v*c.z-center.z)*sign;
                if(distance<=best) continue;
                Vector3 n=Vector3.Cross(b,c).normalized;
                if(Math.Abs(n.z)<0.35f) continue;
                best=distance;
                outward=n.z*sign>0 ? n : -n;
            }
            if(outward.sqrMagnitude<0.5f) return;
            p.z=center.z+sign*best;
            p+=outward*0.012f;
            axisX=Vector3.Cross(Vector3.up,outward).normalized*sign;
            axisY=Vector3.Cross(outward,axisX).normalized*sign;
        }

        private Vector3 Flip(Vector3 p) { p.x=2*center.x-p.x; return p; }

        private static bool Valid(Surface s,bool tail)
        {
            return s.Area>=0.00015f && s.Area<=(tail ? 0.55f : 0.20f) && s.Points.Count<15000;
        }

        // Point overrides and size estimates use rounded lens geometry.
        internal Surface Resolve(Lamp part, Profile profile, bool fallback, out string method)
        {
            Vector3 p, axisX=Vector3.right, axisY=Vector3.up;
            bool high=part==Lamp.High, tail=part==Lamp.TailLeft || part==Lamp.TailRight;
            bool front=part==Lamp.FrontLeft || part==Lamp.FrontRight;
            bool left=part==Lamp.TailLeft || part==Lamp.RearLeft || part==Lamp.FrontLeft;
            Surface s=Parts[(int)part];
            if(!tail && !high)
            {
                // Only allow manual adjustment of a pair that actually exists on the i-map.
                int other=(int)part+(left ? 1 : -1);
                Surface mate=Parts[other];
                if(!Valid(s,false) || !Valid(mate,false) ||
                   Math.Min(s.Area,mate.Area)<0.12f*Math.Max(s.Area,mate.Area))
                { method="off"; return null; }
            }
            if(profile.Points.TryGetValue(part,out p)) method="manual";
            else if(Valid(s,tail))
            {
                method="UV";
                return s;
            }
            else
            {
                if(!fallback || !tail) { method="off"; return null; }
                Surface mate=Parts[left ? 1 : 0];
                if(Valid(mate,true))
                {
                    method="mirror";
                    Surface mirror=new Surface();
                    for(int j=0;j<mate.Points.Count;j+=3)
                        mirror.Add(Flip(mate.Points[j]),Flip(mate.Points[j+2]),Flip(mate.Points[j+1]));
                    return mirror;
                }
                method="estimate";
                float lateral=0.67f;
                float y=Math.Min(ext.y*0.86f,1.16f);
                p=center+new Vector3((left ? -1 : 1)*ext.x*lateral, y-ext.y,
                    (front ? 1 : -1)*(ext.z+0.014f));
                Project(ref p,front,ref axisX,ref axisY);
            }
            float rx=Math.Min(0.16f,ext.x*0.135f)*(high ? 1.3f : (tail ? 1 : 0.48f))*profile.Size;
            float ry=Math.Min(0.065f,ext.y*0.085f)*(high ? 0.5f : 1)*profile.Size;
            s=new Surface();
            for(int i=0;i<12;i++)
            {
                double a=i*Math.PI/6, b=(i+1)*Math.PI/6;
                Vector3 q=p+axisX*((float)Math.Cos(a)*rx)+axisY*((float)Math.Sin(a)*ry);
                Vector3 r=p+axisX*((float)Math.Cos(b)*rx)+axisY*((float)Math.Sin(b)*ry);
                s.Add(p,front ? q : r,front ? r : q);
            }
            return s;
        }
    }
}
