using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Lumos;

internal readonly record struct Bands(double Bass, double Mid, double High);
internal readonly record struct DanceFrame(Color Colour, int Level, Bands Meter);

// Process short windows on the audio thread. The UI only needs the three peak
// energies since its last update, even when a slow bulb skips several frames.
internal sealed class Spectrum(int rate)
{
    private readonly object gate = new();
    private readonly double dc = Pole(30, rate), low = Pole(175, rate), high = Pole(2800, rate);
    private static double Pole(double hz, int sampleRate) => 1 - Math.Exp(-2*Math.PI*hz/sampleRate);
    private double offset, bass, bass2, body, b2, m2, h2;
    private int samples;
    private Bands peak;

    public void Feed(ReadOnlySpan<float> pcm, int channels, int channel=-1)
    {
        if(channel>=channels) throw new ArgumentOutOfRangeException(nameof(channel));
        // Stereo USB interfaces often carry one microphone and one empty input.
        // Choose the stronger channel for this block without halving its level.
        if(channel==-2 && channels==2)
        {
            double left=0, right=0;
            for(int i=0; i+1<pcm.Length; i+=2){
                left+=pcm[i]*pcm[i]; right+=pcm[i+1]*pcm[i+1];
            }
            channel=left>=right ? 0 : 1;
        }
        for(int i=0; i+channels<=pcm.Length; i+=channels)
        {
            double x=0;
            if(channel>=0) x=pcm[i+channel];
            else for(int j=0;j<channels;j++) x+=pcm[i+j]/channels;
            x=double.IsFinite(x) ? Math.Clamp(x,-1,1) : 0;
            offset+=dc*(x-offset);
            x-=offset;
            bass+=low*(x-bass);
            bass2+=low*(bass-bass2);
            body+=high*(x-body);
            double mid=body-bass, treble=x-body;
            b2+=bass2*bass2;
            m2+=mid*mid;
            h2+=treble*treble;
            if(++samples<rate/50) continue;
            lock(gate)
                peak=new(Math.Max(peak.Bass,Math.Sqrt(b2/samples)),
                         Math.Max(peak.Mid,Math.Sqrt(m2/samples)),
                         Math.Max(peak.High,Math.Sqrt(h2/samples)));
            samples=0;
            b2=m2=h2=0;
        }
    }

    public Bands Take()
    {
        lock(gate) { var value=peak; peak=default; return value; }
    }
}

internal sealed record AudioEndpoint(string? Id, string Name)
{
    public override string ToString()=>Name;
    public static List<AudioEndpoint> List(bool microphone)
    {
        var choices=new List<AudioEndpoint>{new(null,"Windows default")};
        using var devices=new MMDeviceEnumerator();
        foreach(var d in devices.EnumerateAudioEndPoints(microphone?DataFlow.Capture:DataFlow.Render,DeviceState.Active))
            using(d) choices.Add(new(d.ID,d.FriendlyName));
        return choices;
    }
}

internal sealed class DanceInput : IDisposable
{
    private readonly MMDevice device;
    private WasapiCapture? input;
    public Spectrum Levels {get;}
    private volatile bool stopped;
    public bool Stopped=>stopped;

    public DanceInput(bool microphone, string? id, int channel)
    {
        using var devices=new MMDeviceEnumerator();
        device=id==null ? devices.GetDefaultAudioEndpoint(microphone?DataFlow.Capture:DataFlow.Render,Role.Multimedia)
                        : devices.GetDevice(id);
        try
        {
            input=microphone ? new WasapiCapture(device,false,40) : new WasapiLoopbackCapture(device);
            var format=input.WaveFormat;
            if(channel>=format.Channels) throw new ArgumentException("Missing input channel.");
            if(format.Encoding!=WaveFormatEncoding.IeeeFloat || format.BitsPerSample!=32)
                input.WaveFormat=WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate,format.Channels);
            Levels=new Spectrum(format.SampleRate);
            input.DataAvailable+=(_,e)=>Levels.Feed(
                MemoryMarshal.Cast<byte,float>(e.Buffer.AsSpan(0,e.BytesRecorded)),format.Channels,channel);
            input.RecordingStopped+=(_,_)=>stopped=true;
            input.StartRecording();
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        try { input?.Dispose(); }
        finally { input=null; device.Dispose(); }
    }
}

internal sealed class DanceLights
{
    private double average, cooldown, position, target, envelope;
    public DanceFrame Next(Bands raw, double dt, double sensitivity, double speed, double smooth,
                           bool bassOnly, double min, double max, Color[] palette)
    {
        dt=Math.Clamp(dt,0.01,0.6);
        double gain=14*Math.Pow(10,(sensitivity-50)/45);
        double Scale(double rms)=>1-Math.Exp(-Math.Max(0,rms*gain-.035));
        double bass=Scale(raw.Bass), mid=Scale(raw.Mid), high=Scale(raw.High*1.7);
        double amount=bassOnly ? bass : Math.Max(bass,Math.Max(mid*.85,high*.68));
        cooldown-=dt;
        if(bass>Math.Max(.14,average*1.38+.04) && cooldown<=0)
        {
            target+=.25+speed*.009;
            cooldown=.65-speed*.004;
        }
        average+=(bass-average)*(1-Math.Exp(-dt/.6));
        if(!bassOnly) target+=dt*(mid+high*.65)*(.04+speed*.009);
        // Limit how far the palette can run ahead during a burst of kicks.
        target=Math.Min(position+1.2,target);
        position+=(target-position)*(1-Math.Exp(-dt/(.045+smooth*.008)));
        if(position>=palette.Length){ position-=palette.Length; target-=palette.Length; }
        double response=amount>envelope ? .035+smooth*.003 : .15+smooth*.011;
        envelope+=(amount-envelope)*(1-Math.Exp(-dt/response));
        int level=(int)Math.Round(min+envelope*(max-min));
        int index=(int)position;
        var a=palette[index];
        var b=palette[(index+1)%palette.Length];
        double f=position-index;
        double Mix(byte x,byte y)=>x+(y-x)*f;
        double r=Mix(a.R,b.R),g=Mix(a.G,b.G),blue=Mix(a.B,b.B);
        double peak=Math.Max(r,Math.Max(g,blue));
        if(peak==0) peak=r=g=blue=1;
        byte Dim(double v)=>(byte)Math.Round(255*(v/peak)*level/100);
        return new(Color.FromRgb(Dim(r),Dim(g),Dim(blue)),level,new(bass,mid,high));
    }
}
