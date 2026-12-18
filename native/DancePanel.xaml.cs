using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lumos;

public partial class DancePanel : UserControl
{
    private sealed record StylePreset(string Name,int Speed,int Smooth,bool Bass,params string[] Palette);
    private static readonly StylePreset[] styles={
        new("Disco",95,14,false,"#FF287E","#7537FF","#00E5D2","#FFBD28"),
        new("Chill",36,60,false,"#AF63FF","#457DFF","#31E5D4","#FF7A97"),
        new("House",79,26,true,"#FF553D","#BD30FF","#393DFF","#00E1FC"),
        new("Ambient",9,95,false,"#FF9039","#FD4F73","#9D61FF","#457ADA")
    };
    private readonly Color[] colours=new Color[4];
    private ControllerClient controller=null!;
    private ColourPicker picker=null!;
    private Action? finished;
    private CancellationTokenSource? session;
    private DanceInput? input;
    private bool leaving;
    private const string Info="Start switches the bulb to RGB. Stop restores the light and resumes your schedule.";

    public DancePanel()
    {
        InitializeComponent();
        for(int i=0;i<4;i++){
            int index=i;
            var b=new Button{Content=styles[i].Name,Margin=new Thickness(3,0,3,0),Padding=new Thickness(0,9,0,9)};
            b.Click+=(_,_)=>Preset(index);
            Presets.Children.Add(b);
            var well=new Button{Height=40,Margin=new Thickness(4,0,4,0)};
            well.Click+=(_,_)=>Edit(index);
            Swatches.Children.Add(well);
        }
        Floor.ValueChanged+=(_,_)=>{ if(Ceiling.Value<Floor.Value)Ceiling.Value=Floor.Value; };
        Ceiling.ValueChanged+=(_,_)=>{ if(Floor.Value>Ceiling.Value)Floor.Value=Ceiling.Value; };
        Ceiling.Value=55;Floor.Value=6;Gain.Value=55;
        Preset(1);
    }

    private void Preset(int index)
    {
        var style=styles[index];
        Speed.Value=style.Speed;
        Smooth.Value=style.Smooth;
        BassOnly.IsChecked=style.Bass;
        for(int i=0;i<4;i++){
            var button=(Button)Presets.Children[i];
            button.Background=i==index ? Brushes.SlateBlue : new SolidColorBrush(Color.FromRgb(51,54,66));
            SetColour(i,(Color)ColorConverter.ConvertFromString(style.Palette[i]));
        }
    }

    private void Edit(int index)
    {
        IsEnabled=false;
        picker.Open($"Dance colour {index+1}",colours[index],choice=>{
            IsEnabled=true;
            if(choice.HasValue) SetColour(index,choice.Value);
        });
    }

    private void SetColour(int i,Color c)
    {
        colours[i]=c;
        var well=(Button)Swatches.Children[i];
        well.Background=new SolidColorBrush(c);
        well.ToolTip=ColourPicker.Format(c);
        AutomationProperties.SetName(well,$"Dance colour {i+1} · {well.ToolTip}");
        if(session==null)Standby();
    }

    internal void Open(ControllerClient client,ColourPicker wheel,bool paired,Action done)
    {
        controller=client;picker=wheel;finished=done;
        leaving=false;
        Visibility=Visibility.Visible;
        Audio.Refresh();
        Standby();
        Notice.Text=paired ? Info : "Pair a bulb on the Evening light screen before starting Dance mode.";
        Go.IsEnabled=paired;
        if(paired)Go.Focus();else Back.Focus();
    }

    private void Standby()
    {
        Signal.Text="RGB   ·   STANDBY";
        LiveLevel.Text="Ready";
        Display(new(colours[0],30,default));
    }
    private void Display(DanceFrame frame)
    {
        BassBar.Width=97*frame.Meter.Bass;
        MidBar.Width=97*frame.Meter.Mid;
        HighBar.Width=97*frame.Meter.High;
        Orb.Width=Orb.Height=78+frame.Level*.43;
        Orb.Fill=new SolidColorBrush(frame.Colour);
        Glow.Color=frame.Colour;
    }

    private void BackClick(object sender,RoutedEventArgs e)=>Leave();

    internal void Leave()
    {
        if(Visibility!=Visibility.Visible)return;
        leaving=true;
        picker.Dismiss();
        if(session!=null)Cancel();
        else ClosePanel();
    }
    private void ClosePanel()
    {
        Visibility=Visibility.Collapsed;
        finished?.Invoke();finished=null;
    }

    private void ReleaseAudio()
    {
        var capture=input; input=null;
        try { capture?.Dispose(); } catch { }
    }
    private void Cancel()
    {
        ReleaseAudio();
        Go.Content="Restoring…";
        Go.IsEnabled=false;
        Signal.Text="RGB   ·   STOPPING";
        Notice.Text="Audio stopped. Returning to the previous light setting…";
        session?.Cancel();
    }

    private async void Toggle(object sender,RoutedEventArgs e)
    {
        if(session!=null){Cancel();return;}
        if(Audio.Selected is not AudioEndpoint endpoint){
            Notice.Text="Select an available audio device first.";return;
        }
        var mic=Audio.Microphone;
        try { input=new DanceInput(mic,endpoint.Id,Audio.InputChannel); }
        catch {
            Notice.Text=mic ? "Couldn’t open the microphone. Try Auto and check microphone access for desktop apps in Windows privacy settings."
                            : "Couldn’t open this output. Check your speakers or headphones and refresh the list.";
            return;
        }
        using var cancel=new CancellationTokenSource();
        session=cancel;
        Audio.IsEnabled=false;
        Go.Content="■   Stop & restore";
        Signal.Text=mic ? "LIVE   ·   MIC" : "LIVE   ·   PC";
        Notice.Text="Reading the bulb’s current setting…";
        var clock=Stopwatch.StartNew();
        double previous=0;
        var lights=new DanceLights();
        bool started=false;
        string? error=null;
        try {
            while(!cancel.IsCancellationRequested){
                if(input.Stopped){error="Audio input stopped. Reconnect the device and refresh.";break;}
                double now=clock.Elapsed.TotalSeconds;
                var frame=lights.Next(input.Levels.Take(),now-previous,Gain.Value,Speed.Value,Smooth.Value,
                    BassOnly.IsChecked==true,Floor.Value,Ceiling.Value,colours);
                previous=now;
                Display(frame);
                LiveLevel.Text=frame.Level+"%";
                var c=frame.Colour;
                // int[] serialises as numbers. Never send audio samples to the controller.
                var reply=await controller.Request(started?"dance_frame":"dance_start",
                    new {rgb=new int[]{c.R,c.G,c.B}});
                if(reply.TryGetProperty("failure",out var failure)){
                    error=failure.GetString();break;
                }
                started=true;
                cancel.Token.ThrowIfCancellationRequested();
                Notice.Text=frame.Meter==default ? "Listening for music. Adjust sensitivity if the meters stay low."
                    : frame.Level==Floor.Value ? "The signal is low. Try increasing sensitivity."
                    : "Dance mode is live. Stop or return to Evening light to restore your lighting.";
                // One outstanding request at most. Sample the latest sound after a slow response.
                int elapsed=(int)((clock.Elapsed.TotalSeconds-now)*1000);
                await Task.Delay(Math.Max(8,150-elapsed),cancel.Token);
            }
        } catch(OperationCanceledException) { }
        catch { error="Lost contact with the bulb controller. Check the light."; }
        finally {
            ReleaseAudio();
            Go.IsEnabled=false;
            if(started){
                try {
                    var end=await controller.Request("dance_end");
                    if(end.TryGetProperty("failure",out var failure) && error==null) error=failure.GetString();
                } catch { error="Couldn’t confirm restoration. Check the bulb."; }
            }
            session=null;
            Audio.IsEnabled=Go.IsEnabled=true;
            Go.Content="▶   Start dancing";
            Notice.Text=error??"Dance mode stopped. Previous light setting restored.";
            Standby();
            if(leaving)ClosePanel();
        }
    }
}
