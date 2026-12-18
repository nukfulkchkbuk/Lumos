using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;


namespace Lumos;

public partial class MainWindow : Window
{
    private readonly ControllerClient controller;
    private readonly DispatcherTimer refresh=new(){Interval=TimeSpan.FromSeconds(5)};
    private readonly DispatcherTimer player=new(){Interval=TimeSpan.FromMilliseconds(40)};
    private readonly Stopwatch watch=new();
    private readonly List<(double p,string name,Color color,double dim)> stops=new();
    private bool initialized, editing, busy, polling, paired;
    private string deviceList="";
    private bool whiteSelected;
    private double whiteUntil;
    private CancellationTokenSource? live;
    private bool manualPreview, settingTimeline, draft;
    private DateTime? cycleStart, timelineTime;
    private double cycleMinutes;
    private string latest="", chosen="#FFAC55";
    private readonly Button custom=new();
    private static readonly Brush Peach=new SolidColorBrush(Color.FromRgb(255,184,129));
    private static readonly Brush Alert=new SolidColorBrush(Color.FromRgb(255,164,148));
    private static readonly Brush Ok=new SolidColorBrush(Color.FromRgb(157,224,193));
    private static Color Parse(string hex)=>(Color)ColorConverter.ConvertFromString(hex);

    internal MainWindow(ControllerClient client)
    {
        controller=client;
        InitializeComponent();
        MaxHeight=SystemParameters.WorkArea.Height;
        Height=Math.Min(Height,MaxHeight);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        using var ico=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        if(ico!=null)Logo.Source=Icon=Imaging.CreateBitmapSourceFromHIcon(ico.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
        SourceInitialized+=(_,_)=>DarkCaption(new WindowInteropHelper(this).Handle);
        Body.IsEnabled=false;
        refresh.Tick+=async (_,_)=>await Poll();
        player.Tick+=(_,_)=>{
            Scrub.Value=Math.Min(1000,watch.Elapsed.TotalMilliseconds/12);
            if(Scrub.Value>=1000 && live==null)ResumeTimeline();
        };
        Scrub.ValueChanged+=(_,_)=>{
            if(settingTimeline)return;
            if(!manualPreview && live==null)HoldTimeline();
            Preview();
        };
        OnBulb.Click+=(_,_)=>PreviewHeading();
        Scrub.PreviewMouseDown+=(_,_)=>HoldTimeline();
        Scrub.PreviewKeyDown+=(_,e)=>{
            if(e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
                HoldTimeline();
        };
        Start.TextChanged+=Edited;End.TextChanged+=Edited;
        Enabled.Click+=Edited;Dark.Click+=Edited;
        High.ValueChanged+=Edited;Low.ValueChanged+=Edited;Temperature.ValueChanged+=Edited;
        EndTemperature.ValueChanged+=Edited; SwitchAt.TextChanged+=Edited; TwoColour.Click+=Edited;
        Level.ValueChanged+=(_,_)=>LevelOut.Text=$"{Level.Value}%";
        LevelOut.Text="75%";
        Code.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)GetQR(this,e);};
        LocalKey.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)PairKey(this,e);};
        PreviewKeyDown+=(_,e)=>{
            if(Picker.IsVisible)return;
            if(e.Key==Key.Escape && Dance.IsVisible){Dance.Leave();e.Handled=true;return;}
            if(e.Key==Key.Escape && Overlay.IsVisible)Done(this,e);
            else if(e.Key==Key.Escape){ResumeTimeline();e.Handled=true;}
        };
        foreach(var (name,hex) in new[]{("Daylight","#FFF9EF"),("Golden hour","#FFAC55"),
            ("Sunset","#FF6535"),("Ember","#FF3018"),("Moonlight","#839CFF"),("Custom","#BF84FF")})
        {
            var b=name=="Custom"?custom:new Button();
            b.Background=new SolidColorBrush(Parse(hex)); b.Width=34;b.Height=34;b.Padding=new Thickness(0);
            b.Tag=hex;b.ToolTip=name=="Daylight"?"Daylight · White mode · Adjust with Start white":name;b.BorderBrush=Brushes.White;
            AutomationProperties.SetName(b,name);
            b.Click+=(_,_)=>Choose(b);
            Palette.Children.Add(b);
        }
        Choose((Button)Palette.Children[1]);
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    private static void DarkCaption(IntPtr hwnd){int on=1;DwmSetWindowAttribute(hwnd,20,ref on,4);}

    internal async void Begin(){refresh.Start();await Poll();}
    internal void Conceal()
    {
        Dance.Leave();
        ResumeTimeline();Picker.Dismiss();Code.Clear();LocalKey.Clear();Done(this,new RoutedEventArgs());Hide();
    }
    private void OpenDance(object sender,RoutedEventArgs e)
    {
        if(busy || live!=null)return;
        Stop();
        Body.Visibility=Visibility.Collapsed;
        Dance.Open(controller,Picker,paired,()=>{
            Body.Visibility=Visibility.Visible;
            DanceButton.Focus();
            _=Poll();
        });
    }
    private async Task Poll()
    {
        Clock.Text=DateTime.Now.ToString("HH:mm");
        if(busy||polling||live!=null||Picker.IsVisible||Dance.Visibility==Visibility.Visible)return;
        polling=true;
        try {
            var data=await controller.Request("state");
            if(!busy && live==null)RenderState(data);
        }catch{
            Status.Text="Controller unavailable";
            cycleStart=null;
            SyncTimeline(DateTime.Now);
            ShowText(Feedback,"Extract the complete Lumos folder, including Controller. Retrying…",Alert);
            Body.IsEnabled=!Overlay.IsVisible;
            latest="offline";
        }finally{polling=false;}
    }

    private static void ShowText(TextBlock block,string text, Brush color)
    {
        block.Foreground=color;block.Text=text;
        block.Visibility=string.IsNullOrWhiteSpace(text)?Visibility.Collapsed:Visibility.Visible;
    }
    private void RenderState(JsonElement s,bool reload=false,DateTime? at=null)
    {
        string Text(string key)=>s.GetProperty(key).GetString()??"";
        var cfg=s.GetProperty("config");
        paired=s.GetProperty("paired").GetBoolean();
        OnBulb.Visibility=paired?Visibility.Visible:Visibility.Collapsed;
        DeviceName.Text=Text("name");
        bool selected=Text("ip")!="";
        Address.Text=selected?$"Tuya {s.GetProperty("version")}   ·   {Text("ip")}":"Local network";
        Pair.Visibility=!paired && selected?Visibility.Visible:Visibility.Collapsed;
        var choices=s.GetProperty("choices");
        Discover.Visibility=!paired && !selected && choices.GetArrayLength()==0?Visibility.Visible:Visibility.Collapsed;
        FindButton.Visibility=Discover.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        if(deviceList!=choices.GetRawText()){
            deviceList=choices.GetRawText();
            DeviceList.Children.Clear();
            if(choices.GetArrayLength()>1){
                int index=0;
                foreach(var choice in choices.EnumerateArray()){
                    int selectedIndex=index++;
                    var button=new Button{Content=choice.GetString(),Margin=new Thickness(0,0,0,8)};
                    button.Click+=async (_,_)=>await Command("select",new{index=selectedIndex});
                    DeviceList.Children.Add(button);
                }
            }
        }
        Manual.Visibility=paired?Visibility.Visible:Visibility.Collapsed;
        ForgetButton.IsEnabled=paired;
        Login.IsChecked=s.GetProperty("startup").GetBoolean();
        var now=at??DateTime.Now;
        Clock.Text=now.ToString("HH:mm",CultureInfo.InvariantCulture);
        bool enabled=cfg.GetProperty("enabled").GetBoolean();
        Status.Text=Text("error")!=""?"Check connection":!paired?"Pairing needed":
            enabled?"Schedule on":"Paired · Manual";
        string message=Text("error")!=""?Text("error"):Text("message");
        if(message!=latest || reload){
            latest=message;
            ShowText(Feedback,message,Text("error")!=""?Alert:Ok);
        }
        if(!initialized||reload){
            if(player.IsEnabled)Stop();
            draft=manualPreview=false;
            Saved.Visibility=Visibility.Collapsed;
            editing=true;
            stops.Clear();Ramp.GradientStops.Clear();
            foreach(var r in s.GetProperty("stops").EnumerateArray()){
                var color=Parse(r[2].GetString()!);
                stops.Add((r[0].GetDouble(),r[1].GetString()!,color,r[3].GetDouble()));
                Ramp.GradientStops.Add(new GradientStop(color,r[0].GetDouble()));
            }
            Start.Text=cfg.GetProperty("start").GetString();
            End.Text=cfg.GetProperty("end").GetString();
            High.Value=cfg.GetProperty("high").GetInt32();Low.Value=cfg.GetProperty("low").GetInt32();
            Temperature.Value=cfg.GetProperty("temperature").GetInt32();
            EndTemperature.Value=cfg.GetProperty("endTemperature").GetInt32();
            fadeMode=cfg.GetProperty("mode").GetString()!;
            if(!initialized && fadeMode=="white")Choose((Button)Palette.Children[0]);
            SwitchAt.Text=cfg.GetProperty("switchAt").GetString();
            TwoColour.IsChecked=cfg.GetProperty("custom").GetBoolean();
            StartHex.Text=cfg.GetProperty("startColour").GetString();
            EndHex.Text=cfg.GetProperty("endColour").GetString();
            whiteUntil=s.GetProperty("whiteUntil").GetDouble();
            Enabled.IsChecked=cfg.GetProperty("enabled").GetBoolean();
            Dark.IsChecked=cfg.GetProperty("off").GetBoolean();
            initialized=true;editing=false;UpdateFade();
        }
        // The controller identifies a running cycle by its local start date and time.
        // Keep that date across midnight and never infer activity from the toggle alone.
        var previous=cycleStart;
        if(previous is DateTime old && now>=old.AddMinutes(cycleMinutes) && !player.IsEnabled)
            manualPreview=false;
        cycleStart=null;
        if(paired && enabled && Text("error")=="" && Text("paused")!=Text("running") &&
           DateTime.TryParseExact(Text("running"),"s",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start)
           && ReadTime(cfg.GetProperty("end").GetString()!,out var end)){
            cycleMinutes=(end-TimeOnly.FromDateTime(start)).TotalMinutes;
            if(now>=start && now<start.AddMinutes(cycleMinutes)){
                cycleStart=start;
                double p=(now-start).TotalMinutes/cycleMinutes;
                double target=BrightnessAt(p,cfg.GetProperty("high").GetDouble(),cfg.GetProperty("low").GetDouble());
                Status.Text=$"Fading now   ·   {target:0}% scheduled";
            }
        }
        SyncTimeline(now);
        if(!busy && !Overlay.IsVisible && !Picker.IsVisible)Body.IsEnabled=true;
    }
    private void Edited(object sender,RoutedEventArgs e)
    {
        if(editing||!initialized)return;
        editing=true;
        if(High.Value<Low.Value){if(sender==Low)High.Value=Low.Value;else Low.Value=High.Value;}
        editing=false;
        draft=true;
        ShowText(Saved,"Unsaved changes",Peach);
        UpdateFade();
        SyncTimeline(DateTime.Now);
    }
    private static bool ReadTime(string text,out TimeOnly time)=>
        TimeOnly.TryParseExact(text,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out time);
    private void Preview()
    {
        if(!initialized)return;
        HighOut.Text=$"{High.Value}%";LowOut.Text=$"{Low.Value}%";
        Enabled.Content=Enabled.IsChecked==true?"On":"Off";
        double p=Scrub.Value/1000;
        Scene.SetTime(p);
        ShowFrame(p,BrightnessAt(p,High.Value,Low.Value));
    }
    private double BrightnessAt(double p,double high,double low){
        int i=Math.Max(1,stops.FindIndex(s=>s.p>=p));
        var a=stops[i-1];var b=stops[i];
        double f=(p-a.p)/(b.p-a.p);
        return high+(low-high)*(a.dim+f*(b.dim-a.dim));
    }
    private void SyncTimeline(DateTime now){
        if(live!=null)return;
        bool wasFollowing=timelineTime.HasValue;
        timelineTime=null;
        // A draft has its own time range. Follow the clock when it fits, but keep
        // the saved schedule's target in the bulb panel throughout editing.
        double elapsed=(TimeOnly.FromDateTime(now)-begins).TotalMinutes;
        bool inRange=validTimes && elapsed<durationMinutes && cycleStart is DateTime start
            && now>=start && now<start.AddMinutes(cycleMinutes);
        BackToLive.Visibility=inRange && manualPreview ? Visibility.Visible:Visibility.Collapsed;
        BackToLive.Content=draft?"Back to now":"Back to live";
        if(inRange && !manualPreview && !player.IsEnabled){
            timelineTime=now;
            // Updating the slider is display-only. Do not treat it as a user scrub.
            settingTimeline=true;
            try { Scrub.Value=1000*elapsed/durationMinutes; }
            finally { settingTimeline=false; }
            Preview();
        }else if(wasFollowing)Preview();
        PreviewHeading();
    }
    private void HoldTimeline(){
        if(player.IsEnabled)Stop();
        manualPreview=true;
        if(timelineTime.HasValue)BackToLive.Visibility=Visibility.Visible;
        timelineTime=null;
        PreviewHeading();
    }
    private void ReturnToLive(object sender,RoutedEventArgs e)=>ResumeTimeline();
    private void ResumeTimeline(){
        Stop();
        manualPreview=false;
        SyncTimeline(DateTime.Now);
    }
    private void PreviewHeading(){
        if(live!=null)return;
        PreviewLabel.Text=draft?"UNSAVED PREVIEW":timelineTime.HasValue?"LIVE SCHEDULE":
            manualPreview?"TIMELINE PREVIEW":
            paired && OnBulb.IsChecked==true?"BULB PREVIEW    ·    12 SEC":"ON-SCREEN PREVIEW";
    }
    private async void PlayClick(object sender,RoutedEventArgs e)
    {
        if(player.IsEnabled || live!=null){Stop();return;}
        if(!validTimes){ShowText(Saved,Explanation.Text,Alert);return;}
        HoldTimeline();
        if(paired && OnBulb.IsChecked==true){
            await PlayOnBulb();
            return;
        }
        Scrub.Value=0;watch.Restart();player.Start();Play.Content="Ⅱ   Pause preview";
    }
    private void Stop(){
        watch.Stop();player.Stop();
        if(live!=null){
            live.Cancel();
            Play.Content="Restoring…";
            return;
        }
        Play.Content="▷   Play preview";
    }

    private void LockPreview(bool locked){
        FadePanel.IsEnabled=SchedulePanel.IsEnabled=Manual.IsEnabled=OnBulb.IsEnabled=SettingsButton.IsEnabled=
            DanceButton.IsEnabled=FindButton.IsEnabled=Scrub.IsEnabled=!locked;
    }

    private async Task PlayOnBulb()
    {
        using var cancel=new CancellationTokenSource();
        live=cancel;
        BackToLive.Visibility=Visibility.Collapsed;
        LockPreview(true);
        Scrub.Value=0;
        Play.Content="■   Stop & restore";
        PreviewLabel.Text="CONNECTING TO BULB";
        ShowText(Feedback,"Reading the bulb’s current setting…",Peach);
        string? error=null;
        bool started=false;
        try{
            var start=await controller.Request("preview_start",Inputs());
            if(start.TryGetProperty("failure",out var failure)){
                error=failure.GetString();return;
            }
            started=true;
            cancel.Token.ThrowIfCancellationRequested();
            PreviewLabel.Text="LIVE BULB PREVIEW";
            ShowText(Feedback,"Playing on "+DeviceName.Text+". The previous setting will return automatically.",Peach);
            watch.Restart();player.Start();
            while(true){
                await Task.Delay(280,cancel.Token);
                var position=Math.Min(1,watch.Elapsed.TotalSeconds/12);
                var frame=await controller.Request("preview_frame",new {position});
                if(frame.TryGetProperty("failure",out failure)){
                    error=failure.GetString();break;
                }
                if(position>=1){
                    await Task.Delay(550,cancel.Token);
                    break;
                }
            }
        }catch(OperationCanceledException){}
        catch{error="Lost contact with the bulb controller. Check the light.";}
        finally{
            player.Stop();watch.Stop();
            if(started){
                Play.Content="Restoring…";
                try{
                    var end=await controller.Request("preview_end");
                    if(end.TryGetProperty("failure",out var failure))error=failure.GetString();
                    else RenderState(end);
                }catch{error="Couldn’t confirm the previous setting. Check the bulb.";}
            }
            live=null;
            LockPreview(false);
            manualPreview=false;
            SyncTimeline(DateTime.Now);
            Play.Content="▷   Play preview";
            ShowText(Feedback,error??"Preview ended. Previous light setting restored.",error==null?Ok:Alert);
        }
    }

    private async Task<bool> Command(string name,object? payload=null,TextBlock? destination=null)
    {
        if(busy)return false;
        busy=true;
        var label=destination??Feedback;
        Body.IsEnabled=false; Overlay.IsEnabled=false;
        ShowText(label,name=="find"?"Listening for the bulb…":"Working…",Peach);
        try{
            var result=await controller.Request(name,payload);
            if(result.TryGetProperty("failure",out var failure)){
                ShowText(label,failure.GetString()!,Alert);return false;
            }
            ShowText(label,"",Ok);
            if(name=="qr"){
                var rows=result.GetProperty("matrix");
                int n=rows.GetArrayLength();
                byte[] pixels=new byte[n*n];
                for(int y=0;y<n;y++)for(int x=0;x<n;x++)
                    pixels[y*n+x]=rows[y][x].GetBoolean()?(byte)0:(byte)255;
                QrImage.Source=BitmapSource.Create(n,n,96,96,PixelFormats.Gray8,null,pixels,n);
                Scan.Visibility=Visibility.Visible;
                Scan.BringIntoView();
            }else{
                latest="";
                RenderState(result,name is "save" or "forget");
                if(name=="save"){
                    ShowText(Saved,latest,Ok);
                    ShowText(Feedback,"",Ok);
                }
                if(name is "key" or "finish" or "forget" or "select" or "find"){
                    Scan.Visibility=KeyPanel.Visibility=Visibility.Collapsed;QrImage.Source=null;
                    Code.Clear();LocalKey.Clear();
                }
            }
            return true;
        }catch{
            ShowText(label,"Lumos lost contact with the controller. Please retry.",Alert);
            return false;
        }finally{busy=false;Body.IsEnabled=!Overlay.IsVisible;Overlay.IsEnabled=true;}
    }
    private async void Save(object sender,RoutedEventArgs e)
    {
        await Command("save",Inputs(),Saved);
    }
    private async void Find(object sender,RoutedEventArgs e)=>await Command("find");
    private async void Check(object sender,RoutedEventArgs e)=>await Command("check");
    private async void Off(object sender,RoutedEventArgs e)=>await Command("off");
    private async void ApplyColour(object sender,RoutedEventArgs e)=>await Command("manual",new {
        hex=chosen,level=(int)Level.Value,white=whiteSelected,temperature=(int)Temperature.Value});
    private async void GetQR(object sender,RoutedEventArgs e)
    {
        string value=Code.Password;Code.Clear();Scan.Visibility=Visibility.Collapsed;QrImage.Source=null;
        await Command("qr",new {code=value});
    }
    private async void Finish(object sender,RoutedEventArgs e)=>await Command("finish");
    private void ShowKey(object sender,RoutedEventArgs e)
    {
        KeyPanel.Visibility=KeyPanel.IsVisible?Visibility.Collapsed:Visibility.Visible;
        if(KeyPanel.IsVisible)LocalKey.Focus();else LocalKey.Clear();
    }
    private async void PairKey(object sender,RoutedEventArgs e)
    {
        var value=LocalKey.Password;LocalKey.Clear();await Command("key",new {key=value});
    }
    private void Choose(Button b)
    {
        foreach(Button item in Palette.Children)item.BorderThickness=new Thickness(item==b?3:0);
        chosen=(string)b.Tag;
        whiteSelected=b==Palette.Children[0];
        ApplyButton.Content=whiteSelected?"Apply white light":"Apply colour";
    }
    private void Custom(object sender,RoutedEventArgs e)
    {
        PickColour("Manual colour",chosen,c=>{
            custom.Background=new SolidColorBrush(c);
            custom.Tag=ColourPicker.Format(c);Choose(custom);
        });
    }
    private void OpenSettings(object sender,RoutedEventArgs e){
        AudioSettings.Refresh();
        Body.IsEnabled=false;Overlay.Visibility=Visibility.Visible;Login.Focus();
    }
    private void Done(object sender,RoutedEventArgs e){
        Overlay.Visibility=Visibility.Collapsed;Body.IsEnabled=!busy;SettingMessage.Text="";
    }
    private async void LoginClick(object sender,RoutedEventArgs e){
        if(!await Command("startup",new {enable=Login.IsChecked==true},SettingMessage))Login.IsChecked=Login.IsChecked!=true;
    }
    private async void Forget(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,"Remove the saved local key and disable automation?","Forget bulb",
            MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes){
            if(await Command("forget",null,SettingMessage))Done(this,e);
            else Body.IsEnabled=false;
        }
    }
    private void Quit(object sender,RoutedEventArgs e)=>((App)Application.Current).ExitApp();
}
