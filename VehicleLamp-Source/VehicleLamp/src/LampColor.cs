using System;
using System.Globalization;
using UnityEngine;

namespace VehicleLamp
{
    // Stored as sRGB. Conversion to Unity's working space only runs on setup or edits.
    internal struct LampColor
    {
        internal static readonly LampColor Red = new LampColor(255,0,0);
        internal static readonly LampColor Orange = new LampColor(255,174,0);
        internal readonly byte R, G, B;
        internal LampColor(byte r, byte g, byte b) { R=r; G=g; B=b; }
        internal bool IsRed { get { return R==255 && G==0 && B==0; } }
        internal bool IsBlack { get { return R==0 && G==0 && B==0; } }
        internal string Hex
        {
            get { return string.Format(CultureInfo.InvariantCulture,"#{0:X2}{1:X2}{2:X2}",R,G,B); }
        }

        internal static bool TryParse(string text,out LampColor result)
        {
            result=default(LampColor);
            if(string.IsNullOrEmpty(text)) return false;
            string value=text.Trim();
            if(value.StartsWith("#",StringComparison.Ordinal)) value=value.Substring(1);
            int rgb;
            if(value.Length!=6 || !int.TryParse(value,NumberStyles.AllowHexSpecifier,
                                                CultureInfo.InvariantCulture,out rgb)) return false;
            result=new LampColor((byte)((rgb>>16)&255),(byte)((rgb>>8)&255),(byte)(rgb&255));
            return true;
        }

        internal LampColor WithChannel(int index,float value)
        {
            byte v=(byte)Math.Max(0,Math.Min(255,Math.Round(value)));
            if(index==0) return new LampColor(v,G,B);
            if(index==1) return new LampColor(R,v,B);
            if(index==2) return new LampColor(R,G,v);
            throw new ArgumentOutOfRangeException("index");
        }

        private static float Decode(byte value,bool linear)
        {
            float v=value/255f;
            if(!linear) return v;
            return v<=0.04045f ? v/12.92f : (float)Math.Pow((v+0.055)/1.055,2.4);
        }

        internal Vector4 Tint(float level,bool linear,bool additive)
        {
            if(additive) level*=0.5f;
            return new Vector4(Decode(R,linear)*level,Decode(G,linear)*level,Decode(B,linear)*level,1);
        }

        // Preserve the complete 2.3 response (including per-model intensity)
        // through the old slider limit. Above it, scale emitted light linearly.
        private static float ExtendedLevel(float power,float intensity,float oldLimit,
                                           float numerator,float knee)
        {
            float basePower=Math.Min(power,oldLimit)*intensity;
            float level=numerator*basePower/(basePower+knee);
            return power<=oldLimit ? level : level*(power/oldLimit);
        }

        internal static float IndicatorLevel(float power,float intensity=1f)
        {
            return ExtendedLevel(power,intensity,Settings.BaseIndicator,1.54f,0.60f);
        }

        internal Vector4 IndicatorTint(float power,bool linear,bool additive,float intensity=1f)
        {
            float gain=IndicatorLevel(power,intensity);
            if(!linear) gain=(float)Math.Pow(gain,1.0/2.2);
            return Tint(gain,linear,additive);
        }

        internal Vector4 RearTint(float power,bool linear,bool additive,
                                  float oldLimit=Settings.BaseBrake,float intensity=1f)
        {
            // Classic red was already proportional to the slider.
            float level=IsRed ? power*intensity : ExtendedLevel(power,intensity,oldLimit,1.55f,1.12f);
            return Tint(level,linear,additive);
        }
    }
}
