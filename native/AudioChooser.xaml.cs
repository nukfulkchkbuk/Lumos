using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lumos;

public partial class AudioChooser : UserControl
{
    private sealed record Preferences(bool Mic=true,string? Input=null,string? Output=null,int Channel=0);
    private static readonly string FileName=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Lumos","audio.bin");
    private static Preferences current=Load();
    private bool refreshing;
    internal bool Microphone=>current.Mic;
    internal int InputChannel=>!Microphone ? -1 : Channel.SelectedIndex switch {1=>0,2=>1,_=>-2};
    internal AudioEndpoint? Selected=>Device.SelectedItem as AudioEndpoint;

    public AudioChooser()
    {
        InitializeComponent();
        Device.SelectionChanged+=(_,_)=>Save();
        Channel.SelectionChanged+=(_,_)=>Save();
    }

    private static Preferences Load()
    {
#if !LUMOS_TEST
        try {
            if(File.Exists(FileName))
                return JsonSerializer.Deserialize<Preferences>(ProtectedData.Unprotect(
                    File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser)) ?? new();
        } catch { }
#endif
        return new();
    }

    private void Save()
    {
        if(refreshing)return;
        if(Selected is AudioEndpoint item)
            current=Microphone ? current with {Input=item.Id,Channel=Channel.SelectedIndex}
                               : current with {Output=item.Id};
        Hint();
#if !LUMOS_TEST
        try {
            byte[] data=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(current),null,DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllBytes(FileName,data);
        } catch {
            SourceHint.Text="Audio settings are available for this session only. Couldn’t save to your profile.";
        }
#endif
    }

    private void SourceClick(object sender,RoutedEventArgs e)
    {
        current=current with {Mic=sender==Mic};
        Refresh();
        Save();
    }
    private void RefreshClick(object sender,RoutedEventArgs e)=>Refresh();

    private void Hint()
    {
        SourceHint.Text=Selected==null ? "Device unavailable. Choose another or reconnect and refresh."
            : Microphone ? "Auto follows the louder stereo input. The mic only starts when you press Start dancing."
            : "Use the speakers or headphones playing your music. All sounds on this output will affect the light.";
    }

    internal void Refresh()
    {
        refreshing=true;
        try {
            Mic.Background=Microphone ? Brushes.SlateBlue : new SolidColorBrush(Color.FromRgb(51,54,66));
            PC.Background=!Microphone ? Brushes.SlateBlue : new SolidColorBrush(Color.FromRgb(51,54,66));
            Channel.Visibility=Microphone ? Visibility.Visible : Visibility.Collapsed;
            Channel.SelectedIndex=Math.Clamp(current.Channel,0,2);
            var options=AudioEndpoint.List(Microphone);
            Device.ItemsSource=options;
            Device.SelectedIndex=options.FindIndex(o=>o.Id==(Microphone?current.Input:current.Output));
            Hint();
        } catch {
            Device.ItemsSource=null;
            SourceHint.Text="Windows audio is unavailable. Check your device and refresh.";
        } finally { refreshing=false; }
    }
}
