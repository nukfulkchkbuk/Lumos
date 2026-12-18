#if LUMOS_TEST
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Lumos;
internal static class RenderChecks
{
    internal static async void Run(App app,ControllerClient client)
    {
        int code=1;
        try {
            var window=new MainWindow(client);
            app.MainWindow=window;
            var s=await client.Request("state");
            await window.Exercise(s);
            code=0;
        } catch(Exception e) { File.WriteAllText(".test-wpf.log",e.ToString()); }
        app.Shutdown(code);
    }
}
public partial class MainWindow
{
    internal async Task Exercise(JsonElement state)
    {
        void Snapshot(string label,int w,int h){
            var grid=(Grid)Content;
            grid.Measure(new Size(w,h));grid.Arrange(new Rect(0,0,w,h));grid.UpdateLayout();
            var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            bitmap.Render(grid);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream=File.Create(".test-"+label+".png");
            png.Save(stream);
        }
        var fixture=JsonNode.Parse(state.GetRawText())!;
        fixture["config"]!["start"]="17:00";
        fixture["config"]!["end"]="22:00";
        fixture["config"]!["mode"]="mixed";
        fixture["config"]!["switchAt"]="";
        fixture["config"]!["low"]=12;
        fixture["config"]!["custom"]=false;
        fixture["whiteUntil"]=.415;
        fixture["running"]=fixture["paused"]=null;
        fixture["error"]="";
        state=JsonSerializer.SerializeToElement(fixture);
        RenderState(state);
        Snapshot("native",1070,780);
        Choose((Button)Palette.Children[0]);
        Scrub.Value=0;
        if(!whiteSelected || !When.Text.Contains("White light"))throw new Exception("Daylight mode mismatch");
        Scrub.Value=415;
        if(Phase.Text!="Golden hour" || !When.Text.Contains("RGB colour"))throw new Exception("Switch mismatch");
        Scrub.Value=690;
        if(!initialized || First.Text!="17:00" || Last.Text!="22:00" || Phase.Text!="Sunset")throw new Exception("Initial state mismatch");
        OnBulb.IsChecked=false;
        PlayClick(this,new RoutedEventArgs());
        await Task.Delay(350);
        Stop();
        if(Scrub.Value>=690 || Scrub.Value==0)throw new Exception("Playback didn't advance");
        Start.Text="23:00";End.Text="01:00";Scrub.Value=500;
        if(Mid.Text!="00:00")throw new Exception("Overnight midpoint mismatch");
        High.Value=7;
        if(Low.Value!=7)throw new Exception("Brightness mismatch");
        if(await Command("save",new{start="10:00",end="10:00",enabled=false,high=100,low=15,off=false},Saved))
            throw new Exception("Invalid schedule accepted");
        var model=JsonNode.Parse(state.GetRawText())!;
        model["paired"]=true;model["config"]!["enabled"]=true;
        model["name"]="Reading lamp";model["ip"]="192.0.2.10";model["version"]=3.3;
        Scrub.Value=690;
        RenderState(JsonSerializer.SerializeToElement(model),true);Saved.Visibility=Visibility.Collapsed;
        Choose((Button)Palette.Children[1]);
        Snapshot("demo",1100,900);
        Snapshot("native-paired",845,635);
        OpenSettings(this,new RoutedEventArgs());
        Snapshot("native-options",1070,780);
        AudioSettings.PC.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Done(this,new RoutedEventArgs());
        OpenDance(this,new RoutedEventArgs());
        if(Dance.Audio.Microphone)throw new Exception("Audio source did not sync");
        Dance.Audio.Mic.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dance.Audio.Channel.SelectedIndex=2;
        Dance.Leave();
        OpenSettings(this,new RoutedEventArgs());
        if(!AudioSettings.Microphone || AudioSettings.InputChannel!=1)throw new Exception("Channel did not sync");
        AudioSettings.Channel.SelectedIndex=0;
        Done(this,new RoutedEventArgs());
        OpenDance(this,new RoutedEventArgs());
        Snapshot("dance",1070,780);
        Snapshot("dance-small",845,550);
        ((Button)Dance.Swatches.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Picker.Hex.Text="#AABBDD";
        Picker.Accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if((string)((Button)Dance.Swatches.Children[2]).ToolTip!="#AABBDD")throw new Exception("Dance palette");
        Dance.Leave();
        if(Body.Visibility!=Visibility.Visible || Start.Text!="17:00")throw new Exception("Return from dance");
        CheckTones();
        ModeClick(WhiteOnly,new RoutedEventArgs());Scrub.Value=1000;
        if(!When.Text.Contains("White light"))throw new Exception("White only failed");
        Snapshot("white",1070,780);
        ModeClick(Mixed,new RoutedEventArgs());SwitchAt.Text="20:00";Scrub.Value=599;
        if(!When.Text.Contains("White light"))throw new Exception("Timed white failed");
        Scrub.Value=600;
        if(!When.Text.Contains("RGB colour"))throw new Exception("Timed RGB failed");
        ModeClick(RgbOnly,new RoutedEventArgs());
        EditStart(this,new RoutedEventArgs());
        Picker.Hex.Text="#FF0000";
        if(!Picker.Accept.IsEnabled || Picker.Red.Text!="255")throw new Exception("Hex entry failed");
        Picker.Accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        EditEnd(this,new RoutedEventArgs());
        Picker.Red.Text="0";Picker.Green.Text="0";Picker.Blue.Text="255";
        if(Picker.Hex.Text!="#0000FF")throw new Exception("RGB entry failed");
        Snapshot("wheel",1070,780);
        Picker.Accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Scrub.Value=500;
        if(Phase.Text!="#800080")throw new Exception("Two-colour blend failed");
        Snapshot("custom",1070,780);
        var evening=new DateTime(2026,12,18,11,0,0);
        model["running"]=evening.ToString("s");
        model["config"]!["start"]="11:00";
        model["config"]!["end"]="01:00";
        model["config"]!["high"]=100;
        model["config"]!["low"]=1;
        model["config"]!["mode"]="white";
        var scheduled=JsonSerializer.SerializeToElement(model);
        var now=evening.AddHours(6).AddMinutes(30).AddSeconds(50);
        RenderState(scheduled,true,now);
        if(!When.Text.StartsWith("17:30") || !When.Text.Contains("74%") || timelineTime!=now)
            throw new Exception("Active timeline did not match schedule");
        Snapshot("cycle",1070,805);
        Scrub.Value=265;
        RenderState(scheduled,false,now.AddMinutes(1));
        if(!When.Text.StartsWith("14:43") || !When.Text.Contains("91%") || !Status.Text.Contains("74%")
           || BackToLive.Visibility!=Visibility.Visible)throw new Exception("Lost manual preview");
        Snapshot("cycle-held",845,640);
        BackToLive.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        RenderState(scheduled,false,evening.AddHours(13.5));
        if(!When.Text.StartsWith("00:30") || BackToLive.Visibility!=Visibility.Collapsed)
            throw new Exception("Overnight follow failed");
        OnBulb.IsChecked=false;
        PlayClick(this,new RoutedEventArgs());
        await Task.Delay(150);
        RenderState(scheduled,false,now);
        if(!player.IsEnabled || Scrub.Value>250 || timelineTime!=null)throw new Exception("Playback overwritten");
        Stop();
        var held=Scrub.Value;
        RenderState(scheduled,false,now);
        if(Scrub.Value!=held)throw new Exception("Paused playback overwritten");
        ResumeTimeline();
        RenderState(scheduled,false,now);
        if(timelineTime!=now)throw new Exception("Resume failed");
        Low.Value=45;
        RenderState(scheduled,false,now);
        if(timelineTime!=now || Low.Value!=45 || !Status.Text.Contains("74%") || PreviewLabel.Text!="UNSAVED PREVIEW")
            throw new Exception("Draft affected live status");
        RenderState(scheduled,true,evening.AddHours(14));
        if(timelineTime!=null)throw new Exception("Cycle past end");
        model["paused"]=evening.ToString("s");
        RenderState(JsonSerializer.SerializeToElement(model),true,now);
        if(timelineTime!=null)throw new Exception("Paused cycle shown as live");
        model["paused"]=null;
        model["error"]="Unavailable";
        RenderState(JsonSerializer.SerializeToElement(model),true,now);
        if(timelineTime!=null)throw new Exception("Offline cycle shown as live");
    }

    private static void CheckTones()
    {
        Bands Tone(int hz,int channel=-2){
            var samples=new float[9600];
            for(int i=0;i<4800;i++) samples[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*hz*i/48000));
            var spectrum=new Spectrum(48000);
            spectrum.Feed(samples,2,channel);
            var result=spectrum.Take();
            if(spectrum.Take()!=default)throw new Exception("Stale audio");
            return result;
        }
        var kick=Tone(60);var voice=Tone(800);var cymbal=Tone(9000);
        if(Tone(60,0)!=default || kick!=Tone(60,1) || kick.Bass<.05 || kick.Bass<kick.Mid
           || voice.Mid<voice.Bass || cymbal.High<cymbal.Mid)throw new Exception("Spectrum or channel mismatch");
        Color[] palette={Colors.Red,Colors.Blue,Colors.Lime,Colors.Purple};
        var lights=new DanceLights();
        DanceFrame Frame(Bands b)=>lights.Next(b,.15,55,85,30,false,5,60,palette);
        var idle=Frame(default);
        var pulse=Frame(kick);
        if(idle.Level!=5 || pulse.Level<=5 || pulse.Level>60 || pulse.Colour.B==0)throw new Exception("Kick response");
        for(int i=0;i<35;i++)Frame(default);
        if(Frame(default).Level!=5)throw new Exception("Silence");
        if(lights.Next(new(0,.5,.5),.15,55,40,30,true,5,60,palette).Level!=5)throw new Exception("Bass mode");
    }
}
#endif
