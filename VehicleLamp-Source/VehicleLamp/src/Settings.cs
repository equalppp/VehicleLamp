using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using ColossalFramework.IO;
using UnityEngine;

namespace VehicleLamp
{
    internal enum Lamp { TailLeft, TailRight, High, RearLeft, RearRight, FrontLeft, FrontRight }

    internal sealed class Profile
    {
        internal bool Enabled = true, Detect = true, Suppress = true;
        internal float Intensity = 1, Size = 1;
        internal readonly Dictionary<Lamp,Vector3> Points = new Dictionary<Lamp,Vector3>();
    }

    internal sealed class Settings
    {
        internal const float BaseTail=4f, BaseBrake=8f, BaseIndicator=8f;
        internal const float MaxTail=2*BaseTail, MaxBrake=2*BaseBrake, MaxIndicator=2*BaseIndicator;
        internal float BrakeOn = 1.3f, BrakeOff = 0.7f, Hold = 0.32f, Stop = 0.18f;
        internal const float MinDistance=10f, DefaultDistance=400f, MaxDistance=1000f;
        internal bool FollowVehicleDistance = true;
        internal float Distance = DefaultDistance, Tail = 0.95f, Brake = 2.4f, Amber = 2.2f;
        internal LampColor RearColor=LampColor.Red, IndicatorColor=LampColor.Orange;
        internal int Rate = 100, Spread = 14;

        internal double PeriodFor(string prefab)
        {
            // Stable across processes, camera changes and save reloads.
            uint hash=0;
            unchecked
            {
                foreach(char ch in prefab) hash=hash*31u+ch;
                hash^=hash>>16;
                hash*=2654435761u;
                hash^=hash>>16;
            }
            int min=Math.Max(60,Rate-Spread), max=Math.Min(120,Rate+Spread);
            return 60.0/(min+(int)(hash%(uint)(max-min+1)));
        }
        internal float LookAhead = 2.0f;
        internal bool Predict = true, Suppress = true, Fallback = true, LogModels;
        internal readonly Dictionary<string,Profile> Models = new Dictionary<string,Profile>(StringComparer.Ordinal);
        internal readonly Profile Default = new Profile();

        private const string Template =
            "<VehicleLamp brakeOn=\"1.3\" brakeOff=\"0.7\" hold=\"0.32\" stop=\"0.18\" rate=\"100\" spread=\"14\" version=\"2.7\" rearColor=\"#FF0000\" indicatorColor=\"#FFAE00\"\n" +
            " followVehicleDistance=\"true\" distance=\"400\" tail=\"0.95\" brake=\"2.4\" amber=\"2.2\" lookAhead=\"2.0\"\n" +
            " predict=\"true\" suppress=\"true\" fallback=\"true\" logModels=\"false\">\n" +
            "  <!-- <Vehicle name=\"Example_Data\" enabled=\"true\" intensity=\"1\" size=\"1\" detect=\"true\" suppress=\"true\">\n" +
            "    <TailLeft x=\"-0.68\" y=\"0.7\" z=\"-2.0\" />\n" +
            "    <High x=\"0\" y=\"1.22\" z=\"-1.65\" />\n" +
            "  </Vehicle> -->\n</VehicleLamp>\n";

        internal static Settings Load()
        {
            try
            {
                string path = Path.Combine(DataLocation.localApplicationData, "VehicleLamp.xml");
                if (!File.Exists(path)) File.WriteAllText(path, Template);
                if (new FileInfo(path).Length > 2097152) throw new FormatException("Settings too large");
                return Parse(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VehicleLamp] Using defaults. " + e.Message);
                return new Settings();
            }
        }

        private static float Number(XmlElement node, string key, float value, float min, float max)
        {
            if (!node.HasAttribute(key)) return value;
            float f = float.Parse(node.GetAttribute(key), NumberStyles.Float, CultureInfo.InvariantCulture);
            if (float.IsNaN(f) || float.IsInfinity(f)) throw new FormatException(key);
            return Math.Max(min, Math.Min(max, f));
        }

        private static bool Flag(XmlElement node, string key, bool value)
        {
            return node.HasAttribute(key) ? bool.Parse(node.GetAttribute(key)) : value;
        }

        private static XmlDocument Read(string xml)
        {
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            doc.PreserveWhitespace = true;
            var options = new XmlReaderSettings { ProhibitDtd = true, XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(xml), options)) doc.Load(reader);
            XmlElement root = doc.DocumentElement;
            if (root.Name != "VehicleLamp") throw new FormatException("Expected VehicleLamp");
            return doc;
        }

        internal static Settings SaveOption(string key,string value)
        {
            string path=Path.Combine(DataLocation.localApplicationData,"VehicleLamp.xml");
            return SaveAt(path,key,value);
        }

        internal static Settings SaveAt(string path,string key,string value)
        {
            if(File.Exists(path) && new FileInfo(path).Length>2097152) throw new FormatException("Settings too large");
            string old=File.Exists(path) ? File.ReadAllText(path) : Template;
            Settings current=Parse(old);
            XmlDocument doc=Read(old);
            XmlElement root=doc.DocumentElement;
            if(!root.HasAttribute("version"))
            {
                root.SetAttribute("rate",current.Rate.ToString(CultureInfo.InvariantCulture));
                root.SetAttribute("spread",current.Spread.ToString(CultureInfo.InvariantCulture));
                root.SetAttribute("tail",current.Tail.ToString("R",CultureInfo.InvariantCulture));
                root.SetAttribute("brake",current.Brake.ToString("R",CultureInfo.InvariantCulture));
                root.SetAttribute("amber",current.Amber.ToString("R",CultureInfo.InvariantCulture));
                root.RemoveAttribute("period");
            }
            root.SetAttribute("version","2.7");
            root.SetAttribute("followVehicleDistance",current.FollowVehicleDistance ? "true" : "false");
            root.SetAttribute("distance",current.Distance.ToString("R",CultureInfo.InvariantCulture));
            if(!root.HasAttribute("rearColor")) root.SetAttribute("rearColor",current.RearColor.Hex);
            if(!root.HasAttribute("indicatorColor")) root.SetAttribute("indicatorColor",current.IndicatorColor.Hex);
            if(key=="rearColor" || key=="indicatorColor")
            {
                LampColor parsed;
                if(!LampColor.TryParse(value,out parsed)) throw new FormatException("Expected #RRGGBB");
                value=parsed.Hex;
            }
            root.SetAttribute(key,value);
            Settings updated=Parse(doc.OuterXml);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                doc.Save(temp);
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
            return updated;
        }

        internal static Settings Parse(string xml)
        {
            XmlElement root=Read(xml).DocumentElement;
            Settings s = new Settings();
            LampColor color;
            if(LampColor.TryParse(root.GetAttribute("rearColor"),out color)) s.RearColor=color;
            if(LampColor.TryParse(root.GetAttribute("indicatorColor"),out color)) s.IndicatorColor=color;
            s.BrakeOn = Number(root,"brakeOn",s.BrakeOn,0.2f,12);
            s.BrakeOff = Number(root,"brakeOff",s.BrakeOff,0.05f,s.BrakeOn);
            s.BrakeOff = Math.Min(s.BrakeOff,s.BrakeOn);
            s.Hold = Number(root,"hold",s.Hold,0,2);
            s.Stop = Number(root,"stop",s.Stop,0.01f,2);
            float oldPeriod=Number(root,"period",0.75f,0.5f,1);
            int baseRate=oldPeriod==0.75f ? 100 : (int)Math.Round(60.0/oldPeriod);
            s.Rate=(int)Number(root,"rate",baseRate,60,120);
            s.Spread=(int)Number(root,"spread",14,0,30);
            s.FollowVehicleDistance = Flag(root,"followVehicleDistance",s.FollowVehicleDistance);
            s.Distance = Number(root,"distance",s.Distance,MinDistance,MaxDistance);
            string version=root.GetAttribute("version");
            // The old template explicitly persisted 140 even when never customized.
            if(s.Distance==140 && (version=="" || version=="2.0" || version=="2.1" ||
                                   version=="2.2" || version=="2.3" || version=="2.4"))
                s.Distance=DefaultDistance;
            s.Tail = Number(root,"tail",s.Tail,0.05f,MaxTail);
            s.Brake = Number(root,"brake",s.Brake,0.05f,MaxBrake);
            s.Amber = Number(root,"amber",s.Amber,0.05f,MaxIndicator);
            if(!root.HasAttribute("version"))
            {
                if(s.Tail==0.30f) s.Tail=0.95f;
                if(s.Brake==1.55f) s.Brake=2.4f;
                if(s.Amber==1.3f) s.Amber=2.2f;
            }
            s.LookAhead = Number(root,"lookAhead",s.LookAhead,0.2f,5);
            s.Predict = Flag(root,"predict",true);
            s.Suppress = Flag(root,"suppress",true);
            s.Fallback = Flag(root,"fallback",true);
            s.LogModels = Flag(root,"logModels",false);
            foreach (XmlElement v in root.SelectNodes("Vehicle"))
            {
                var p = new Profile();
                p.Enabled = Flag(v,"enabled",true);
                p.Detect = Flag(v,"detect",true);
                p.Suppress = Flag(v,"suppress",true);
                p.Intensity = Number(v,"intensity",1,0.05f,6);
                p.Size = Number(v,"size",1,0.2f,5);
                foreach (XmlElement pt in v.SelectNodes("*"))
                {
                    if (!Enum.IsDefined(typeof(Lamp),pt.Name) || !pt.HasAttribute("x") ||
                        !pt.HasAttribute("y") || !pt.HasAttribute("z")) continue;
                    p.Points[(Lamp)Enum.Parse(typeof(Lamp),pt.Name)] = new Vector3(
                        Number(pt,"x",0,-20,20), Number(pt,"y",0,-5,20), Number(pt,"z",0,-50,50));
                }
                s.Models[v.GetAttribute("name")] = p;
            }
            return s;
        }
    }
}
