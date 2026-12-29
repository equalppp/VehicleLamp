using System;
using System.Reflection;
using System.IO;
using VehicleLamp;
using UnityEngine;

class Checks
{
    static int tests;
    static void Check(bool ok,string name)
    {
        if(!ok) throw new Exception("Failed: "+name);
        Console.WriteLine("PASS "+name); tests++;
    }
    static void Main()
    {
        var s=new VehicleLamp.Settings();
        var d=new LampLogic();
        d.Step(s,0,12,0,Signal.None,Signal.None,0,0.60);
        Check(d.Red(s,false)==0,"day cruise");
        Check(d.Red(s,true)==s.Tail,"night cruise");
        d.Step(s,0.1,11,0.45f,Signal.None,Signal.None,0.1,0.60);
        Check(!d.Braking,"slight deceleration");
        d.Step(s,0.2,10,LampLogic.Deceleration(-0.10f),Signal.None,Signal.None,0.2,0.60);
        Check(d.Braking && d.Red(s,true)==s.Brake && d.Red(s,false)==s.Brake,"hard braking day/night");
        d.Step(s,0.6,9,0.8f,Signal.None,Signal.None,0.6,0.60);
        Check(d.Braking,"hysteresis");
        d.Step(s,0.8,9,0,Signal.None,Signal.None,0.8,0.60);
        Check(d.Braking,"hold");
        d.Step(s,1.0,10,-1,Signal.None,Signal.None,1.0,0.60);
        Check(!d.Braking,"acceleration");
        d.Step(s,2,0,0,Signal.None,Signal.None,2,0.60);
        Check(d.Braking,"stopped");
        d.Step(s,4,0.1f,0,Signal.Left,Signal.None,4,0.60);
        Check(d.Braking && d.Blink(4,0.60)==Signal.Left,"waiting at junction");
        Check(d.Blink(4.38,0.60)==Signal.None && d.Blink(4.76,0.60)==Signal.Left,"blink cycle");
        d.Step(s,4.5,3,-1,Signal.None,Signal.Right,4.5,0.60);
        Check(d.Direction==Signal.Left,"countersteer");
        d.Step(s,5,4,0,Signal.None,Signal.Right,5,0.60);
        Check(d.Direction==Signal.Right,"native right");
        d.Step(s,5.6,4,0,Signal.None,Signal.None,5.6,0.60);
        Check(d.Direction==Signal.None,"signal off");
        var p=VehicleLamp.Settings.Parse("<VehicleLamp brakeOn='0.5' hold='20'><Vehicle name='test' intensity='1.4'><High x='0' y='1.3' z='-2'/></Vehicle></VehicleLamp>");
        Check(p.BrakeOff<=p.BrakeOn && p.Hold==2 && p.Models["test"].Points[Lamp.High].z==-2,"profile and clamps");
        string xml=(string)typeof(VehicleLamp.Settings).GetField("Template",BindingFlags.NonPublic | BindingFlags.Static).GetRawConstantValue();
        Check(VehicleLamp.Settings.Parse(xml).BrakeOn==s.BrakeOn,"default XML");
        var fwd=new Vector3(0,0,1);
        var right=new Vector3(1,0,0);
        var zero=new Vector3();
        Check(RouteSignals.Classify(fwd,fwd,right*3,false)==Signal.Right,"right lane change");
        Check(RouteSignals.Classify(fwd,fwd,-right*3,false)==Signal.Left,"left lane change");
        Check(RouteSignals.Classify(fwd,fwd,right*0.2f,false)==Signal.None,"no lane change");
        Check(RouteSignals.Classify(fwd,-right,zero,true)==Signal.Left,"left turn");
        Check(RouteSignals.Classify(fwd,right,zero,true)==Signal.Right,"right turn");
        Check(RouteSignals.Classify(fwd,right,zero,false)==Signal.None,"road bend");
        Check(RouteSignals.Converging(fwd,fwd,3*right,10*fwd+right,right)==Signal.Right,"new lane targeted before right shift");
        Check(RouteSignals.Converging(fwd,fwd,-3*right,10*fwd-right,-right)==Signal.Left,"new lane targeted before left shift");
        Check(RouteSignals.Converging(fwd,fwd,3*right,10*fwd,3*right)==Signal.None,"parallel travel");
        Check(RouteSignals.Converging(fwd,fwd,3*right,-10*fwd+right,right)==Signal.None,"target behind");
        ColorsAndStops();
        Brightness();
        DistanceChecks();
        VehicleDistance();
        Alignment();
        Timing();
        Options();
        Geometry();
        var prefix=typeof(Patcher).GetMethod("Prefix", BindingFlags.NonPublic|BindingFlags.Static);
        var target=typeof(Vehicle).GetMethod("RenderInstance",BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static);
        Check(target!=null && target.GetParameters().Length==16,"CS1 static RenderInstance");
        foreach(var arg in prefix.GetParameters())
        {
            Type t=arg.ParameterType;
            if(t.IsByRef) t=t.GetElementType();
            Check(Array.Exists(target.GetParameters(),x=>x.Name==arg.Name && x.ParameterType==t),"patch parameter "+arg.Name);
        }
        Console.WriteLine(tests+" checks passed");
    }


    static void DistanceChecks()
    {
        Check(new VehicleLamp.Settings().Distance==400,"default distance");
        foreach(string version in new string[]{"2.0","2.1","2.2","2.3","2.4"})
        {
            var prev=VehicleLamp.Settings.Parse("<VehicleLamp version='"+version+"' distance='140'/>");
            Check(prev.Distance==400,"upgrade default distance "+version);
        }
        Check(VehicleLamp.Settings.Parse("<VehicleLamp distance='140'/>").Distance==400,"pre-version distance");
        Check(VehicleLamp.Settings.Parse("<VehicleLamp version='2.4' distance='300'/>").Distance==300,"preserve custom distance");
        Check(VehicleLamp.Settings.Parse("<VehicleLamp distance='1234'/>").Distance==1000,"upper distance limit");
        Check(VehicleLamp.Settings.Parse("<VehicleLamp distance='-9'/>").Distance==10,"lower distance limit");
        string path=Path.Combine(Directory.GetCurrentDirectory(),Guid.NewGuid().ToString("N")+".xml");
        try
        {
            File.WriteAllText(path,"<VehicleLamp version='2.4' distance='140' rearColor='#112233' amber='15' brake='12'/>");
            var s=VehicleLamp.Settings.SaveAt(path,"tail","1.4");
            Check(s.Distance==400 && s.RearColor.Hex=="#112233" && s.Amber==15 && s.Brake==12,"migration on other setting edit");
            s=VehicleLamp.Settings.SaveAt(path,"distance","140");
            Check(s.Distance==140 && VehicleLamp.Settings.Parse(File.ReadAllText(path)).Distance==140,"new 140 m choice persists");
            VehicleLamp.Settings.SaveAt(path,"distance","1000");
            s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(s.Distance==1000 && s.Tail==1.4f && s.Amber==15 && s.RearColor.Hex=="#112233","max distance persists alongside color and intensity");
        }
        finally { if(File.Exists(path)) File.Delete(path); }
        Check(DistantLamps.MinRadius(10)==0.055f && DistantLamps.MinRadius(1000)==0.34f &&
              DistantLamps.MinRadius(400)>DistantLamps.MinRadius(200),"distant lamp size bounded");
        var surf=new LampGeometry.Surface();
        surf.Add(new Vector3(-0.1f,0,-1.9f),new Vector3(0.1f,0,-1.9f),new Vector3(0,0.3f,-1.9f));
        var lens=DistantLamps.Split(surf,false)[0];
        Check((lens.Center-new Vector3(0,0.1f,-1.9f)).sqrMagnitude<0.000001f,"rear light centroid");
        Check(DistantLamps.Visible(lens,-10) && !DistantLamps.Visible(lens,10),"rear visibility");
        var front=DistantLamps.Split(surf,true)[0];
        Check(DistantLamps.Visible(front,10) && !DistantLamps.Visible(front,-10),"front visibility");
        var parts=new LampGeometry.Surface[7];
        parts[(int)Lamp.TailLeft]=surf;
        var mapped=DistantLamps.Map(parts);
        Check(mapped[(int)Lamp.FrontLeft].Length==0 && mapped[(int)Lamp.RearRight].Length==0,
              "no phantom indicator at distance");
        var data=new DistantLamps.Geometry();
        data.Add(Vector3.zero,Vector3.right,Vector3.up);
        Check(data.Points.Count==4 && data.Indices.Count==6 && data.Points[2]==new Vector3(1,1,0),"lamp quad");
        for(int i=4;i<DistantLamps.MaxVertices;i+=4) data.Add(Vector3.zero,Vector3.right,Vector3.up);
        Check(data.Points.Count==64000 && data.Indices.Count==96000 && data.Indices[95999]==63999 &&
              data.Uv.Count==64000 && data.White.Count==64000,"16-bit mesh batch limit");
        data.Clear();
        Check(data.Points.Count==0 && data.Indices.Count==0 && data.Uv.Count==0 && data.White.Count==0,"batch reuse");
        var end=typeof(VehicleManager).GetMethod("EndRenderingImpl",BindingFlags.NonPublic|BindingFlags.Public|
            BindingFlags.Instance|BindingFlags.DeclaredOnly,null,new Type[]{typeof(RenderManager.CameraInfo)},null);
        Check(end!=null && end.ReturnType==typeof(void),"CS1 vehicle render pass signature");
    }

    static void VehicleDistance()
    {
        var camera=new RenderManager.CameraInfo();
        camera.m_position=new Vector3(15,4,35);
        camera.m_forward=Vector3.forward;
        var auto=new VehicleLamp.Settings();
        Vector3 toward;
        Check(auto.FollowVehicleDistance,"vehicle visibility is the default limit");
        Vector3 close=camera.m_position+Vector3.forward*100;
        Vector3 middle=camera.m_position+Vector3.forward*160;
        Vector3 far=camera.m_position+Vector3.forward*1250;
        Check(DistantLamps.Select(camera,close,80,auto,out toward)==DistantLamps.Detail.Lod,
              "short vehicle LOD switches before 140 m");
        Check(DistantLamps.Select(camera,middle,240,auto,out toward)==DistantLamps.Detail.Full,
              "long vehicle LOD keeps full lights past 140 m");
        Check(DistantLamps.Select(camera,middle,80,auto,out toward)==DistantLamps.Detail.Lod &&
              DistantLamps.Select(camera,middle,600,auto,out toward)==DistantLamps.Detail.Full,
              "two vehicle prefabs at the same position have respective LODs");
        Check(DistantLamps.Select(camera,far,240,auto,out toward)==DistantLamps.Detail.Lod &&
              DistantLamps.Select(camera,far,1800,auto,out toward)==DistantLamps.Detail.Full,
              "submitted vehicles beyond 1000 m retain lights");
        Check(DistantLamps.Select(camera,middle,180,auto,out toward)==DistantLamps.Detail.Full,
              "centered vehicle uses detailed mesh");
        camera.m_forward=new Vector3(0.6f,0,0.8f);
        Check(DistantLamps.Select(camera,middle,180,auto,out toward)==DistantLamps.Detail.Lod,
              "CS1 camera angle changes LOD at constant distance");
        int checks=0,full=0,simple=0;
        foreach(float angle in new float[]{0,0.15f,-0.35f,0.6f,-0.7f})
        foreach(float slope in new float[]{0,-0.3f,-0.8f})
        foreach(float vehicleDistance in new float[]{0,65,140,240,400,850,1500})
        foreach(float distance in new float[]{10,64.99f,65,65.01f,139.99f,140,140.01f,240,399,400,401,1000,1200,2000})
        {
            camera.m_forward=new Vector3(angle,slope,1).normalized;
            Vector3 position=camera.m_position+Vector3.forward*distance;
            var level=DistantLamps.Select(camera,position,vehicleDistance,auto,out toward);
            bool game=camera.CheckRenderDistance(position,vehicleDistance);
            if(level!=(game ? DistantLamps.Detail.Full : DistantLamps.Detail.Lod) ||
               toward!=camera.m_position-position) throw new Exception("LOD disagrees with vehicle render check");
            if(game) full++; else simple++;
            checks++;
        }
        Console.WriteLine("Vehicle LOD comparisons "+checks+" full "+full+" LOD "+simple);
        Check(checks==1470 && full>0 && simple>0,"vehicle LOD boundary and camera sweep");
        camera.m_forward=Vector3.forward;
        string path=Path.Combine(Directory.GetCurrentDirectory(),Guid.NewGuid().ToString("N")+".xml");
        try
        {
            File.WriteAllText(path,"<VehicleLamp version='2.6' distance='140' amber='15' rearColor='#112233'><Vehicle name='Sedan' intensity='2'/></VehicleLamp>");
            var s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(s.FollowVehicleDistance && s.Distance==140 && DistantLamps.Select(camera,middle,240,s,out toward)==DistantLamps.Detail.Full,
                  "2.6 automatic upgrade retains earlier manual cap");
            s=VehicleLamp.Settings.SaveAt(path,"followVehicleDistance","false");
            s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(!s.FollowVehicleDistance && s.Distance==140 && DistantLamps.Select(camera,middle,240,s,out toward)==DistantLamps.Detail.Hidden,
                  "disabling automatic range restores prior cap on reload");
            foreach(int cap in new int[]{10,140,400,1000})
            {
                s=VehicleLamp.Settings.SaveAt(path,"distance",cap.ToString());
                var edge=camera.m_position+Vector3.forward*cap;
                Check(DistantLamps.Select(camera,edge,cap*2,s,out toward)==DistantLamps.Detail.Full &&
                      DistantLamps.Select(camera,edge,cap/2,s,out toward)==DistantLamps.Detail.Lod &&
                      DistantLamps.Select(camera,edge+Vector3.forward,cap*2,s,out toward)==DistantLamps.Detail.Hidden,
                      "manual range limits visibility only "+cap);
            }
            VehicleLamp.Settings.SaveAt(path,"followVehicleDistance","true");
            s=VehicleLamp.Settings.SaveAt(path,"tail","2.1");
            s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(s.FollowVehicleDistance && s.Distance==1000 && s.Amber==15 && s.Tail==2.1f &&
                  s.RearColor.Hex=="#112233" && s.Models["Sedan"].Intensity==2 &&
                  DistantLamps.Select(camera,far,240,s,out toward)==DistantLamps.Detail.Lod,
                  "re-enable automatic range preserves custom profile and colors");
        }
        finally { if(File.Exists(path)) File.Delete(path); }
    }

    static Vector2 Project(Vector3 world,Vector3 eye,Vector3 right,Vector3 up,Vector3 forward,bool parallel,float range)
    {
        Vector3 ray=world-eye;
        // Approximate pixel coordinates with focal length 1600 px, at the same
        // screen scale in perspective and orthographic modes.
        float scale=1600f/(parallel ? range : Vector3.Dot(ray,forward));
        return new Vector2(Vector3.Dot(ray,right)*scale,Vector3.Dot(ray,up)*scale);
    }

    static void Alignment()
    {
        var parts=new LampGeometry.Surface[7];
        var pair=parts[0]=new LampGeometry.Surface();
        foreach(float x in new float[]{-0.7f,-0.3f})
            pair.Add(new Vector3(x-0.1f,0.7f,-1.9f),new Vector3(x+0.1f,0.7f,-1.9f),new Vector3(x,0.85f,-1.9f));
        var groups=DistantLamps.Map(parts);
        Check(groups[0].Length==2 && Math.Abs(groups[0][0].Center.x+0.7f)<0.00001f &&
              Math.Abs(groups[0][1].Center.x+0.3f)<0.00001f,"separate units stay on their respective lenses");
        var left=groups[0][0].Center;
        Vector3[] panel={new Vector3(-2,0,-2.2f),new Vector3(2,0,-2.2f),new Vector3(0,3,-2.2f),
                         new Vector3(-2,0,-4),new Vector3(2,0,-4),new Vector3(0,3,-4)};
        int[] faces={-1,0,1,0,1,2,3,4,5,1,2,18};
        float lodBias=DistantLamps.Clearance(groups,panel,faces);
        Check(Math.Abs(lodBias-0.34f)<0.00001f && groups[0][0].Center==left,"30 cm deeper LOD keeps XYZ and only affects depth allowance");
        Check(groups[0][0].Cover(panel,new int[]{-1,0,1,3,4,5,1,2,18})==0,"ignore invalid or remote triangles");
        Check(DistantLamps.Clearance(groups,null,null)==0.06f && groups[0][0].Center==left,"missing LOD data leaves anchors alone");
        var frontLens=new DistantLamps.Lens(new Vector3(0.7f,0.75f,1.9f),0.05f,true);
        Check(frontLens.Cover(panel,faces)==0,"opposite panel does not push front lenses");
        for(int p=0;p<3;p++) panel[p].z=2.58f;
        Check(Math.Abs(frontLens.Cover(panel,faces)-0.68f)<0.00001f,"front panel cover");
        groups[5]=new DistantLamps.Lens[]{frontLens};
        Check(DistantLamps.Clearance(groups,panel,faces)==0.55f,"limit depth allowance");
        var strips=new LampGeometry.Surface();
        foreach(int i in new int[]{0,2,1})
        {
            Vector3 a=new Vector3(-0.8f+0.1f*i,0.7f,-1.9f), b=a+0.1f*Vector3.right;
            Vector3 c=b+0.1f*Vector3.up, d=a+0.1f*Vector3.up;
            strips.Add(a,b,c); strips.Add(c,d,a);
        }
        var joined=DistantLamps.Split(strips,false);
        Check(joined.Length==1 && Math.Abs(joined[0].Center.x+0.65f)<0.00001f,"a bridging UV strip joins a continuous light");
        var bits=new LampGeometry.Surface();
        for(int i=0;i<45;i++)
        {
            Vector3 v=new Vector3(i*0.05f,1,2);
            bits.Add(v,v+Vector3.right*0.02f,v+Vector3.up*0.02f);
        }
        Check(DistantLamps.Split(bits,true).Length==8,"fragmented assets have bounded distant geometry");
        Check(DistantLamps.Split(null,true).Length==0 && DistantLamps.Split(new LampGeometry.Surface(),false).Length==0,
              "missing and empty surfaces do not create lights");
        var stock=VehicleLamp.Settings.Parse("<VehicleLamp version='2.5' distance='140' amber='16'/>");
        Check(stock.Distance==140 && stock.Amber==16,"2.5 user settings retained");
        var g=new DistantLamps.Geometry();
        int cases=0;
        float worst=0;
        foreach(float range in new float[]{35,95,139.99f,140,140.01f,260,400,1000})
        foreach(bool parallel in new bool[]{false,true})
        foreach(float angle in new float[]{0,0.7f,1.65f,2.9f})
        foreach(float elevation in new float[]{0.07f,0.6f,1.1f})
        foreach(float side in new float[]{-0.65f,0.15f,0.9f})
        {
            float yaw=(float)Math.Cos(angle), turn=(float)Math.Sin(angle);
            Vector3 center=new Vector3(2950,38,-3270);
            Vector3 fwd=new Vector3(turn,0.13f,yaw).normalized;
            Vector3 lateral=new Vector3(yaw,0,-turn);
            Vector3 top=Vector3.Cross(fwd,lateral);
            var body=new Matrix4x4();
            body.m00=lateral.x; body.m10=lateral.y; body.m20=lateral.z;
            body.m01=top.x; body.m11=top.y; body.m21=top.z;
            body.m02=fwd.x; body.m12=fwd.y; body.m22=fwd.z;
            body.m03=center.x; body.m13=center.y; body.m23=center.z; body.m33=1;
            Vector3 toward=(side*lateral+elevation*top-fwd).normalized;
            Vector3 eye=center+range*toward;
            Vector3 forward=(-toward+0.18f*lateral).normalized;
            Vector3 right=Vector3.Cross(Vector3.up,forward).normalized;
            Vector3 up=Vector3.Cross(forward,right);
            var regular=body;
            var lod=body;
            float radius=DistantLamps.MinRadius(range);
            float normalScale=1;
            float lodScale=DistantLamps.BiasDepth(ref lod,eye,forward,parallel,range,lodBias);
            foreach(var lens in new DistantLamps.Lens[]{groups[0][0],groups[0][1],frontLens})
            {
                Vector3 at=body.MultiplyPoint3x4(lens.Center);
                Vector2 original=Project(at,eye,right,up,forward,parallel,range);
                Vector2 adjusted=Project(lod.MultiplyPoint3x4(lens.Center),eye,right,up,forward,parallel,range);
                worst=Math.Max(worst,(original-adjusted).magnitude);
                g.Clear();
                g.AddLens(lens,ref regular,right,up,radius,normalScale);
                g.AddLens(lens,ref lod,right,up,radius,lodScale);
                for(int j=0;j<4;j++)
                {
                    Vector2 a=Project(g.Points[j],eye,right,up,forward,parallel,range);
                    Vector2 b=Project(g.Points[j+4],eye,right,up,forward,parallel,range);
                    worst=Math.Max(worst,(a-b).magnitude);
                }
                Vector2 projectedCenter=Project((g.Points[4]+g.Points[6])*0.5f,eye,right,up,forward,parallel,range);
                worst=Math.Max(worst,(projectedCenter-original).magnitude);
                if(!(Vector3.Dot(at-lod.MultiplyPoint3x4(lens.Center),forward)>0))
                    throw new Exception("Depth bias must move toward the eye");
                cases++;
            }
        }
        Console.WriteLine("Projection cases "+cases+", maximum difference in pixels "+worst);
        Check(cases==1728 && worst<0.05f,"screen positions stable across body LOD, camera angle, range and projection");
    }

    static void Brightness()
    {
        var max=VehicleLamp.Settings.Parse("<VehicleLamp version='2.4' tail='99' brake='99' amber='99'/>");
        Check(max.Tail==8 && max.Brake==16 && max.Amber==16,"all slider maxima doubled");
        var min=VehicleLamp.Settings.Parse("<VehicleLamp tail='0' brake='0' amber='0'/>");
        Check(min.Tail==0.05f && min.Brake==0.05f && min.Amber==0.05f,"unchanged lower bounds");
        var old=VehicleLamp.Settings.Parse("<VehicleLamp version='2.3' tail='4' brake='8' amber='8'/>");
        Check(old.Tail==4 && old.Brake==8 && old.Amber==8,"2.3 settings are not auto-boosted");
        var blue=new LampColor(0,0,255);
        foreach(float intensity in new float[]{0.05f,1f,6f})
        {
            bool compatible=true, monotone=true, ratios=true;
            float last=0;
            for(int n=1;n<=320;n++)
            {
                float v=n*0.05f;
                float x=v*intensity;
                float l=LampColor.IndicatorLevel(v,intensity);
                if(v<=8) compatible &= Math.Abs(l-1.54f*x/(x+0.60f))<0.00001f;
                if(v<=4) compatible &= Math.Abs(blue.RearTint(v,true,false,4,intensity).z-1.55f*x/(x+1.12f))<0.00001f;
                monotone &= l>last;
                last=l;
                var tint=LampColor.Orange.IndicatorTint(v,true,false,intensity);
                ratios &= Math.Abs(tint.y/tint.x-0.42327f)<0.0001f && tint.z==0 && tint.w==1;
            }
            Check(compatible,"2.3 response retained, intensity "+intensity);
            Check(monotone && ratios,"all 320 indicator steps increase with same input hue, intensity "+intensity);
            Check(Math.Abs(LampColor.IndicatorLevel(16,intensity)-2*LampColor.IndicatorLevel(8,intensity))<0.0001f,
                "signal and hazard maximum gain x2, intensity "+intensity);
            foreach(float limit in new float[]{4,8})
            {
                var a=blue.RearTint(limit,true,false,limit,intensity);
                var b=blue.RearTint(2*limit,true,false,limit,intensity);
                var r=LampColor.Red.RearTint(2*limit,true,true,limit,intensity);
                Check(Math.Abs(b.z-2*a.z)<0.00001f && Math.Abs(r.x-limit*intensity)<0.00001f,
                    "custom and red maximum gain x2, old limit "+limit+" intensity "+intensity);
            }
        }
    }

    static void ColorsAndStops()
    {
        LampColor parsed;
        Check(LampColor.TryParse(" #ffAe00 ",out parsed) && parsed.Hex=="#FFAE00","hex color normalized");
        Check(LampColor.TryParse("00bB22",out parsed) && parsed.G==187 && parsed.B==34,"hex without prefix");
        Check(!LampColor.TryParse("#abcd",out parsed) && !LampColor.TryParse("00zz00",out parsed) &&
              !LampColor.TryParse("#FFFFFFFF",out parsed) && !LampColor.TryParse(null,out parsed),"reject incomplete or invalid color");
        var rgb=LampColor.Red.WithChannel(0,-3).WithChannel(1,80).WithChannel(2,256);
        Check(rgb.Hex=="#0050FF","RGB sliders independent with clamping");
        Check(LampColor.Red.IsRed && !rgb.IsRed && !LampColor.Orange.IsRed,"rear material selection");
        Check(new LampColor(0,0,0).IsBlack && !rgb.IsBlack,"black suppresses added light");
        Check(Math.Abs(LampColor.IndicatorLevel(2.2f)-1.21f)<0.0001f,"21 percent brighter at the old default");
        var amber=LampColor.Orange.IndicatorTint(2.2f,false,false);
        Check(amber.x>1 && Math.Abs(amber.y/amber.x-174f/255)<0.001f &&
              amber.z==0 && amber.w==1,"default orange hue preserved");
        var linear=LampColor.Orange.IndicatorTint(2.2f,true,false);
        double encoded=1.055*Math.Pow(linear.y/linear.x,1/2.4)-0.055;
        Check(Math.Abs(encoded-amber.y/amber.x)<0.001 && linear.w==1,"linear orange hue matches gamma target");
        var fallback=LampColor.Orange.IndicatorTint(2.2f,false,true);
        Check(Math.Abs(fallback.y*2-amber.y)<0.0001f && fallback.w==1,"particle tint compensation");
        bool valid=true;
        float prev=0;
        foreach(float power in new float[]{0.05f,0.5f,1,2.2f,4,8,48})
        {
            // The previous maximum effective power 48 was slider 8 times profile 6.
            var c=LampColor.Orange.IndicatorTint(Math.Min(8f,power),false,false,Math.Max(1f,power/8f));
            valid &= c.x>prev && c.y/c.x>0.67f && c.y<0.84f && c.z==0 && c.w==1;
            prev=c.x;
        }
        Check(valid,"orange stays distinct across the original slider and profile range");
        var blueSignal=new LampColor(0,0,255).IndicatorTint(2.2f,true,false);
        Check(blueSignal.x==0 && blueSignal.y==0 && blueSignal.z>1,"arbitrary indicator color without orange leakage");
        var green=new LampColor(0,255,0);
        var greenTail=green.RearTint(0.95f,true,false);
        var greenBrake=green.RearTint(2.4f,true,false);
        Check(greenTail.x==0 && greenTail.y>0 && greenTail.z==0 &&
            greenBrake.y>greenTail.y && greenBrake.x==0 && greenBrake.z==0,"custom rear hue and brighter braking");
        Check(Math.Abs(LampColor.Red.RearTint(2.4f,true,true).x-1.2f)<0.0001f,"original red brightness retained");
        var settings=new VehicleLamp.Settings();
        var pos=Vector3.zero;
        foreach(Signal side in new Signal[]{Signal.Left,Signal.Right})
        {
            var wait=new WaitingTurn();
            var d=new LampLogic();
            wait.Update(10,pos,4,0,side,true);
            int count=0;
            bool on=false,ok=true;
            for(int i=0;i<6000;i++)
            {
                double t=i/100.0;
                Signal held=wait.Update(10,pos,0,t+0.5,Signal.None,false);
                d.Step(settings,t,0,0,held,Signal.None,t,0.6);
                var blink=d.Blink(t,0.6);
                ok &= d.Direction==side && (blink==side || blink==Signal.None) &&
                        d.Red(settings,false)==settings.Brake && d.Red(settings,true)==settings.Brake;
                if(blink==side && !on) count++;
                on=blink==side;
            }
            Check(ok && count==100,"60s stopped with steady brake and 100 flashes "+side);
            Check(wait.Update(10,pos,2,61,Signal.None,false)==Signal.None,"release after departure "+side);
            Check(wait.Update(10,pos,0,62,side,true)==side,"turn first detected at standstill "+side);
            Check(wait.Update(10,pos,0,63,Signal.None,true)==Signal.None,"straight path clears previous turn "+side);
            wait.Update(10,pos,0,64,side,true);
            Check(wait.Update(11,pos,0,65,Signal.None,false)==Signal.None,"route change clears waiting turn "+side);
        }
        var stop=new WaitingTurn();
        stop.Update(11,pos,3,0,Signal.Left,false);
        Check(stop.Update(11,pos,0,1,Signal.None,false)==Signal.None,"lane change is not latched at a stop");
        stop.Update(11,pos,0,2,Signal.Right,true);
        Check(stop.Update(0,pos,0,3,Signal.None,false)==Signal.None,"lost path clears the turn");
        var steady=new LampLogic();
        steady.Step(settings,0,0,0,Signal.Left,Signal.Both,0,0.60);
        Check(steady.Blink(0.1,0.60)==Signal.Both && steady.Braking,"hazards override a stopped turn");
        steady.Step(settings,1.3,0,0,Signal.Left,Signal.None,1.3,0.60);
        Check(steady.Blink(1.3,0.60)==Signal.Left && steady.Braking,"resume waiting turn after hazards");
    }

    static void Timing()
    {
        var s=new VehicleLamp.Settings();
        var rates=new System.Collections.Generic.Dictionary<int,bool>();
        bool stable=true,range=true;
        for(int i=0;i<1000;i++)
        {
            string model="model"+i;
            double period=s.PeriodFor(model);
            int rate=(int)Math.Round(60/period);
            rates[rate]=true;
            range &= rate>=86 && rate<=114;
            stable &= period==new VehicleLamp.Settings().PeriodFor(model);
        }
        Check(range && rates.Count==29,"1000 names, all 29 default rates from 86 through 114");
        Check(stable,"stable per prefab");
        foreach(int rate in new int[]{60,86,100,114,120})
        {
            s.Rate=rate; s.Spread=0;
            double period=s.PeriodFor("test");
            var d=new LampLogic();
            int flashes=0;
            bool prev=false, sync=true;
            for(int i=0;i<7200;i++)
            {
                double t=i/120.0;
                double sim=t*3;
                Signal pulse=(((int)(sim*60)&16)!=0) ? Signal.Both : Signal.None;
                if(i==0) pulse=Signal.Both;
                d.Step(s,sim,0,0,Signal.Right,pulse,t,period);
                var light=d.Blink(t,period);
                sync &= (light==Signal.Both || light==Signal.None) && d.Braking;
                if(light==Signal.Both && !prev) flashes++;
                prev=light==Signal.Both;
            }
            Check(sync && flashes==rate,"hazards override route at 3x speed, flashes/min "+rate);
        }
        var courtesy=new LampLogic();
        double duration=0.6;
        courtesy.Step(s,0,15,0,Signal.Left,Signal.Both,0,duration);
        courtesy.Step(s,0.42,15,0,Signal.Left,Signal.None,0.42,duration);
        Check(courtesy.Blink(0.42,duration)==Signal.None,"hazards keep off phase against left prediction");
        courtesy.Step(s,0.62,15,0,Signal.Left,Signal.None,0.62,duration);
        Check(courtesy.Blink(0.62,duration)==Signal.Both,"second synchronized courtesy flash");
        courtesy.Step(s,1.1,15,0,Signal.Left,Signal.None,1.1,duration);
        Check(courtesy.Blink(1.1,duration)==Signal.Left,"return to turn signal");
        var input=new Vector4(5,5,5,5);
        Check(LampLogic.Read(input)==Signal.Both,"JapaneseTrafficAI z and w pulses");
        LampLogic.Mask(ref input,true,true,true);
        Check(input.x==5 && input.y==0 && input.z==0 && input.w==0,"mask duplicate lights, preserve headlights");
        input=new Vector4(5,5,5,0);
        Check(LampLogic.Read(input)==Signal.Left,"left lamp channel");
        LampLogic.Mask(ref input,false,false,false);
        Check(input.y==5 && input.z==0 && input.w==0,"no indicator without i, preserve stock brakes");
        input=new Vector4(5,5,0,5);
        Check(LampLogic.Read(input)==Signal.Right,"right lamp channel");
        LampLogic.Mask(ref input,true,true,true);
        Check(input.y==0 && input.z==0 && input.w==0,"identical brake mask during either turn");
    }

    static void Options()
    {
        string path=Path.Combine(Directory.GetCurrentDirectory(),Guid.NewGuid().ToString("N")+".xml");
        try
        {
            File.WriteAllText(path,"<VehicleLamp tail='0.30' brake='1.55' amber='1.3' period='0.75'><!--keep--><Vehicle name='Car' intensity='2'/></VehicleLamp>");
            var s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(s.Tail==0.95f && s.Brake==2.4f && s.Amber==2.2f && s.Rate==100,"legacy defaults upgraded");
            s=VehicleLamp.Settings.SaveAt(path,"tail","0.3");
            s=VehicleLamp.Settings.SaveAt(path,"amber","3.55");
            s=VehicleLamp.Settings.SaveAt(path,"brake","3.15");
            s=VehicleLamp.Settings.SaveAt(path,"predict","false");
            s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(s.Tail==0.3f && s.Amber==3.55f && s.Brake==3.15f && !s.Predict,"sliders survive reload and old value can be reselected");
            Check(s.Models["Car"].Intensity==2 && File.ReadAllText(path).Contains("<!--keep-->"),"preserve car overrides and comments");
            Check(s.RearColor.Hex=="#FF0000" && s.IndicatorColor.Hex=="#FFAE00","old file gets default colors");
            s=VehicleLamp.Settings.SaveAt(path,"rearColor","#9900aa");
            Check(s.RearColor.Hex=="#9900AA" && s.IndicatorColor.Hex=="#FFAE00","rear color independent");
            s=VehicleLamp.Settings.SaveAt(path,"indicatorColor","00aafF");
            s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(s.RearColor.Hex=="#9900AA" && s.IndicatorColor.Hex=="#00AAFF" && s.Amber==3.55f &&
                s.Models["Car"].Intensity==2,"colors, brightness and vehicle overrides survive reload");
            string before=File.ReadAllText(path);
            bool rejected=false;
            try { VehicleLamp.Settings.SaveAt(path,"indicatorColor","#123"); }
            catch(FormatException) { rejected=true; }
            Check(rejected && before==File.ReadAllText(path),"invalid edit leaves file unchanged");
            s=VehicleLamp.Settings.SaveAt(path,"indicatorColor",LampColor.Orange.Hex);
            Check(s.RearColor.Hex=="#9900AA" && s.IndicatorColor.Hex=="#FFAE00","reset only the indicator group");
            s=VehicleLamp.Settings.SaveAt(path,"rearColor",LampColor.Red.Hex);
            Check(s.RearColor.IsRed && s.Amber==3.55f && s.Tail==0.3f,"reset only the rear color");
            s=VehicleLamp.Settings.Parse("<VehicleLamp version='2.1' rearColor='oops' indicatorColor='00FF99' tail='1.9'/>");
            Check(s.RearColor.IsRed && s.IndicatorColor.Hex=="#00FF99" && s.Tail==1.9f,"invalid color in XML has isolated fallback");
            VehicleLamp.Settings.SaveAt(path,"tail","8");
            VehicleLamp.Settings.SaveAt(path,"brake","16");
            VehicleLamp.Settings.SaveAt(path,"amber","16");
            s=VehicleLamp.Settings.Parse(File.ReadAllText(path));
            Check(s.Tail==8 && s.Brake==16 && s.Amber==16 && s.Models["Car"].Intensity==2 &&
                s.RearColor.IsRed && s.IndicatorColor.Hex=="#FFAE00","expanded limits persist alongside profile and color settings");
            s=VehicleLamp.Settings.Parse("<VehicleLamp tail='0.7' brake='3' amber='1.8' period='0.66'/>");
            Check(s.Tail==0.7f && s.Brake==3 && s.Amber==1.8f && s.Rate==91,"legacy custom values preserved");
            s=VehicleLamp.Settings.Parse("<VehicleLamp rate='177' spread='100'/>");
            Check(s.Rate==120 && s.Spread==30 && s.PeriodFor("a")>=0.5,"limit high rate");
            s=VehicleLamp.Settings.Parse("<VehicleLamp rate='10' spread='0'/>");
            Check(s.Rate==60 && s.PeriodFor("a")==1,"limit low rate");
            Check(typeof(VehicleLampMod).GetMethod("OnSettingsUI",new Type[]{typeof(ICities.UIHelperBase)})!=null,"settings entry point");
        }
        finally { if(File.Exists(path)) File.Delete(path); }
    }

    static void Geometry()
    {
        var bounds=new Bounds(new Vector3(0,1,0),new Vector3(2,2,4));
        LampGeometry g=new LampGeometry(bounds);
        var data=new Color32[64*64];
        for(int y=0;y<64;y++) for(int x=0;x<64;x++)
        {
            byte b=128;
            if((x<9 || x>=55) && y>=18 && y<23) b=255;
            if((x<6 || x>=58) && y>=24 && y<28) b=0;
            if(x>=27 && x<37 && y>=44 && y<46) b=255;
            data[y*64+x]=new Color32(0,0,b,255);
        }
        Vector3[] v={new Vector3(-1,0,-2),new Vector3(-1,2,-2),new Vector3(1,2,-2),new Vector3(1,0,-2),
            new Vector3(-1,0,2),new Vector3(-1,2,2),new Vector3(1,2,2),new Vector3(1,0,2)};
        Vector2[] uv={new Vector2(0,0),new Vector2(0,1),new Vector2(1,1),new Vector2(1,0),
            new Vector2(0,0),new Vector2(0,1),new Vector2(1,1),new Vector2(1,0)};
        g.Scan(v,uv,new int[]{0,1,2,2,3,0,4,6,5,6,4,7},data,64,64,false);
        string method;
        for(int i=0;i<7;i++)
        {
            var surf=g.Resolve((Lamp)i,new Profile(),false,out method);
            Check(method=="UV" && surf!=null && surf.Points.Count>0,"mapped "+(Lamp)i);
        }
        var far=DistantLamps.Map(g.Parts);
        Vector3[] expect={new Vector3(-0.859375f,0.640625f,-2.009f),new Vector3(0.859375f,0.640625f,-2.009f),
            new Vector3(0,1.40625f,-2.009f),new Vector3(-0.90625f,0.8125f,-2.015f),
            new Vector3(0.90625f,0.8125f,-2.015f),new Vector3(-0.90625f,0.8125f,2.015f),new Vector3(0.90625f,0.8125f,2.015f)};
        for(int i=0;i<7;i++)
            Check(far[i].Length==1 && far[i][0].Front==(i>=5) && (far[i][0].Center-expect[i]).sqrMagnitude<1e-9f,
                  "source UV center retained at distance "+(Lamp)i);
        Check(g.Parts[3].Points.TrueForAll(vtx=>vtx.z< -2.013f) &&
              g.Parts[0].Points.TrueForAll(vtx=>vtx.z> -2.011f),"signal sits above the red surface");
        Check(Math.Abs(g.Parts[0].Area-45f/1024f)<0.0001f,"UV area conservation");
        Check(g.Parts[0].Points.TrueForAll(a=>a.z<-2 && a.x<0),"rear left orientation");
        Check(g.Parts[6].Points.TrueForAll(a=>a.z>2 && a.x>0),"front right orientation");
        var custom=new Profile();
        custom.Points[Lamp.High]=new Vector3(0,1.6f,-2.2f);
        Check(g.Resolve(Lamp.High,custom,false,out method).Points[0].z==-2.2f && method=="manual","manual precedence");
        var manual=DistantLamps.Split(g.Resolve(Lamp.High,custom,false,out method),false);
        Check(manual.Length==1 && (manual[0].Center-custom.Points[Lamp.High]).sqrMagnitude<1e-9f,"manual high lamp retained at distance");
        var empty=new LampGeometry(bounds);
        custom.Points[Lamp.RearLeft]=new Vector3(-0.7f,1,-2);
        Check(empty.Resolve(Lamp.RearLeft,custom,true,out method)==null,"no manual or fallback indicator without i-map");
        Check(empty.Resolve(Lamp.FrontRight,new Profile(),true,out method)==null,"no front estimate");
        var rear=new LampGeometry(bounds);
        rear.Scan(v,uv,new int[]{0,1,2,2,3,0},data,64,64,false);
        Check(rear.Resolve(Lamp.RearLeft,new Profile(),true,out method)!=null && rear.Resolve(Lamp.FrontLeft,new Profile(),true,out method)==null,"rear-only amber pair allowed");
        var unilateral=new LampGeometry(bounds);
        for(int i=0;i<data.Length;i++) if(i%64>32) data[i]=new Color32(0,0,128,255);
        unilateral.Scan(v,uv,new int[]{0,1,2,2,3,0},data,64,64,false);
        Check(unilateral.Resolve(Lamp.RearLeft,new Profile(),true,out method)==null,"unpaired amber is rejected");
        var mirrored=unilateral.Resolve(Lamp.TailRight,new Profile(),true,out method);
        Check(method=="mirror" && mirrored.Points.TrueForAll(a=>a.x>0 && a.z<-2) &&
            Math.Abs(mirrored.Area-unilateral.Parts[0].Area)<0.00001f,"missing brake side mirrored with matching area");
        for(int i=0;i<data.Length;i++) if(data[i].b==0) data[i]=new Color32(0,0,128,255);
        var brakeOnly=new LampGeometry(bounds);
        brakeOnly.Scan(v,uv,new int[]{0,1,2,2,3,0},data,64,64,false);
        Check(brakeOnly.Resolve(Lamp.RearLeft,new Profile(),true,out method)==null &&
            brakeOnly.Resolve(Lamp.RearRight,new Profile(),true,out method)==null,"white-only i-map never becomes amber");
        var pointUV=new LampGeometry(bounds);
        Vector3[] lens={new Vector3(-0.9f,0.8f,-2),new Vector3(-0.7f,0.8f,-2),new Vector3(-0.7f,1,-2),
                        new Vector3(0.7f,0.8f,-2),new Vector3(0.9f,0.8f,-2),new Vector3(0.7f,1,-2)};
        data[0]=new Color32(0,0,0,255);
        pointUV.Scan(lens,new Vector2[6],new int[]{0,1,2,3,5,4},data,64,64,false);
        Check(pointUV.Resolve(Lamp.RearLeft,new Profile(),true,out method)!=null &&
              pointUV.Parts[3].Points.TrueForAll(a=>a.z<-2) && pointUV.Parts[4].Points.TrueForAll(a=>a.z<-2),"single-texel UV and mirrored winding");
        Check(empty.Resolve(Lamp.High,new Profile(),true,out method)==null,"no invented high lamp");
        Check(empty.Resolve(Lamp.TailRight,new Profile(),true,out method)!=null && method=="estimate","fallback enabled");
        empty.SetBody(new Vector3[]{new Vector3(-1,0,-1.75f),new Vector3(-1,2,-1.75f),
            new Vector3(1,2,-1.75f),new Vector3(1,0,-1.75f)},new int[]{0,1,2,2,3,0});
        var estimate=empty.Resolve(Lamp.TailRight,new Profile(),true,out method);
        Check(Math.Abs(estimate.Points[0].z+1.762f)<0.001f,"fallback projected to panel");
        var estimated=DistantLamps.Split(estimate,false);
        Check(estimated.Length==1 && (estimated[0].Center-estimate.Points[0]).sqrMagnitude<1e-9f,"estimated tail retained at distance");
        Check(empty.Resolve(Lamp.TailRight,new Profile(),false,out method)==null,"fallback disabled");
    }
}
