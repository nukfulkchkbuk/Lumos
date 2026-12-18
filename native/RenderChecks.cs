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
        Done(this,new RoutedEventArgs());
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
    }
}
#endif
