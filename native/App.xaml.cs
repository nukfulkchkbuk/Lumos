using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Forms=System.Windows.Forms;

namespace Lumos;

internal sealed class ControllerClient : IDisposable
{
    private Process? child;
    private readonly SemaphoreSlim gate = new(1);
    private readonly string root = AppContext.BaseDirectory;

    private Process Start()
    {
        var options = new ProcessStartInfo(Path.Combine(root,"Controller","Controller.exe"))
        {
            WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false), StandardOutputEncoding=Encoding.UTF8
        };
        options.Environment["PYTHONUTF8"]="1";
        var p=Process.Start(options)!;
        p.BeginErrorReadLine();
        return p;
    }

    public async Task<JsonElement> Request(string command,object? data=null)
    {
        await gate.WaitAsync();
        try {
            if(child==null || child.HasExited){
                child?.Dispose();
                child=Start();
            }
            await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {command,data}));
            await child.StandardInput.FlushAsync();
            string line=await child.StandardOutput.ReadLineAsync() ?? throw new IOException();
            return JsonSerializer.Deserialize<JsonElement>(line);
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        if(child==null)return;
        try {
            child.StandardInput.Close();
            if(!child.WaitForExit(8000))child.Kill(true);
        }catch(InvalidOperationException){}
        child.Dispose();
    }
}

public partial class App : Application
{
    private Mutex? owner;
    private EventWaitHandle? bringBack;
    private RegisteredWaitHandle? listener;
    private Forms.NotifyIcon? tray;
    private MainWindow? window;
    private readonly ControllerClient controller=new();
    private bool quitting;
    private const string Id=@"Local\Lumos.Evening.Public.1";
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if LUMOS_TEST
        RenderChecks.Run(this,controller);
        return;
#else
        bool silent=Array.IndexOf(e.Args,"--silent")>=0;
        owner=new Mutex(false,Id,out bool first);
        bringBack=new EventWaitHandle(false,EventResetMode.AutoReset,Id+".Open");
        if(!first){
            if(!silent)bringBack.Set();
            Shutdown();return;
        }
        window=new MainWindow(controller);
        MainWindow=window;
        window.Closing+=(_,args)=>{
            if(!quitting){
                args.Cancel=true;
                window.Conceal();
            }
        };
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Open Lumos",null,(_,_)=>Restore());
        menu.Items.Add("Quit Lumos",null,(_,_)=>ExitApp());
        tray=new Forms.NotifyIcon{
            Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text="Lumos · Evening light",ContextMenuStrip=menu,Visible=true
        };
        tray.MouseClick+=(_,args)=>{if(args.Button==Forms.MouseButtons.Left)Restore();};
        listener=ThreadPool.RegisterWaitForSingleObject(bringBack,(_,_)=>Dispatcher.BeginInvoke(Restore),null,-1,false);
        if(!silent)window.Show();
        window.Begin();
#endif
    }

    private void Restore()
    {
        if(window==null||quitting)return;
        window.Show();
        if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        window.Activate();
    }
    public void ExitApp()
    {
        quitting=true;
        Shutdown();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        window?.Dance.Leave();
        listener?.Unregister(null);
        tray?.Dispose();
        controller.Dispose();
        bringBack?.Dispose();
        owner?.Dispose();
        base.OnExit(e);
    }
}
