using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lumos;

public partial class ColourPicker : UserControl
{
    private double hue, saturation;
    private Color selected;
    private bool updating;
    private Action<Color?>? completed;
    private const double Radius=117, Centre=122;
    private const string Help="Drag on the wheel or enter hex or RGB values. The brightness slider scales this colour.";

    public ColourPicker()
    {
        InitializeComponent();
        Value.ValueChanged+=(_,_)=>{if(!updating)FromWheel();};
        Hex.TextChanged+=(_,_)=>{
            if(updating)return;
            string text=Hex.Text.Trim();
            if(text.StartsWith('#'))text=text[1..];
            if(text.Length==6 && int.TryParse(text,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int number))
                SetRgb(Color.FromRgb((byte)(number>>16),(byte)(number>>8),(byte)number),Hex);
            else Invalid("Enter a six-digit hex colour, such as #FF6535.");
        };
        foreach(var box in new[]{Red,Green,Blue})
            box.TextChanged+=(_,_)=>{
                if(updating)return;
                if(byte.TryParse(Red.Text,out var r) && byte.TryParse(Green.Text,out var g) && byte.TryParse(Blue.Text,out var b))
                    SetRgb(Color.FromRgb(r,g,b),box);
                else Invalid("Enter a number from 0 to 255 in each RGB field.");
            };
    }

    internal static string Format(Color c)=>$"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public void Open(string title,Color initial,Action<Color?> callback)
    {
        Disc.Fill??=MakeWheel();
        Heading.Text=title;
        Original.Background=new SolidColorBrush(initial);
        completed=callback;
        hue=0;saturation=0;
        SetRgb(initial,null);
        Visibility=Visibility.Visible;
        Hex.Focus();Hex.SelectAll();
    }
    private static Brush MakeWheel()
    {
        const int n=480;
        byte[] pixels=new byte[n*n*4];
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            double dx=(x+.5)*2/n-1,dy=(y+.5)*2/n-1;
            var c=Hsv(Math.Atan2(dy,dx),Math.Min(1,Math.Sqrt(dx*dx+dy*dy)),255);
            int i=4*(y*n+x);
            pixels[i]=c.B;pixels[i+1]=c.G;pixels[i+2]=c.R;pixels[i+3]=255;
        }
        var image=BitmapSource.Create(n,n,96,96,PixelFormats.Bgr32,null,pixels,4*n);
        image.Freeze();
        return new ImageBrush(image);
    }
    internal static Color Hsv(double radians,double s,double v)
    {
        double h=(radians*3/Math.PI+6)%6;
        double chroma=s*v, x=chroma*(1-Math.Abs(h%2-1)), m=v-chroma;
        var (r,g,b)=(int)h switch{
            0=>(chroma,x,0d),1=>(x,chroma,0d),2=>(0d,chroma,x),
            3=>(0d,x,chroma),4=>(x,0d,chroma),_=>(chroma,0d,x)
        };
        return Color.FromRgb((byte)Math.Round(r+m),(byte)Math.Round(g+m),(byte)Math.Round(b+m));
    }
    private void SetRgb(Color color,TextBox? source)
    {
        double r=color.R,g=color.G,b=color.B;
        double max=Math.Max(r,Math.Max(g,b)),d=max-Math.Min(r,Math.Min(g,b));
        if(d>0)hue=Math.PI/3*(max==r?(g-b)/d:max==g?(b-r)/d+2:(r-g)/d+4);
        if(max>0)saturation=d/max;
        updating=true;Value.Value=max;updating=false;
        Paint(color,source);
    }
    private void Paint(Color c,TextBox? source)
    {
        selected=c;
        updating=true;
        if(source!=Hex)Hex.Text=Format(c);
        if(source==null||source==Hex){
            Red.Text=c.R.ToString();Green.Text=c.G.ToString();Blue.Text=c.B.ToString();
        }
        Current.Background=new SolidColorBrush(c);
        Shade.Opacity=1-Value.Value/255;
        ValueLabel.Text=$"{Value.Value/255:0%}";
        Bright.Color=Hsv(hue,saturation,255);
        Canvas.SetLeft(Marker,Centre-9+Radius*saturation*Math.Cos(hue));
        Canvas.SetTop(Marker,Centre-9+Radius*saturation*Math.Sin(hue));
        Hint.Text=Help;Accept.IsEnabled=true;
        updating=false;
    }
    private void Invalid(string text){Hint.Text=text;Accept.IsEnabled=false;}
    private void FromWheel()=>Paint(Hsv(hue,saturation,Value.Value),null);
    private void Pick(Point p){
        double dx=p.X-Centre,dy=p.Y-Centre;
        hue=Math.Atan2(dy,dx);
        saturation=Math.Min(1,Math.Sqrt(dx*dx+dy*dy)/Radius);
        if(Value.Value==0)Value.Value=255;
        FromWheel();
    }
    private void Press(object sender,MouseButtonEventArgs e){Wheel.CaptureMouse();Pick(e.GetPosition(Wheel));}
    private void Drag(object sender,MouseEventArgs e){if(Wheel.IsMouseCaptured)Pick(e.GetPosition(Wheel));}
    private void Release(object sender,MouseButtonEventArgs e){Wheel.ReleaseMouseCapture();}
    private void KeyPressed(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape){e.Handled=true;Dismiss();}
        else if(e.Key==Key.Enter && Accept.IsEnabled){e.Handled=true;Finish(selected);}
    }
    private void Confirm(object sender,RoutedEventArgs e)=>Finish(selected);
    private void Cancel(object sender,RoutedEventArgs e)=>Dismiss();
    public void Dismiss()=>Finish(null);
    private void Finish(Color? result){
        var callback=completed;completed=null;
        Visibility=Visibility.Collapsed;
        callback?.Invoke(result);
    }
}
