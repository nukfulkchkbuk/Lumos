using System;
using System.Windows;
using System.Windows.Media;

namespace Lumos;

public sealed class Landscape : FrameworkElement
{
    double phase = .69;
    public void SetTime(double p) { phase = p; InvalidateVisual(); }

    static Color C(string code) => (Color)ColorConverter.ConvertFromString(code);
    static SolidColorBrush Solid(string hex) => new(C(hex));
    static Color Mix(Color a, Color b, double p)
    {
        byte M(byte x, byte y) => (byte)Math.Round(x + (y-x)*p);
        return Color.FromRgb(M(a.R,b.R),M(a.G,b.G),M(a.B,b.B));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double p = phase;
        Color Sky(string a, string b, string c) =>
            p < .7 ? Mix(C(a),C(b),p/.7) : Mix(C(b),C(c),(p-.7)/.3);
        var size = RenderSize;
        var clip = new RectangleGeometry(new Rect(0,0,size.Width,size.Height+16),16,16);
        dc.PushClip(clip);
        dc.PushClip(new RectangleGeometry(new Rect(size)));
        dc.PushTransform(new ScaleTransform(size.Width/700,size.Height/270));
        var sky = new LinearGradientBrush { StartPoint=new(0,0), EndPoint=new(0,1) };
        sky.GradientStops.Add(new(Sky("#408DCB","#735B87","#191D43"),0));
        sky.GradientStops.Add(new(Sky("#9FD8F2","#F99173","#833963"),.54));
        sky.GradientStops.Add(new(Sky("#FFF3D0","#FFCD80","#E56955"),.79));
        dc.DrawRectangle(sky,null,new Rect(0,0,700,270));
        var rng=new Random(1568);
        double R()=>rng.NextDouble();
        dc.PushOpacity(Math.Clamp((p-.62)*2.5,0,1));
        for(int i=0;i<78;i++)
        {
            double r=.28+R()*.84;
            dc.DrawEllipse(Brushes.White,null,new Point(700*R(),130*R()),r,r);
        }
        dc.Pop();
        double xSun=407+122*p, ySun=52+177*p*p;
        var glow=new RadialGradientBrush(C("#CBFFDF91"),C("#00FFAE5B"));
        dc.DrawEllipse(glow,null,new Point(xSun,ySun),194,194);
        dc.DrawEllipse(Solid("#FFF3C4"),null,new Point(xSun,ySun),38*size.Height/270*700/size.Width,38);
        void Fill(string path,string fill)=>dc.DrawGeometry(Solid(fill),null,Geometry.Parse(path));
        Fill("M0 124 L110 94 174 119 217 116 314 158 372 152 421 174 460 165 511 166 575 139 625 144 700 95 V214 H0Z","#AA945B72");
        Fill("M0 133 L85 132 144 145 216 136 263 157 302 168 327 165 398 190 463 181 497 184 537 168 572 173 636 138 664 142 700 129 V215 H0Z","#CC654966");
        Fill("M0 136 Q90 128 176 168 T326 192 L424 207 Q503 190 536 195 T700 146 V214 H0Z","#423351");
        var lake=new LinearGradientBrush(Sky("#A3CFDA","#F3A383","#8A476C"),C("#413554"),90);
        dc.DrawRectangle(lake,null,new Rect(0,205,700,65));
        dc.PushOpacity(Math.Min(1,(1-p)*6));
        for(int i=0;i<92;i++){
            double y=R()*64, width=R()*46+2;
            dc.DrawRoundedRectangle(Solid("#68FFF4B8"),null,new Rect(xSun+(R()-.5)*(70+y)-width/2,206+y,width,R()*1.7+.4),1,1);
        }
        dc.Pop();
        Fill("M0 160 L75 176 132 174 219 208 310 222 0 253Z M700 175 L612 194 573 211 519 216 700 225Z","#2C2743");
        var pine=Geometry.Parse("M0 -100L-12 -56H-7L-19 -26H-12L-25 6H25L12 -26H19L7 -56H12Z");
        var shadow=Solid("#191B30");
        for(int i=0;i<165;i++){
            double x=R()*152,h=(1-x/162)*(9+R()*63);
            bool left=R()<.5;
            dc.PushTransform(new TranslateTransform(left?x:700-x,(left?212:229)+x*.22));
            dc.PushTransform(new ScaleTransform(h/100,h/100));
            dc.DrawGeometry(shadow,null,pine);
            dc.Pop();dc.Pop();
        }
        Fill("M0 209Q100 218 191 249T355 268Q505 273 554 254T700 223V270H0Z","#191B30");
        dc.DrawRectangle(new LinearGradientBrush(C("#BF101222"),C("#00131627"),0),null,new Rect(0,0,470,270));
        dc.Pop();dc.Pop();dc.Pop();
    }
}
