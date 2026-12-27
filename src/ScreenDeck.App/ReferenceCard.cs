using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ScreenDeck.Core;

namespace ScreenDeck.App;

// This window only paints a reference pattern. It never changes the desktop.
internal sealed class ReferenceCard(DockProfile profile,uint screenWidth,uint screenHeight):FrameworkElement
{
    static SolidColorBrush ColorBrush(byte r,byte g,byte b)=>new(Color.FromRgb(r,g,b));
    static readonly Brush paper=ColorBrush(13,25,39),muted=ColorBrush(164,193,218),
        mint=ColorBrush(102,230,197),blue=ColorBrush(124,189,255),ink=ColorBrush(241,247,255);
    public void Update(DockProfile next,uint width,uint height)
    {
        if(profile==next && screenWidth==width && screenHeight==height)return;
        profile=next;
        screenWidth=width;
        screenHeight=height;
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){
        base.OnDpiChanged(oldDpi,newDpi);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var dpi=VisualTreeHelper.GetDpi(this);
        bool across=profile.Vertical;
        double w=ActualWidth,h=ActualHeight;
        if(w<50 || h<50)return;
        dc.DrawRectangle(paper,null,new Rect(0,0,w,h));
        void Label(string text,double x,double y,double size,Brush brush,bool center=true){
            var line=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),size,brush,dpi.PixelsPerDip);
            dc.DrawText(line,new Point(x-(center?line.Width/2:0),y));
        }
        double span=across?w:h,depth=across?h:w;
        Point At(double along,double cross)=>across?new(w/2+along,h/2+cross):new(w/2+cross,h/2+along);
        void Line(double a,double b,double c,double d,Brush brush,double thickness=1)=>
            dc.DrawLine(new Pen(brush,thickness),At(a,b),At(c,d));
        Label("ScreenDeck    /    接缝校准",22,15,16,ink,false);
        Label("拖动标题栏，让中线落在两屏交界处",22,44,13,muted,false);
        double unit=across?screenWidth/(profile.WidthMm*dpi.DpiScaleX):screenHeight/(profile.HeightMm*dpi.DpiScaleY);
        int length=new[]{100,50,20,10,5,1}.FirstOrDefault(n=>n*unit<span/2-100);
        if(length==0){Label("请放大窗口",w/2,h/2,16,ink);return;}
        double end=length*unit;
        for(int i=-3;i<=3;i++){
            double cross=i*21;
            Line(-span/2+(across?0:70),cross,span/2-(across?0:55),cross,i==0?mint:ColorBrush(49,72,94),i==0?2:1);
        }
        Line(0,-depth/2+74,0,depth/2-56,mint,1.5);
        foreach(int side in new[]{-1,1}){
            var brush=side<0?blue:mint;
            Line(0,-73,side*end,-73,brush,2);
            for(int i=0;i<=length;i++){
                double t=side*i*unit;
                if(i!=length && i%5!=0 && unit<2)continue;
                double tick=i==length || i%10==0?18:i%5==0?12:6;
                Line(t,-73,t,-73-tick,brush);
            }
            var a=At(side*end/2,-122);
            Label($"{length} mm",a.X,a.Y,15,brush);
            var c=At(side*(span/4),across?23:145);
            Label("Aa  0123   屏幕",c.X,c.Y,17,ink);
            c=At(side*(span/4),-33);
            dc.DrawEllipse(paper,new Pen(brush,2),c,18,18);
            Line(side*(span/4)-9,-33,side*(span/4)+9,-33,brush);
        }
        Label("刻度按主屏输入尺寸估算    ·    比较两侧标尺长度与参考线    ·    Esc 关闭",w/2,h-38,13,muted);
    }
}

public partial class MainWindow
{
    Window? rulerWindow;
    void OpenRuler(object sender,RoutedEventArgs e)
    {
        if(hostPanel==null || PendingDimensions())return;
        rulerWindow?.Close();
        var card=new ReferenceCard(draft,hostPanel.Width,hostPanel.Height);
        var window=new Window{
            Owner=this,Title="ScreenDeck · 接缝校准",Content=card,Background=Background,
            Width=draft.Vertical?920:620,Height=draft.Vertical?450:820,MinWidth=540,MinHeight=420,
            WindowStartupLocation=WindowStartupLocation.CenterOwner
        };
        window.KeyDown+=(_,args)=>{if(args.Key==Key.Escape)window.Close();};
        window.Closed+=(_,_)=>rulerWindow=null;
        rulerWindow=window;
        window.Show();
    }
}
