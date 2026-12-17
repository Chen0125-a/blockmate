using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Keep Button's command, dialog, accessibility and keyboard behaviour. Only the surface is drawn here.
internal sealed class StudioButton : Button
{
    bool hover, pressed;
    internal BrushTool? ToolGlyph;
    internal StudioButton(){DoubleBuffered=true;}

    protected override void OnMouseEnter(EventArgs e){hover=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hover=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){pressed=true;Invalidate();}}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)pressed=false;base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Space)pressed=true;base.OnKeyDown(e);Invalidate();}
    protected override void OnKeyUp(KeyEventArgs e){pressed=false;base.OnKeyUp(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){pressed=false;base.OnLostFocus(e);Invalidate();}

    internal static GraphicsPath Rounded(RectangleF rect,float radius){
        var path=new GraphicsPath();
        float d=Math.Min(radius*2,Math.Min(rect.Width,rect.Height));
        if(d<1){path.AddRectangle(rect);return path;}
        path.AddArc(rect.Left,rect.Top,d,d,180,90);path.AddArc(rect.Right-d,rect.Top,d,d,270,90);
        path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);path.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);
        path.CloseFigure();return path;
    }
    protected override void OnPaint(PaintEventArgs e){
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        if(Width<3||Height<3)return;
        Graphics g=e.Graphics;
        Color parent=Parent==null?Ink.Panel:Parent.BackColor;
        g.Clear(parent);
        bool dark=BackColor==Ink.Night || BackColor.GetBrightness()<.45f;
        Color fill=BackColor, text=ForeColor, edge=FlatAppearance.BorderColor;
        if(!Enabled){fill=Ink.Paper;text=Ink.Muted;edge=Ink.Line;}
        else if(pressed && Name!="BrushColor" && (hover||!Capture))fill=dark?Color.FromArgb(27,58,139):Ink.Selected;
        else if(hover && Name!="BrushColor")fill=dark?Color.FromArgb(52,99,212):Ink.Hover;
        float scale=g.DpiX/96f,stroke=Math.Max(1,scale*.75f);
        RectangleF rect=new RectangleF(stroke/2,stroke/2,Width-stroke-1,Height-stroke-1);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Rounded(rect,6*scale)){
            using(var brush=new SolidBrush(fill))g.FillPath(brush,path);
            if(FlatAppearance.BorderSize>0 && !edge.IsEmpty)
                using(var pen=new Pen(edge,stroke))g.DrawPath(pen,path);
        }
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
        Rectangle label=new Rectangle(Padding.Left,0,Math.Max(0,Width-Padding.Horizontal),Height);
        if(ToolGlyph.HasValue){
            int icon=(int)Math.Round(15*scale);
            int width=TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width;
            int spacing=icon+(int)Math.Round(5*scale);
            if(label.Width>=width+spacing+2){
                int start=(label.Width-width-spacing)/2;
                StudioArtwork.DrawTool(g,ToolGlyph.Value,text,new RectangleF(start,(Height-icon)/2,icon,icon));
                label.X+=spacing;label.Width-=spacing;
                flags|=TextFormatFlags.NoPadding;
            }
        }
        if(Image!=null){
            bool after=TextImageRelation==TextImageRelation.TextBeforeImage;
            int iconX=after?label.Right-Image.Width:label.Left;
            g.DrawImageUnscaled(Image,iconX,(Height-Image.Height)/2);
            int gap=Image.Width+(int)Math.Round(6*scale);
            if(!after)label.X+=gap;
            label.Width=Math.Max(0,label.Width-gap);
        }
        switch(TextAlign){
            case ContentAlignment.MiddleLeft:flags|=TextFormatFlags.Left;break;
            case ContentAlignment.MiddleRight:flags|=TextFormatFlags.Right;break;
            default:flags|=TextFormatFlags.HorizontalCenter;break;
        }
        if(!UseMnemonic)flags|=TextFormatFlags.NoPrefix;else if(!ShowKeyboardCues)flags|=TextFormatFlags.HidePrefix;
        TextRenderer.DrawText(g,Text,Font,label,text,flags);
        if(Focused && ShowFocusCues && Enabled){
            var ring=RectangleF.Inflate(rect,-2*scale,-2*scale);
            if(ring.Width>2&&ring.Height>2)using(var path=Rounded(ring,4*scale))using(var pen=new Pen(dark?Color.White:Ink.Muted,stroke))g.DrawPath(pen,path);
        }
    }
}

internal sealed class StudioMenuRenderer : ToolStripProfessionalRenderer
{
    sealed class MenuColors : ProfessionalColorTable
    {
        internal MenuColors(){UseSystemColors=false;}
        public override Color ToolStripDropDownBackground {get{return Ink.Panel;}}
        public override Color ImageMarginGradientBegin {get{return Ink.Panel;}}
        public override Color ImageMarginGradientMiddle {get{return Ink.Panel;}}
        public override Color ImageMarginGradientEnd {get{return Ink.Panel;}}
        public override Color MenuBorder {get{return Ink.Line;}}
        public override Color CheckBackground {get{return Ink.Selected;}}
        public override Color CheckSelectedBackground {get{return Ink.Selected;}}
        public override Color CheckPressedBackground {get{return Ink.Selected;}}
        public override Color SeparatorLight {get{return Ink.Panel;}}
        public override Color SeparatorDark {get{return Ink.Line;}}
    }
    internal StudioMenuRenderer():base(new MenuColors()){RoundedEdges=false;}
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
        e.Graphics.Clear(e.ToolStrip is ToolStripDropDown?Ink.Panel:Ink.Paper);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
        if(!e.Item.Enabled || (!e.Item.Selected && !e.Item.Pressed))return;
        float scale=e.Graphics.DpiX/96f;
        var rect=new RectangleF(2*scale,1*scale,e.Item.Width-4*scale,e.Item.Height-2*scale);
        if(rect.Width<1||rect.Height<1)return;
        var previous=e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var shape=StudioButton.Rounded(rect,4*scale))
        using(var fill=new SolidBrush(e.Item.Pressed?Ink.Selected:Ink.Hover))e.Graphics.FillPath(fill,shape);
        e.Graphics.SmoothingMode=previous;
    }
}
