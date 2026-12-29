using System;
using System.Globalization;
using ICities;
using ColossalFramework.UI;

namespace VehicleLamp
{
    internal static class LampOptions
    {
        internal static void Build(UIHelperBase helper)
        {
            Settings initial=LampRenderer.Current ?? Settings.Load();
            UIHelperBase group=helper.AddGroup("Vehicle Lamp 2.7　灯火の描画距離");
            UISlider limit=null;
            group.AddCheckbox("車両と同じ距離まで表示する",initial.FollowVehicleDistance,delegate(bool on)
            {
                if(Change("followVehicleDistance",on ? "true" : "false") && limit)
                    limit.isEnabled=!on;
            });
            limit=Slider(group,"手動の表示上限（m）","distance",Settings.MinDistance,Settings.MaxDistance,10,initial.Distance);
            if(limit) limit.isEnabled=!initial.FollowVehicleDistance;
            group=helper.AddGroup("灯火の明るさ");
            Slider(group,"テールランプ（夜間）","tail",0.05f,Settings.MaxTail,0.05f,initial.Tail);
            Slider(group,"ブレーキランプ・ハイマウント","brake",0.05f,Settings.MaxBrake,0.05f,initial.Brake);
            Slider(group,"ウインカー・ハザード","amber",0.05f,Settings.MaxIndicator,0.05f,initial.Amber);
            new ColorEditor(helper.AddGroup("テール・ブレーキ・ハイマウントの色"),
                "rearColor",initial.RearColor,LampColor.Red);
            new ColorEditor(helper.AddGroup("ウインカー・ハザードの色"),
                "indicatorColor",initial.IndicatorColor,LampColor.Orange);
            group=helper.AddGroup("ウインカー・ハザード　車種ごとに一定の周期");
            Slider(group,"基準の点滅回数（回/分）","rate",60,120,1,initial.Rate);
            Slider(group,"車種ごとのばらつき（±回/分）","spread",0,30,1,initial.Spread);
            group.AddCheckbox("経路から車線変更と右左折を予測する",initial.Predict,
                delegate(bool on) { Change("predict",on ? "true" : "false"); });
        }

        private sealed class ColorEditor
        {
            private static readonly string[] Names={"赤  R","緑  G","青  B"};
            private readonly UISlider[] sliders=new UISlider[3];
            private readonly string key;
            private LampColor current;
            private UITextureSprite sample;
            private UITextField field;
            private bool syncing;

            internal ColorEditor(UIHelperBase group,string setting,LampColor initial,LampColor standard)
            {
                key=setting;
                current=initial;
                syncing=true;
                var row=group.AddSpace(28) as UIPanel;
                if(row)
                {
                    row.width=235;
                    sample=row.AddUIComponent<UITextureSprite>();
                    sample.texture=UnityEngine.Texture2D.whiteTexture;
                    sample.size=new UnityEngine.Vector2(220,21);
                    sample.relativePosition=new UnityEngine.Vector3(4,3,0);
                    sample.isInteractive=false;
                }
                field=group.AddTextfield("カラーコード（#RRGGBB）",current.Hex,
                    delegate(string text) { EditText(text,false); },
                    delegate(string text) { EditText(text,true); }) as UITextField;
                if(field)
                {
                    field.tooltip="半角6桁の16進数で入力　例  #FF8800";
                    field.submitOnFocusLost=true;
                }
                for(int i=0;i<3;i++)
                {
                    int channel=i;
                    sliders[i]=group.AddSlider(Names[i],0,255,1,Value(i),delegate(float v)
                    {
                        if(!syncing) Set(current.WithChannel(channel,v),true);
                    }) as UISlider;
                }
                group.AddButton("初期色に戻す　"+standard.Hex,delegate { Set(standard,true); });
                Sync(true);
            }

            private int Value(int i) { return i==0 ? current.R : i==1 ? current.G : current.B; }

            private void EditText(string text,bool submitted)
            {
                if(syncing) return;
                LampColor color;
                if(LampColor.TryParse(text,out color)) Set(color,submitted);
                else if(submitted) Sync(true);
            }

            private void Set(LampColor color,bool updateText)
            {
                if(syncing) return;
                if(color.Hex!=current.Hex)
                {
                    if(Change(key,color.Hex)) current=color;
                    else updateText=true;
                }
                Sync(updateText);
            }

            private void Sync(bool updateText)
            {
                syncing=true;
                try
                {
                    if(sample) sample.color=new UnityEngine.Color32(current.R,current.G,current.B,255);
                    if(updateText && field && field.text!=current.Hex) field.text=current.Hex;
                    for(int i=0;i<3;i++)
                    {
                        UISlider s=sliders[i];
                        if(!s) continue;
                        if(s.value!=Value(i)) s.value=Value(i);
                        Show(s,Names[i],Value(i));
                    }
                }
                finally { syncing=false; }
            }
        }

        private static UISlider Slider(UIHelperBase group,string label,string key,float min,float max,float step,float value)
        {
            UISlider slider=null;
            OnValueChanged changed=delegate(float v)
            {
                v=Math.Max(min,Math.Min(max,(float)Math.Round(v,2)));
                Show(slider,label,v);
                Change(key,v.ToString("0.##",CultureInfo.InvariantCulture));
            };
            slider=group.AddSlider(label,min,max,step,value,changed) as UISlider;
            Show(slider,label,value);
            return slider;
        }

        private static void Show(UISlider slider,string label,float value)
        {
            if(!slider) return;
            slider.tooltip=value.ToString("0.##",CultureInfo.InvariantCulture);
            if(slider.parent==null) return;
            var caption=slider.parent.Find<UILabel>("Label");
            if(caption!=null) caption.text=label+"　"+slider.tooltip;
        }

        private static bool Change(string key,string value)
        {
            try
            {
                Settings next=Settings.SaveOption(key,value);
                LampRenderer.Apply(next);
                return true;
            }
            catch(Exception e) { UnityEngine.Debug.LogWarning("[VehicleLamp] Settings not saved: "+e.Message); return false; }
        }
    }
}
