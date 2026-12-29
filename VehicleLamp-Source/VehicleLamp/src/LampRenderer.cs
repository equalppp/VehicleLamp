using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VehicleLamp
{
    internal static class LampRenderer
    {
        private sealed class Model
        {
            internal Mesh Tail, High, Left, Right;
            internal DistantLamps.Lens[][] Lenses;
            internal float LodClearance;
            internal bool TailPair, HasIndicators, Suppress;
            internal double Period;
            internal float Intensity;
            internal Vector4 TailTint,BrakeTint,SignalTint;
            internal void RefreshColors()
            {
                bool additiveRear=settings.RearColor.IsRed ? multiplier==0.5f : additiveIndicator;
                TailTint=settings.RearColor.RearTint(settings.Tail,linear,additiveRear,Settings.BaseTail,Intensity);
                BrakeTint=settings.RearColor.RearTint(settings.Brake,linear,additiveRear,Settings.BaseBrake,Intensity);
                SignalTint=settings.IndicatorColor.IndicatorTint(settings.Amber,linear,additiveIndicator,Intensity);
            }
            internal void Dispose()
            {
                if(Tail) Object.Destroy(Tail);
                if(High) Object.Destroy(High);
                if(Left) Object.Destroy(Left);
                if(Right) Object.Destroy(Right);
            }
        }

        private struct Driver
        {
            internal Model Model;
            internal double Last, NextCheck;
            internal Signal Route;
            internal WaitingTurn Turn;
            internal LampLogic Logic;
            internal Vector3 Position;
        }

        private static readonly Dictionary<VehicleInfo,Model> cache = new Dictionary<VehicleInfo,Model>();
        private static readonly Queue<VehicleInfo> pending = new Queue<VehicleInfo>();
        private static Driver[] drivers;
        private static Settings settings;
        private static Material material;
        private static MaterialPropertyBlock block;
        private static int tint, errors;
        private static Material indicator,customRear;
        private static MaterialPropertyBlock indicatorBlock;
        private static int indicatorTint;
        private static bool linear, additiveIndicator;
        private static float multiplier;
        internal static bool Active;

        private static double blinkClock;
        internal static Settings Current { get { return Active ? settings : null; } }

        internal static void Apply(Settings next)
        {
            if(!Active) return;
            bool changePeriod=settings.Rate!=next.Rate || settings.Spread!=next.Spread;
            settings=next;
            foreach(var entry in cache)
            {
                Model model=entry.Value;
                if(model==null || model.Period<=0) continue;
                if(changePeriod && entry.Key) model.Period=next.PeriodFor(entry.Key.name);
                model.RefreshColors();
            }
        }

        internal static void Open()
        {
            Close();
            errors=0;
            blinkClock=0;
            settings=Settings.Load();
            try
            {
                foreach (string name in new string[] { "Particles/Additive", "Legacy Shaders/Particles/Additive",
                                                        "Unlit/Color", "Sprites/Default" })
                {
                    Shader shader=Shader.Find(name);
                    if (!shader || !shader.isSupported) continue;
                    material=new Material(shader);
                    bool particle=material.HasProperty("_TintColor");
                    if(!particle && !material.HasProperty("_Color")) { Object.Destroy(material); material=null; continue; }
                    material.hideFlags=HideFlags.HideAndDontSave;
                    tint=Shader.PropertyToID(particle ? "_TintColor" : "_Color");
                    multiplier=particle ? 0.5f : 1f; // legacy particle shader doubles the tint
                    if(material.HasProperty("_MainTex")) material.mainTexture=Texture2D.whiteTexture;
                    Debug.Log("[VehicleLamp] Active shader: "+name);
                    break;
                }
                if(!material) throw new InvalidOperationException("No supported lamp shader");
                block=new MaterialPropertyBlock();
                OpenIndicators();
                drivers=new Driver[Singleton<VehicleManager>.instance.m_vehicles.m_buffer.Length];
                Active=true;
            }
            catch(Exception e) { Report(e); Close(); }
        }

        // Render the indicator last, with full opacity, so a red lens or an
        // overlapping stop lamp cannot supply its own tint to the lit indicator.
        private static void OpenIndicators()
        {
            linear=QualitySettings.activeColorSpace==ColorSpace.Linear;
            indicatorBlock=new MaterialPropertyBlock();
            indicatorTint=Shader.PropertyToID("_Color");
            additiveIndicator=false;
            foreach(string name in new string[] { "Sprites/Default", "Unlit/Color", "Hidden/Internal-Colored" })
            {
                Shader shader=Shader.Find(name);
                if(!shader || !shader.isSupported) continue;
                Material candidate=new Material(shader);
                if(!candidate.HasProperty("_Color")) { Object.Destroy(candidate); continue; }
                indicator=candidate;
                if(indicator.HasProperty("_MainTex")) indicator.mainTexture=Texture2D.whiteTexture;
                if(indicator.HasProperty("_SrcBlend")) indicator.SetInt("_SrcBlend",1);
                if(indicator.HasProperty("_DstBlend")) indicator.SetInt("_DstBlend",0);
                if(indicator.HasProperty("_ZWrite")) indicator.SetInt("_ZWrite",0);
                if(indicator.HasProperty("_ZTest")) indicator.SetInt("_ZTest",4);
                if(indicator.HasProperty("_Cull")) indicator.SetInt("_Cull",0);
                break;
            }
            if(!indicator)
            {
                indicator=new Material(material);
                indicatorTint=tint;
                additiveIndicator=material.HasProperty("_TintColor");
            }
            indicator.hideFlags=HideFlags.HideAndDontSave;
            indicator.renderQueue=3100;
            customRear=new Material(indicator);
            customRear.hideFlags=HideFlags.HideAndDontSave;
            customRear.renderQueue=3050;
            Debug.Log("[VehicleLamp] Indicator shader: "+indicator.shader.name+" / "+QualitySettings.activeColorSpace);
        }

        internal static void Close()
        {
            Active=false;
            DistantLamps.Close();
            foreach (Model model in cache.Values) if(model!=null) model.Dispose();
            cache.Clear();
            pending.Clear();
            if(customRear) Object.Destroy(customRear);
            customRear=null;
            if(indicator) Object.Destroy(indicator);
            indicator=null; indicatorBlock=null;
            if(material) Object.Destroy(material);
            material=null; drivers=null; block=null;
        }

        internal static void Report(Exception e)
        {
            if(errors++<4) Debug.LogWarning("[VehicleLamp] "+e);
        }

        private static Mesh Combine(LampGeometry.Surface a,LampGeometry.Surface b)
        {
            if(a==null && b==null) return null;
            List<Vector3> points=new List<Vector3>();
            if(a!=null) points.AddRange(a.Points);
            if(b!=null) points.AddRange(b.Points);
            int n=points.Count;
            if(n==0) return null;
            Color32[] colors=new Color32[n];
            int[] indices=new int[n];
            for(int i=0;i<n;i++) { colors[i]=new Color32(255,255,255,255); indices[i]=i; }
            Mesh mesh=new Mesh();
            try
            {
                mesh.name="Vehicle Lamp";
                mesh.hideFlags=HideFlags.HideAndDontSave;
                mesh.vertices=points.ToArray();
                mesh.colors32=colors;
                mesh.uv=new Vector2[n];
                mesh.triangles=indices;
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                return mesh;
            }
            catch { Object.Destroy(mesh); throw; }
        }

        internal static void PrepareOne()
        {
            if(!Active) return;
            var simulation=Singleton<SimulationManager>.instance;
            if(!simulation.SimulationPaused && !simulation.ForcedSimulationPaused)
                blinkClock+=Time.unscaledDeltaTime;
            if(pending.Count==0) return;
            VehicleInfo info=pending.Dequeue();
            if(!info || !info.m_mesh) return;
            Model model=new Model();
            try
            {
                string name=info.name;
                Profile p;
                if(!settings.Models.TryGetValue(name,out p)) p=settings.Default;
                if(!p.Enabled) return;
                Bounds bounds=info.m_mesh.bounds;
                if(bounds.size.z<0.5f || bounds.size.x<0.15f || bounds.size.y<0.1f) return;
                LampGeometry geometry=new LampGeometry(bounds);
                if(info.m_mesh.isReadable && (p.Detect || settings.Fallback))
                {
                    try
                    {
                        geometry.SetBody(info.m_mesh.vertices,info.m_mesh.triangles);
                        if(p.Detect) geometry.Detect(info);
                    }
                    catch(Exception e)
                    {
                        geometry=new LampGeometry(bounds);
                        Report(e);
                    }
                }
                var part=new LampGeometry.Surface[7];
                string[] methods=new string[part.Length];
                for(int i=0;i<part.Length;i++) part[i]=geometry.Resolve((Lamp)i,p,settings.Fallback,out methods[i]);
                model.TailPair=part[0]!=null && part[1]!=null;
                // One set of anchors for every distance and body LOD. The simplified
                // model contributes only a depth allowance, never new coordinates.
                model.Lenses=DistantLamps.Map(part);
                model.LodClearance=DistantLamps.Clearance(model.Lenses,null,null);
                try
                {
                    var lod=info.m_lodMeshData;
                    if(lod!=null && lod.m_vertices!=null && lod.m_triangles!=null && lod.m_triangles.Length>=3)
                        model.LodClearance=DistantLamps.Clearance(model.Lenses,lod.m_vertices,lod.m_triangles);
                    else if(info.m_lodMesh && info.m_lodMesh.isReadable)
                        model.LodClearance=DistantLamps.Clearance(model.Lenses,info.m_lodMesh.vertices,info.m_lodMesh.triangles);
                }
                catch(Exception e) { Report(e); }
                if(model.TailPair) model.Tail=Combine(part[0],part[1]);
                model.High=Combine(part[2],null);
                model.Left=Combine(part[3],part[5]);
                model.Right=Combine(part[4],part[6]);
                model.HasIndicators=model.Left && model.Right;
                model.Suppress=settings.Suppress && p.Suppress;
                model.Period=settings.PeriodFor(name);
                model.Intensity=p.Intensity;
                model.RefreshColors();
                cache[info]=model;
                if(settings.LogModels)
                    Debug.Log("[VehicleLamp] "+name+" | TL TR High RL RR FL FR: "+string.Join(" ",methods));
            }
            catch(Exception e) { cache[info]=null; model.Dispose(); Report(e); }
        }

        private static void EmitRear(Mesh mesh,Matrix4x4 matrix,int layer,Vector4 color)
        {
            if(!mesh || settings.RearColor.IsBlack) return;
            bool classic=settings.RearColor.IsRed;
            block.SetVector(classic ? tint : indicatorTint,color);
            Graphics.DrawMesh(mesh,matrix,classic ? material : customRear,layer,null,0,block,false,false);
        }

        private static void EmitSignal(Mesh mesh,Matrix4x4 matrix,int layer,Vector4 color)
        {
            if(!mesh || settings.IndicatorColor.IsBlack) return;
            indicatorBlock.SetVector(indicatorTint,color);
            Graphics.DrawMesh(mesh,matrix,indicator,layer,null,0,indicatorBlock,false,false);
        }

        internal static void Draw(RenderManager.CameraInfo camera, VehicleInfo info, Vector3 pos, Quaternion rot,
            Vector3 sway, ref Vector4 lights, Vector3 velocity, float acceleration, Vehicle.Flags flags, ushort id)
        {
            if(!info || (info.m_vehicleType & (VehicleInfo.VehicleType.Car | VehicleInfo.VehicleType.Trolleybus))==0 ||
                (flags & (Vehicle.Flags.Spawned | Vehicle.Flags.Inverted | Vehicle.Flags.InsideBuilding))!=Vehicle.Flags.Spawned ||
                (camera.m_layerMask & (1<<info.m_prefabDataLayer))==0 ||
                Singleton<InfoManager>.instance.CurrentMode!=InfoManager.InfoMode.None) return;
            Model model;
            bool known=cache.TryGetValue(info,out model);
            if(known && model!=null && !model.HasIndicators) lights.z=lights.w=0;
            Vector3 toCamera;
            var detail=DistantLamps.Select(camera,pos,info.m_lodRenderDistance,settings,out toCamera);
            if(detail==DistantLamps.Detail.Hidden) return;
            bool lod=detail==DistantLamps.Detail.Lod;
            if(!known)
            {
                Profile p;
                if(settings.Models.TryGetValue(info.name,out p) && !p.Enabled)
                {
                    cache.Add(info,null);
                    return;
                }
                // Suppress unverified direction channels during the short analysis queue.
                model=new Model();
                cache.Add(info,model);
                pending.Enqueue(info);
                lights.z=lights.w=0;
                return;
            }
            if(model==null || model.Period<=0 || !material || id>=drivers.Length) return;
            var sim=Singleton<SimulationManager>.instance;
            double now=((double)sim.m_referenceFrameIndex+sim.m_referenceTimer)/60.0;
            var vehicles=Singleton<VehicleManager>.instance.m_vehicles.m_buffer;
            Driver d=drivers[id];
            float speed=velocity.magnitude;
            if(d.Model!=model || now-d.Last>1.5 || now<d.Last || (d.Position-pos).sqrMagnitude>1600)
                d=new Driver { Model=model };
            d.Position=pos;
            d.Last=now;
            Signal native=LampLogic.Read(lights);
            if(!settings.Predict || !model.HasIndicators)
            {
                d.Route=Signal.None;
                d.Turn=new WaitingTurn();
            }
            if(settings.Predict && model.HasIndicators && now>=d.NextCheck)
            {
                d.NextCheck=now+(lod ? 0.20 : 0.08);
                d.Route=Signal.None;
                ushort leader=id;
                for(int i=0;i<8 && vehicles[leader].m_leadingVehicle!=0;i++)
                    leader=vehicles[leader].m_leadingVehicle;
                if(leader==id)
                {
                    bool junction;
                    float distance=Math.Min(55,Math.Max(30,speed*settings.LookAhead+5));
                    Signal planned=RouteSignals.Predict(ref vehicles[id],pos,rot*Vector3.forward,distance,
                                                        speed<=1.5f,out junction);
                    d.Route=d.Turn.Update(vehicles[id].m_path,pos,speed,now,planned,junction);
                }
                else if(leader<drivers.Length && drivers[leader].Model!=null && now-drivers[leader].Last<0.5)
                    d.Route=drivers[leader].Logic.Direction;
            }
            d.Logic.Step(settings,now,speed,LampLogic.Deceleration(acceleration),d.Route,native,blinkClock,model.Period);
            drivers[id]=d;
            bool rearOn=d.Logic.Red(settings,sim.m_isNightTime)>0;
            Signal signal=model.HasIndicators ? d.Logic.Blink(blinkClock,model.Period) : Signal.None;
            if(rearOn || signal!=Signal.None)
            {
                Vector3 scale=Vector3.one;
                Matrix4x4 matrix=info.m_vehicleAI.CalculateBodyMatrix(flags,ref pos,ref rot,ref scale,ref sway);
                int layer=info.m_prefabDataLayer;
                bool parallel=lod && DistantLamps.Parallel(camera);
                float distance=lod ? toCamera.magnitude : 0;
                float projectionScale=lod ? DistantLamps.BiasDepth(ref matrix,camera.m_position,
                    camera.m_forward,parallel,distance,model.LodClearance) : 1;
                if(lod && DistantLamps.Collecting(camera))
                {
                    var lenses=model.Lenses;
                    float facing=Vector3.Dot(parallel ? -camera.m_forward : toCamera,matrix.MultiplyVector(Vector3.forward));
                    float radius=DistantLamps.MinRadius(distance);
                    if(rearOn && !settings.RearColor.IsBlack && facing<0)
                    {
                        bool classic=settings.RearColor.IsRed;
                        Material rear=classic ? material : customRear;
                        int property=classic ? tint : indicatorTint;
                        Vector4 color=d.Logic.Braking ? model.BrakeTint : model.TailTint;
                        if(model.TailPair)
                        {
                            DistantLamps.Add(lenses[(int)Lamp.TailLeft],facing,radius,projectionScale,ref matrix,layer,rear,property,color);
                            DistantLamps.Add(lenses[(int)Lamp.TailRight],facing,radius,projectionScale,ref matrix,layer,rear,property,color);
                        }
                        if(d.Logic.Braking)
                            DistantLamps.Add(lenses[(int)Lamp.High],facing,radius,projectionScale,ref matrix,layer,rear,property,color);
                    }
                    if(signal!=Signal.None && !settings.IndicatorColor.IsBlack)
                    {
                        int left=facing>0 ? (int)Lamp.FrontLeft : (int)Lamp.RearLeft;
                        if((signal & Signal.Left)!=0)
                            DistantLamps.Add(lenses[left],facing,radius,projectionScale,ref matrix,layer,indicator,indicatorTint,model.SignalTint);
                        if((signal & Signal.Right)!=0)
                            DistantLamps.Add(lenses[left+1],facing,radius,projectionScale,ref matrix,layer,indicator,indicatorTint,model.SignalTint);
                    }
                }
                else
                {
                    if(rearOn) EmitRear(model.Tail,matrix,layer,d.Logic.Braking ? model.BrakeTint : model.TailTint);
                    if(d.Logic.Braking) EmitRear(model.High,matrix,layer,model.BrakeTint);
                    if((signal & Signal.Left)!=0) EmitSignal(model.Left,matrix,layer,model.SignalTint);
                    if((signal & Signal.Right)!=0) EmitSignal(model.Right,matrix,layer,model.SignalTint);
                }
            }
            LampLogic.Mask(ref lights,model.TailPair,model.HasIndicators,model.Suppress);
        }
    }
}
