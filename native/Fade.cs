using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lumos;

public partial class MainWindow
{
    private string fadeMode="mixed";
    private double split, durationMinutes;
    private bool validTimes;
    private TimeOnly begins;
    private Color firstRgb,lastRgb;
    private bool CustomRgb=>fadeMode=="rgb" || (fadeMode=="mixed" && TwoColour.IsChecked==true);

    private object Inputs()=>new {
        start=Start.Text,end=End.Text,high=(int)High.Value,low=(int)Low.Value,
        temperature=(int)Temperature.Value,endTemperature=(int)EndTemperature.Value,
        enabled=Enabled.IsChecked==true,off=Dark.IsChecked==true,mode=fadeMode,
        switchAt=fadeMode=="mixed"?SwitchAt.Text:"",custom=TwoColour.IsChecked==true,
        startColour=StartHex.Text,endColour=EndHex.Text
    };
    private void ModeClick(object sender,RoutedEventArgs e){
        fadeMode=(string)((Button)sender).Tag;
        if(fadeMode=="white")Choose((Button)Palette.Children[0]);
        Edited(sender,e);
    }
    private void Automatic(object sender,RoutedEventArgs e)=>SwitchAt.Clear();
    private void PickColour(string title,string hex,Action<Color> apply){
        Stop();
        Body.IsEnabled=false;
        Picker.Open(title,Parse(hex),value=>{
            Body.IsEnabled=true;
            if(value.HasValue)apply(value.Value);
        });
    }
    private void EditWell(TextBlock field,string title){
        PickColour(title,field.Text,c=>{
            field.Text=ColourPicker.Format(c);
            TwoColour.IsChecked=true;
            Edited(field,new RoutedEventArgs());
        });
    }
    private void EditStart(object sender,RoutedEventArgs e)=>EditWell(StartHex,"Start colour");
    private void EditEnd(object sender,RoutedEventArgs e)=>EditWell(EndHex,"End colour");

    private string At(double p)=>begins.AddMinutes(Math.Round(p*durationMinutes,MidpointRounding.AwayFromZero))
        .ToString("HH:mm",CultureInfo.InvariantCulture);

    private static Color Blend(Color a,Color b,double f){
        byte Mix(double x,double y)=>(byte)Math.Round(x+(y-x)*Math.Clamp(f,0,1));
        return Color.FromRgb(Mix(a.R,b.R),Mix(a.G,b.G),Mix(a.B,b.B));
    }
    private static Color WhiteTone(double t)=>t<55
        ? Blend(Parse("#FFBE78"),Parse("#FFF4DE"),t/55)
        : Blend(Parse("#FFF4DE"),Parse("#CCDEFF"),(t-55)/45);
    private Color PresetAt(double p){
        int i=Math.Max(1,stops.FindIndex(s=>s.p>=p));
        var a=stops[i-1];var b=stops[i];
        return Blend(a.color,b.color,(p-a.p)/(b.p-a.p));
    }

    private void UpdateFade(){
        bool mixed=fadeMode=="mixed", white=fadeMode=="white";
        foreach(var button in new[]{WhiteOnly,Mixed,RgbOnly}){
            bool selected=(string)button.Tag==fadeMode;
            button.Background=selected?Peach:new SolidColorBrush(Parse("#333642"));
            button.Foreground=selected?new SolidColorBrush(Parse("#342014")):Brushes.White;
        }
        TwoColour.Visibility=SwitchRow.Visibility=mixed?Visibility.Visible:Visibility.Collapsed;
        ColourWells.Visibility=white?Visibility.Collapsed:Visibility.Visible;
        EndTempRow.Visibility=fadeMode=="rgb"?Visibility.Collapsed:Visibility.Visible;
        EndTempLabel.Text=white?"End white":"Before RGB";
        TemperatureRow.Opacity=fadeMode=="rgb"?.65:1;
        firstRgb=Parse(StartHex.Text);lastRgb=Parse(EndHex.Text);
        StartChip.Background=new SolidColorBrush(firstRgb);
        EndChip.Background=new SolidColorBrush(lastRgb);
        StartWell.Opacity=EndWell.Opacity=CustomRgb?1:.68;
        validTimes=ReadTime(Start.Text,out begins);
        validTimes=ReadTime(End.Text,out var end) && validTimes && end!=begins;
        durationMinutes=(end-begins).TotalMinutes;
        AutoTime.Text=SwitchAt.Text=="" && validTimes?At(whiteUntil):"";
        split=white?1:mixed?whiteUntil:0;
        if(!validTimes)Explanation.Text="Use different start and end times in 24-hour format.";
        else if(mixed && SwitchAt.Text!=""){
            validTimes=ReadTime(SwitchAt.Text,out var time);
            double offset=(time-begins).TotalMinutes;
            validTimes=validTimes && offset>0 && offset<durationMinutes;
            if(validTimes)split=offset/durationMinutes;
            else Explanation.Text="Enter a switch time between start and end, or choose Auto.";
        }
        if(validTimes){
            First.Text=At(0);Mid.Text=At(.5);Last.Text=At(1);
            Explanation.Text=white?"Only white light. Set both white temperatures and brightness levels in Daily schedule."
                :mixed?($"White until {At(split)}, then "+(CustomRgb?"your two colours.":"the sunset preset. Pick a swatch to customise."))
                :"Fade directly between your two colours over the whole schedule.";
        }else First.Text=Mid.Text=Last.Text="–";
        Ramp.GradientStops.Clear();
        void Add(double position,Color c)=>Ramp.GradientStops.Add(new GradientStop(c,position));
        if(split>0){
            Add(0,WhiteTone(Temperature.Value));
            Add(split,WhiteTone(EndTemperature.Value));
        }
        if(CustomRgb){Add(split,firstRgb);Add(1,lastRgb);}
        else if(mixed){
            Add(split,PresetAt(whiteUntil));
            foreach(var s in stops)if(s.p>whiteUntil)
                Add(split+(s.p-whiteUntil)/(1-whiteUntil)*(1-split),s.color);
        }
        Preview();
    }

    private void ShowFrame(double p,double brightness){
        bool white=fadeMode=="white"||p<split;
        bool customRgb=!white&&CustomRgb;
        string mode=white?"White light":"RGB colour";
        string time=timelineTime?.ToString("HH:mm",CultureInfo.InvariantCulture)??(validTimes?At(p):"–");
        When.Text=$"{time}    ·    {brightness:0}% brightness    ·    {mode}";
        ColourBackdrop.Visibility=customRgb?Visibility.Visible:Visibility.Collapsed;
        LiveWell.Visibility=white||customRgb?Visibility.Visible:Visibility.Collapsed;
        if(white){
            double temperature=Temperature.Value+(EndTemperature.Value-Temperature.Value)*p/split;
            LiveWell.Background=new SolidColorBrush(WhiteTone(temperature));
            Phase.Text=temperature<26?"Warm white":temperature<55?"Soft white":"Daylight";
            return;
        }
        double t=(p-split)/(1-split);
        if(customRgb){
            var color=Blend(firstRgb,lastRgb,t);
            LiveWell.Background=new SolidColorBrush(color);
            CurrentShade.Color=color;
            Phase.Text=ColourPicker.Format(color);
        }else{
            double pos=whiteUntil+(1-whiteUntil)*t;
            Phase.Text=pos<(stops[2].p+stops[3].p)/2?"Golden hour":pos<(stops[3].p+stops[4].p)/2?"Sunset":"Ember";
        }
    }
}
