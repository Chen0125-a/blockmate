using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

internal sealed class StudioColorPicker : UserControl
{
    readonly SpectrumField plane=new SpectrumField(false), hueBar=new SpectrumField(true);
    readonly NumericUpDown[] channels=new NumericUpDown[3];
    readonly TextBox hex=new TextBox{MaxLength=7,Name="HexColor",AccessibleName="十六进制颜色",BorderStyle=BorderStyle.FixedSingle};
    readonly Panel sample=new Panel{BorderStyle=BorderStyle.FixedSingle,AccessibleName="当前画笔颜色"};
    readonly List<Color> recent=new List<Color>();
    readonly SwatchTable previous=new SwatchTable(new Color[0],12,"最近使用的颜色");
    readonly SwatchTable presets=new SwatchTable(PresetColors(),16,"常用色卡"){Name="ColorSwatches"};
    bool syncing;
    double hue,saturation,value;
    internal Action<Color> Changed;
    internal Action ReturnToCanvas;
    internal void FocusColor(){hex.Focus();hex.SelectAll();}
    internal Color Selected {get;private set;}
    internal bool IsValid {get;private set;}
    internal bool EditingValue {get { if(hex.Focused)return true;foreach(var ch in channels)if(ch.ContainsFocus)return true;return false;}}

    internal StudioColorPicker(){
        SuspendLayout();Dock=DockStyle.Fill;BackColor=Ink.Panel;ForeColor=Ink.Text;Font=Ink.Font(9,false);Name="ColorInspector";
        var layout=StudioForm.Table(1,9);layout.Dock=DockStyle.Fill;layout.Padding=new Padding(14,9,14,12);Controls.Add(layout);
        int[] regularRows={40,0,38,22,29,34,0,28,22};
        foreach(int h in regularRows)
            layout.RowStyles.Add(h>0?new RowStyle(SizeType.Absolute,h):new RowStyle(SizeType.Percent,layout.RowStyles.Count==1?64:36));
        var heading=StudioForm.Table(2,1);heading.Dock=DockStyle.Fill;heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var caption=Ink.Label("调色盘",13,true,Ink.Text);caption.Dock=DockStyle.Fill;heading.Controls.Add(caption,0,0);
        var accept=Ink.Button("回到绘制",delegate{if(ReturnToCanvas!=null)ReturnToCanvas();},false);
        accept.Name="BackToDrawing";
        accept.Padding=new Padding(5,0,5,0);
        accept.Anchor=AnchorStyles.Right;
        var headingAction=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty,Width=86};
        heading.ColumnStyles[1].SizeType=SizeType.Absolute;
        heading.ColumnStyles[1].Width=86;
        heading.Controls.Add(headingAction,1,0);
        headingAction.Controls.Add(accept);accept.Dock=DockStyle.Fill;
        sample.Size=new Size(28,17);
        sample.Anchor=AnchorStyles.Right;sample.Margin=Padding.Empty;
        headingAction.Controls.Add(sample);
        headingAction.Resize+=delegate{sample.Location=new Point(headingAction.Width-sample.Width,(headingAction.Height-sample.Height)/2);};
        ParentChanged+=delegate{
            bool inTab=Parent is TabPage;
            accept.Visible=inTab;sample.Visible=!inTab;
        };
        layout.Controls.Add(heading,0,0);
        var current=StudioForm.Table(2,1);current.Dock=DockStyle.Fill;
        current.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));current.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));current.Controls.Add(Caption("HEX"),0,0);
        hex.Anchor=AnchorStyles.Left|AnchorStyles.Right;hex.Margin=Padding.Empty;hex.BackColor=Ink.Panel;hex.Font=new Font("Consolas",10);
        current.Controls.Add(hex,1,0);layout.Controls.Add(current,0,2);
        var field=StudioForm.Table(2,1);field.Dock=DockStyle.Fill;field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));field.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,22));
        plane.Name="SaturationValue";hueBar.Name="Hue";plane.Dock=hueBar.Dock=DockStyle.Fill;plane.Margin=Padding.Empty;hueBar.Margin=new Padding(6,0,0,0);
        field.Controls.Add(plane,0,0);field.Controls.Add(hueBar,1,0);layout.Controls.Add(field,0,1);
        var numbers=StudioForm.Table(3,2);numbers.Dock=DockStyle.Fill;layout.Controls.Add(numbers,0,3);layout.SetRowSpan(numbers,2);
        numbers.RowStyles.Add(new RowStyle(SizeType.Percent,40));numbers.RowStyles.Add(new RowStyle(SizeType.Percent,60));
        string[] names={"红 R","绿 G","蓝 B"};
        for(int i=0;i<3;i++){
            numbers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));numbers.Controls.Add(Caption(names[i]),i,0);
            var ch=new NumericUpDown{Minimum=0,Maximum=255,AccessibleName=names[i],Anchor=AnchorStyles.Left|AnchorStyles.Right,Margin=new Padding(0,0,i==2?0:4,0),BorderStyle=BorderStyle.FixedSingle};
            channels[i]=ch;numbers.Controls.Add(ch,i,1);
            ch.ValueChanged+=delegate{if(!syncing)SetColor(Color.FromArgb((int)channels[0].Value,(int)channels[1].Value,(int)channels[2].Value));};
            ch.Leave+=delegate{Remember();};
        }
        layout.Controls.Add(Caption("常用色卡"),0,5);
        presets.Picked=delegate(Color c){SetColor(c);Remember();};layout.Controls.Add(presets,0,6);
        layout.Controls.Add(Caption("最近用色"),0,7);previous.Picked=SetColor;layout.Controls.Add(previous,0,8);
        hueBar.Picked=delegate(double x,double y){hue=y*360;Publish(false);};
        plane.Picked=delegate(double x,double y){saturation=x;value=1-y;Publish(false);};
        plane.MouseUp+=delegate{Remember();};hueBar.MouseUp+=delegate{Remember();};
        hex.TextChanged+=delegate{
            if(syncing)return;Color parsed;
            if(TryHex(hex.Text,out parsed))FromRgb(parsed,true);else{IsValid=false;hex.ForeColor=Color.Firebrick;}
        };
        hex.KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Enter){if(IsValid){Remember();Parent.Select();}e.SuppressKeyPress=true;}};
        hex.Leave+=delegate{if(!IsValid)SetColor(Selected);else Remember();};
        SetColor(Color.FromArgb(172,84,53));Remember();ResumeLayout();
        bool? compact=null;
        layout.SizeChanged+=delegate{
            if(!IsHandleCreated)return;
            float scale;using(var g=CreateGraphics())scale=g.DpiX/96f;
            bool shortWindow=layout.ClientSize.Height/scale<430;
            if(compact==shortWindow)return;compact=shortWindow;
            int[] sizes=shortWindow?new[]{28,0,29,17,23,21,0,19,17}:regularRows;
            layout.SuspendLayout();
            for(int i=0;i<sizes.Length;i++)if(sizes[i]>0)layout.RowStyles[i].Height=sizes[i]*scale;
            layout.RowStyles[1].Height=shortWindow?55:64;layout.RowStyles[6].Height=shortWindow?45:36;
            layout.ResumeLayout(true);
        };
    }
    internal void Remember(){
        Color color=Selected;recent.RemoveAll(delegate(Color c){return c.ToArgb()==color.ToArgb();});
        recent.Insert(0,color);if(recent.Count>12)recent.RemoveAt(12);
        previous.UpdateColors(recent.ToArray());
    }
    internal void SetColor(Color color){FromRgb(color,false);}
    static Label Caption(string text){var c=Ink.Label(text,9,false,Ink.Muted);c.Dock=DockStyle.Fill;return c;}
    internal static string Hex(Color c)
    {
        return String.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
    }

    internal static bool TryHex(string text, out Color color)
    {
        color = Color.Empty; string digits = text.Trim();
        if (digits.StartsWith("#")) digits = digits.Substring(1);
        if (digits.Length != 6) return false;
        int packed;
        if (!Int32.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out packed)) return false;
        color = Color.FromArgb((packed >> 16) & 255, (packed >> 8) & 255, packed & 255);
        return true;
    }

    internal static Color FromHsv(double h, double s, double v)
    {
        double sector = (h % 360) / 60.0, fraction = sector - Math.Floor(sector);
        double low = v * (1 - s), down = v * (1 - s * fraction), up = v * (1 - s * (1 - fraction));
        double r, g, b;
        switch ((int)sector) {
            case 0: r=v; g=up; b=low; break;
            case 1: r=down; g=v; b=low; break;
            case 2: r=low; g=v; b=up; break;
            case 3: r=low; g=down; b=v; break;
            case 4: r=up; g=low; b=v; break;
            default: r=v; g=low; b=down; break;
        }
        return Color.FromArgb((int)Math.Round(r*255), (int)Math.Round(g*255), (int)Math.Round(b*255));
    }

    internal static Color[] PresetColors()
    {
        var colors = new Color[96];
        Color[] skin = { Color.FromArgb(255,231,205), Color.FromArgb(241,199,158), Color.FromArgb(214,158,113),
            Color.FromArgb(167,109,74), Color.FromArgb(113,71,51), Color.FromArgb(64,43,37) };
        int[] gray = { 255, 225, 178, 119, 60, 0 };
        double[] sat = { .16, .34, .58, .79, .78, .68 }, light = { 1, 1, .97, .91, .64, .35 };
        for (int y = 0; y < 6; y++) {
            colors[y*16] = Color.FromArgb(gray[y], gray[y], gray[y]);
            colors[y*16+1] = skin[y];
            for (int x = 0; x < 14; x++) colors[y*16+x+2] = FromHsv(x*360.0/14, sat[y], light[y]);
        }
        return colors;
    }


    void FromRgb(Color c,bool keepText){
        int max=Math.Max(c.R,Math.Max(c.G,c.B)),min=Math.Min(c.R,Math.Min(c.G,c.B));
        if(max!=min)hue=c.GetHue();saturation=max==0?0:(max-min)/(double)max;value=max/255.0;Publish(keepText);
    }
    void Publish(bool keepText){
        Selected=FromHsv(hue,saturation,value);syncing=true;
        try{
            for(int i=0;i<3;i++)channels[i].Value=i==0?Selected.R:i==1?Selected.G:Selected.B;
            if(!keepText)hex.Text=Hex(Selected);hex.ForeColor=Ink.Text;IsValid=true;sample.BackColor=Selected;
            plane.Set(hue,saturation,value);hueBar.Set(hue,saturation,value);
            presets.SetActive(Selected);previous.SetActive(Selected);
        }finally{syncing=false;}
        if(Changed!=null)Changed(Selected);
    }
}
internal sealed class SpectrumField : Control
{
    readonly bool hueOnly;
    double hue, saturation, value;
    internal Action<double,double> Picked;
    internal SpectrumField(bool hueOnly)
    {
        this.hueOnly = hueOnly; DoubleBuffered = TabStop = true; Cursor = Cursors.Cross;
        AccessibleName = hueOnly ? "色相条" : "饱和度与明度";
        AccessibleDescription = hueOnly ? "上下方向键调整色相，按住 Shift 加快" : "左右方向键调整饱和度，上下调整明度，按住 Shift 加快";
        SetStyle(ControlStyles.ResizeRedraw, true);
    }
    internal void Set(double h, double s, double v) { hue = h; saturation = s; value = v; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle r = ClientRectangle;
        if (r.Width < 2 || r.Height < 2) return;
        if (hueOnly) {
            using (var gradient = new LinearGradientBrush(r, Color.Red, Color.Red, LinearGradientMode.Vertical)) {
                var rainbow = new ColorBlend(7);
                for (int i=0; i<7; i++) { rainbow.Positions[i]=i/6f; rainbow.Colors[i]=StudioColorPicker.FromHsv(i*60,1,1); }
                gradient.InterpolationColors = rainbow; e.Graphics.FillRectangle(gradient, r);
            }
            int y = (int)Math.Round((r.Height-1)*hue/360);
            e.Graphics.DrawLine(Pens.Black, 0,y-1,r.Width,y-1); e.Graphics.DrawLine(Pens.White,0,y,r.Width,y);
            e.Graphics.DrawLine(Pens.Black, 0,y+1,r.Width,y+1);
        } else {
            using (var tint = new LinearGradientBrush(r, Color.White, StudioColorPicker.FromHsv(hue,1,1), LinearGradientMode.Horizontal))
            using (var shade = new LinearGradientBrush(r, Color.FromArgb(0,Color.Black), Color.Black, LinearGradientMode.Vertical)) {
                e.Graphics.FillRectangle(tint,r); e.Graphics.FillRectangle(shade,r);
            }
            int x = (int)Math.Round((r.Width-1)*saturation), y = (int)Math.Round((r.Height-1)*(1-value));
            e.Graphics.DrawEllipse(Pens.Black,x-6,y-6,12,12);
            using (var ring = new Pen(Color.White,2)) e.Graphics.DrawEllipse(ring,x-4,y-4,8,8);
        }
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(r,-2,-2));
    }
    void At(Point p) { if(Picked!=null) Picked(Fraction(p.X,Width), Fraction(p.Y,Height)); }
    static double Fraction(int i,int length) { return Math.Max(0,Math.Min(1,i/(double)Math.Max(1,length-1))); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if(e.Button==MouseButtons.Left){ Focus(); Capture=true; At(e.Location); } }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if(Capture && e.Button==MouseButtons.Left) At(e.Location); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if(e.Button==MouseButtons.Left && Capture){ Capture=false; At(e.Location); } }
    protected override bool IsInputKey(Keys key) { return IsArrow(key) || base.IsInputKey(key); }
    internal static bool IsArrow(Keys key) { var k=key & Keys.KeyCode; return k==Keys.Up||k==Keys.Down||k==Keys.Left||k==Keys.Right; }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); if (!IsArrow(e.KeyCode) || Picked==null) return;
        int dx=e.KeyCode==Keys.Left?-1:e.KeyCode==Keys.Right?1:0, dy=e.KeyCode==Keys.Up?-1:e.KeyCode==Keys.Down?1:0;
        int step=e.Shift?10:1;
        if(hueOnly) Picked(0,Math.Max(0,Math.Min(360,hue+(dx+dy)*step))/360);
        else Picked(Math.Max(0,Math.Min(1,saturation+dx*step/100.0)), Math.Max(0,Math.Min(1,1-value+dy*step/100.0)));
        e.Handled=true;
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

internal sealed class SwatchTable : Control
{
    Color[] colors; readonly int columns; int rows;
    int index;Color activeColor;
    internal Action<Color> Picked;
    internal SwatchTable(Color[] colors,int columns,string label)
    {
        this.colors=colors; this.columns=columns; rows=(colors.Length+columns-1)/columns;
        Dock=DockStyle.Fill; Margin=Padding.Empty; TabStop=DoubleBuffered=true; Cursor=Cursors.Hand;
        AccessibleName=label; AccessibleDescription="方向键选色，Enter 或空格使用";
        SetStyle(ControlStyles.ResizeRedraw,true);
    }
    internal void UpdateColors(Color[] palette){colors=palette;rows=Math.Max(1,(colors.Length+columns-1)/columns);index=Math.Max(0,Math.Min(index,colors.Length-1));Invalidate();}
    internal void SetActive(Color color){if(activeColor!=color){activeColor=color;Invalidate();}}
    Rectangle Cell(int i)
    {
        int x=i%columns, y=i/columns;
        return Rectangle.FromLTRB(x*Width/columns, y*Height/rows,(x+1)*Width/columns,(y+1)*Height/rows);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        for(int i=0;i<colors.Length;i++) {
            Rectangle box=Cell(i); box.Inflate(-1,-1);
            if(box.Width<=1||box.Height<=1) continue;
            using(var brush=new SolidBrush(colors[i])) {
                if(box.Width<7||box.Height<7)e.Graphics.FillRectangle(brush,box);
                else using(var shape=StudioButton.Rounded(box,Math.Min(box.Width,box.Height)*.14f))e.Graphics.FillPath(brush,shape);
            }
            if(!activeColor.IsEmpty&&colors[i].ToArgb()==activeColor.ToArgb()&&box.Width>=7&&box.Height>=7){
                int diameter=Math.Max(3,Math.Min(8,Math.Min(box.Width,box.Height)/3));
                using(var dot=new SolidBrush(colors[i].GetBrightness()>.55?Color.Black:Color.White))
                    e.Graphics.FillEllipse(dot,box.X+(box.Width-diameter)/2,box.Y+(box.Height-diameter)/2,diameter,diameter);
            }
            if(Focused && i==index) {
                e.Graphics.DrawRectangle(Pens.Black,box.X,box.Y,box.Width-1,box.Height-1);
                box.Inflate(-1,-1); e.Graphics.DrawRectangle(Pens.White,box.X,box.Y,box.Width-1,box.Height-1);
            }
        }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); if(e.Button!=MouseButtons.Left || !ClientRectangle.Contains(e.Location))return;
        // Invert Cell's integer boundaries, including the first pixel of a swatch.
        int i=(((e.Y+1)*rows-1)/Height)*columns+((e.X+1)*columns-1)/Width;
        if(i>=colors.Length)return; Focus(); index=i; Invalidate(); if(Picked!=null) Picked(colors[i]);
    }
    protected override bool IsInputKey(Keys key) { return SpectrumField.IsArrow(key) || (key&Keys.KeyCode)==Keys.Enter || base.IsInputKey(key); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if(SpectrumField.IsArrow(e.KeyCode)) {
            int offset=e.KeyCode==Keys.Left?-1:e.KeyCode==Keys.Right?1:e.KeyCode==Keys.Up?-columns:columns;
            index=Math.Max(0,Math.Min(colors.Length-1,index+offset)); Invalidate(); e.Handled=true;
        } else if(e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter){ if(Picked!=null&&colors.Length>0) Picked(colors[index]); e.SuppressKeyPress=true; }
    }
    protected override void OnGotFocus(EventArgs e){ base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e){ base.OnLostFocus(e); Invalidate(); }
}


