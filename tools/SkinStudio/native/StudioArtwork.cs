using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Draw at the window's DPI. The pixel art stays aligned to integer device pixels.
internal static class StudioArtwork
{
    internal static void PaintSky(Graphics g, Rectangle area)
    {
        if(area.Width<=0 || area.Height<=0)return;
        if(SystemInformation.HighContrast){g.FillRectangle(SystemBrushes.Window,area);return;}
        using(var sky=new LinearGradientBrush(area,Color.FromArgb(205,226,250),
                  Color.FromArgb(242,248,255),LinearGradientMode.Vertical))
            g.FillRectangle(sky,area);
        int unit=Math.Max(2,Math.Min(area.Width,area.Height)/47);
        using(var cloud=new SolidBrush(Color.FromArgb(153,255,255,255))){
            Cloud(g,cloud,-unit,area.Height/4,unit);
            Cloud(g,cloud,area.Width-10*unit,area.Height/7,unit);
            Cloud(g,cloud,area.Width-7*unit,area.Height*3/5,unit/2);
        }
        using(var ridge=new SolidBrush(Color.FromArgb(37,132,171,217))){
            int floor=area.Height-3*unit;
            for(int i=0;i<area.Width;i+=4*unit){
                int steps=(i/(4*unit)*7+3)%5;
                int top=floor-steps*unit/2;
                g.FillRectangle(ridge,i,top,4*unit,area.Height-top);
            }
        }
    }

    static void Cloud(Graphics g,Brush color,int x,int y,int u)
    {
        g.FillRectangle(color,x+4*u,y,u*4,u);
        g.FillRectangle(color,x+2*u,y+u,u*8,u);
        g.FillRectangle(color,x,y+2*u,u*13,u);
    }

    internal static void PaintGrid(Graphics g,Rectangle area)
    {
        g.Clear(Ink.Stage);
        if(SystemInformation.HighContrast)return;
        int stride=Math.Max(12,(int)Math.Round(13*g.DpiX/96));
        using(var dot=new SolidBrush(Color.FromArgb(198,209,224))){
            for(int y=stride/2;y<area.Height;y+=stride)
            for(int x=stride/2;x<area.Width;x+=stride)
                g.FillRectangle(dot,x,y,1,1);
        }
    }

    internal static void DrawTool(Graphics g,BrushTool tool,Color color,RectangleF rect)
    {
        var save=g.Save();
        g.TranslateTransform(rect.Left,rect.Top);
        g.ScaleTransform(rect.Width/20,rect.Height/20);
        using(var p=new Pen(color,1.6f)){
            p.LineJoin=LineJoin.Round;
            p.StartCap=p.EndCap=LineCap.Round;
            switch(tool){
                case BrushTool.Pencil:
                    g.DrawPolygon(p,new[]{new Point(2,18),new Point(3,13),new Point(14,2),new Point(18,6),new Point(7,17)});
                    g.DrawLine(p,11,5,15,9); break;
                case BrushTool.Erase:
                    g.DrawPolygon(p,new[]{new Point(2,12),new Point(11,3),new Point(18,10),new Point(10,18),new Point(8,18)});
                    g.DrawLine(p,6,8,13,15);g.DrawLine(p,9,18,18,18);break;
                case BrushTool.Fill:
                    g.DrawPolygon(p,new[]{new Point(2,10),new Point(9,3),new Point(16,10),new Point(9,17)});
                    g.DrawLine(p,4,10,14,10);g.DrawLine(p,4,2,9,7);
                    g.DrawLine(p,17,14,17,17);break;
                case BrushTool.Pick:
                    g.DrawLine(p,10,4,16,10);g.DrawLine(p,13,7,17,3);
                    g.DrawLines(p,new[]{new Point(11,6),new Point(3,14),new Point(2,18),new Point(6,17),new Point(14,9)});break;
                case BrushTool.Pan:
                    for(int i=0;i<4;i++){
                        g.DrawLine(p,10,10,10,2);g.DrawLine(p,7,5,10,2);g.DrawLine(p,13,5,10,2);
                        g.TranslateTransform(10,10);g.RotateTransform(90);g.TranslateTransform(-10,-10);
                    }
                    break;
            }
        }
        g.Restore(save);
    }
}

internal sealed class StudioBrand : Control
{
    internal StudioBrand(){
        AccessibleName=Text="皮肤工作室";
        Font=Ink.Font(14,true);
        Size=new Size(154,38);
        ForeColor=Ink.Text;
        DoubleBuffered=true;
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        int s=Math.Max(1,(int)Math.Round(3*g.DpiX/96));
        int y=(Height-8*s)/2;
        using(var top=new SolidBrush(Color.FromArgb(255,192,118)))
        using(var side=new SolidBrush(Color.FromArgb(193,85,52)))
        using(var face=new SolidBrush(Color.FromArgb(242,137,78))){
            g.FillRectangle(top,0,y,9*s,8*s);
            g.FillRectangle(side,7*s,y+s,2*s,7*s);
            g.FillRectangle(face,0,y+s,7*s,7*s);
            g.FillRectangle(Brushes.White,s,y+3*s,5*s,4*s);
            g.FillRectangle(Brushes.MidnightBlue,s,y+4*s,s,2*s);
            g.FillRectangle(Brushes.MidnightBlue,5*s,y+4*s,s,2*s);
            g.FillRectangle(Brushes.Coral,3*s,y+5*s,s,s);
        }
        Ink.TextAt(g,Text,Font,ForeColor,new Rectangle(12*s,0,Math.Max(1,Width-12*s),Height),ContentAlignment.MiddleLeft);
    }
}
