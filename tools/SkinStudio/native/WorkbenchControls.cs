using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static class Ink
{
    internal static readonly Color Paper=Color.FromArgb(244,247,251),Panel=Color.White,Text=Color.FromArgb(26,38,57),
        Muted=Color.FromArgb(80,98,121),Line=Color.FromArgb(214,223,235),Night=Color.FromArgb(42,84,188),
        Stage=Color.FromArgb(236,241,248),Selected=Color.FromArgb(221,233,255),Hover=Color.FromArgb(231,239,252);
    static Ink(){
        if(!SystemInformation.HighContrast)return;
        Paper=SystemColors.Control;Panel=Stage=SystemColors.Window;
        Text=Muted=SystemColors.WindowText;Line=SystemColors.WindowFrame;
        Night=SystemColors.Highlight;Selected=Hover=SystemColors.Control;
    }
    internal static ToolStripRenderer MenuRenderer(){
        return SystemInformation.HighContrast?(ToolStripRenderer)new ToolStripSystemRenderer():new StudioMenuRenderer();
    }
    internal static Font Font(float size,bool bold){return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular);}
    internal static Label Label(string text,float size,bool bold,Color color){
        return new Label{Text=text,Font=Font(size,bold),ForeColor=color,AutoSize=false,TextAlign=ContentAlignment.MiddleLeft,
            BackColor=Color.Transparent,AutoEllipsis=true,Margin=Padding.Empty};
    }
    internal static Button Button(string text,Action action,bool primary){
        var b=new StudioButton{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Height=32,FlatStyle=FlatStyle.Flat,
            Font=Font(9,primary),Padding=new Padding(9,3,9,3),Margin=new Padding(3),UseVisualStyleBackColor=false,
            Cursor=Cursors.Hand,ForeColor=primary?Color.White:Text,BackColor=primary?Night:Panel};
        b.FlatAppearance.BorderColor=primary?Night:Line;b.Click+=delegate{action();};return b;
    }
    internal static void TextAt(Graphics g,string text,Font font,Color color,Rectangle rect,ContentAlignment align){
        TextFormatFlags f=TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine;
        f|=align==ContentAlignment.MiddleCenter?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left;
        TextRenderer.DrawText(g,text,font,rect,color,f|TextFormatFlags.VerticalCenter);
    }
}

internal sealed class PreviewSurface:Control
{
    byte[] source,texture;Bitmap render;internal bool Outer=true;
    double yaw=.43,pitch=.15,zoom=1;Point last,start;bool drag,turning;
    readonly PreviewPose pose=new PreviewPose();
    int posedPart=-1;
    double startAngle;
    internal bool Posing {get;private set;}
    internal bool PoseChanged {get{return !pose.IsNeutral;}}
    internal Action<int> Picked;
    internal string BodyProfile;
    short[] hits;
    double[] depth;
    byte[] frame;
    bool dirty=true;
    int indicated=-1;
    internal void ShowPixel(int pixel){
        if(indicated==pixel)return;
        indicated=pixel;
        Invalidate();
    }

    // Highlight only visible fragments. A raised arm may cover the chosen texel.
    void DrawLocator(Graphics g){
        if(indicated<0 || hits==null)return;
        float sx=renderArea.Width/(float)render.Width,sy=renderArea.Height/(float)render.Height;
        short marker=(short)(indicated+1);
        int first=Array.IndexOf(hits,marker);
        if(first<0)return;
        using(var shade=new SolidBrush(Color.FromArgb(170,255,210,78))){
            for(int i=first;i<hits.Length;){
                int row=i/render.Width,end=(row+1)*render.Width;
                int start=i;
                while(i<end && hits[i]==marker)i++;
                g.FillRectangle(shade,renderArea.Left+start%render.Width*sx,renderArea.Top+row*sy,
                    (i-start)*sx,sy);
                i=Array.IndexOf(hits,marker,i);
                if(i<0)break;
            }
        }
    }
    Rectangle renderArea;
    internal bool Interactive=true;
    internal PreviewSurface(){DoubleBuffered=true;Cursor=Cursors.SizeWE;BackColor=Ink.Stage;AccessibleName="三维试衣，拖动旋转";TabStop=true;}
    internal void SetSkin(byte[] pixels){source=pixels;texture=Outer?SkinView.Fitted(pixels):pixels;ClearRender();}
    internal void SetOuter(bool enabled){Outer=enabled;if(source!=null)SetSkin(source);}
    internal void SetAngle(double y){yaw=y;pitch=0;ClearRender();}
    internal void FaceDirection(int part,int side){SkinView.FaceDirection(part,side,pose,out yaw,out pitch);ClearRender();}
    internal void ResetView(){yaw=.43;pitch=.15;zoom=1;ClearRender();}
    internal void SetPosing(bool on){
        if(Capture)Capture=false;
        Posing=on;Cursor=on?Cursors.SizeAll:Cursors.Hand;
        AccessibleDescription=on?"拖动手臂、腿或头调整姿势。点击选面，拖动身体或空白旋转整个角色。":"点击角色选择要画的面，拖动旋转，滚轮缩放。";
    }
    internal void SpreadSeams(){pose.Spread();ResetView();}
    internal void RestPose(){pose.Reset();ResetView();}
    void ClearRender(){dirty=true;Invalidate();}
    void Rasterize(int width,int height){
        if(render==null || render.Width!=width || render.Height!=height){
            if(render!=null)render.Dispose();
            render=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            frame=new byte[width*height*4];
            depth=new double[width*height];
            hits=null;
        }
        if(Picked!=null && hits==null)hits=new short[width*height];
        SkinView.RenderInto(texture,width,height,yaw,pitch,zoom,hits,pose,BodyProfile,frame,depth);
        SkinAtlas.WriteFrame(render,frame);
        dirty=false;
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);ClearRender();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;int w=Width,h=Height;if(w<1||h<1)return;
        StudioArtwork.PaintSky(g,ClientRectangle);
        if(texture==null)return;
        int rw=Math.Max(1,(int)(w*.91)),rh=Math.Max(1,(int)(h*.92));
        renderArea=new Rectangle((w-rw)/2,(h-rh)/2,rw,rh);
        if(pose.IsNeutral){
            float unit=(float)(zoom*Math.Min(rw/24.0,rh/36.0));
            float footY=h/2f+(float)(16*Math.Cos(pitch))*unit;
            using(var shadow=new SolidBrush(Color.FromArgb(24,40,45,51)))g.FillEllipse(shadow,w/2f-6.5f*unit,footY-.5f*unit,13*unit,1.3f*unit);
        }
        if(dirty){
            double ratio=Math.Min(1,(Picked==null?360.0:480.0)/Math.Max(rw,rh));
            Rasterize(Math.Max(1,(int)(rw*ratio)),Math.Max(1,(int)(rh*ratio)));
        }
        g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(render,renderArea);
        DrawLocator(g);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(!Interactive||e.Button!=MouseButtons.Left)return;
        Focus();drag=true;turning=false;Capture=true;last=start=e.Location;posedPart=-1;
        if(Posing&&source!=null){
            int face=SkinView.FaceIndex(Hit(e.Location),SkinAtlas.SizeOf(source));
            if(face>=0&&face/6!=1){posedPart=face/6;startAngle=pose.GetValue(posedPart);}
        }
    }
    protected override void OnMouseMove(MouseEventArgs e){if(drag){
        if(!turning&&Math.Abs(e.X-start.X)+Math.Abs(e.Y-start.Y)<Math.Max(4,SystemInformation.DragSize.Width/2))return;
        turning=true;
        if(posedPart>=0){
            double up=start.Y-e.Y;
            double outwards=(e.X-start.X)*(posedPart==2||posedPart==4?1:-1)*Math.Cos(yaw);
            // Drag up to lift, or toward the visible outside of either limb.
            // Use the same sensitivity at different DPI settings and window sizes.
            double distance=posedPart!=0&&Math.Abs(outwards)>Math.Abs(up)?outwards:up;
            double span=Math.Max(20,zoom*Math.Min(renderArea.Width/24.0,renderArea.Height/36.0)*10);
            pose.SetValue(posedPart,startAngle+distance/span*90);
        }else{
            yaw+=(e.X-last.X)*.012;
            pitch=Math.Max(-Math.PI/2,Math.Min(Math.PI/2,pitch+(e.Y-last.Y)*.012));
        }
        last=e.Location;ClearRender();}}
    internal int Hit(Point at){
        if(dirty)Update();
        if(dirty||hits==null||render==null||!renderArea.Contains(at))return -1;
        int x=(at.X-renderArea.X)*render.Width/renderArea.Width,y=(at.Y-renderArea.Y)*render.Height/renderArea.Height;
        return hits[x+y*render.Width]-1;
    }
    protected override void OnMouseUp(MouseEventArgs e){
        bool click=drag&&!turning&&e.Button==MouseButtons.Left;drag=false;Capture=false;
        if(click&&Picked!=null){int pixel=Hit(e.Location);if(pixel>=0)Picked(pixel);}
    }
    protected override void OnMouseWheel(MouseEventArgs e){if(Interactive){zoom=Math.Max(.65,Math.Min(2.0,zoom*Math.Pow(1.14,Math.Sign(e.Delta))));ClearRender();}}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)drag=false;base.OnMouseCaptureChanged(e);}
    protected override bool IsInputKey(Keys k){return k==Keys.Left||k==Keys.Right||k==Keys.Up||k==Keys.Down||base.IsInputKey(k);}
    protected override void OnKeyDown(KeyEventArgs e){if(Interactive){if(e.KeyCode==Keys.Left)yaw-=.2;if(e.KeyCode==Keys.Right)yaw+=.2;if(e.KeyCode==Keys.Up)pitch=Math.Max(-1.4,pitch-.15);if(e.KeyCode==Keys.Down)pitch=Math.Min(1.4,pitch+.15);ClearRender();}}
    protected override void Dispose(bool disposing){if(disposing&&render!=null)render.Dispose();base.Dispose(disposing);}
}

internal enum BrushTool { Pencil, Erase, Fill, Pick, Pan }
internal enum PaintLayer { Appearance, Base, Outer }
internal sealed class AtlasSurface:Control
{
    internal SkinAtlas Doc;
    internal BrushTool Tool;internal Color ColorValue=Color.FromArgb(21,134,113);
    internal bool Grid=true;
    internal Rectangle Crop { get; private set; }
    internal Action Changed,StrokeFinished;internal Action<Color> Pick;internal Action<string> Hover;
    int power;PointF pan;bool panning,painting;Point last,lastPaintPoint;int lastPixel=-1;Bitmap tile,atlas;
    PaintLayer layer=PaintLayer.Base;
    byte[] shown;
    int[] strokeTargets;
    int cursorPixel=-1;
    internal Action<int> Indicate;
    void IndicatePixel(int p){
        if(cursorPixel==p)return;
        cursorPixel=p;
        if(p>=0 && !SkinView.IsBase(p,Doc.Size)){
            int face=SkinView.FaceIndex(p,Doc.Size);
            p+=SkinView.FacePixel(face/6,face%6,false,Doc.Size)-SkinView.FacePixel(face/6,face%6,true,Doc.Size);
        }
        if(Indicate!=null)Indicate(p);
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e){
        IndicatePixel(-1);
        base.OnMouseLeave(e);
    }
    int Cell{get{return Math.Max(1,(int)Math.Round(Math.Max(1,Math.Min((Width-30)/Crop.Width,(Height-30)/Crop.Height))*Math.Pow(1.35,power)));}}
    Point Origin{get{return new Point((Width-Crop.Width*Cell)/2+(int)pan.X,(Height-Crop.Height*Cell)/2+(int)pan.Y);}}
    internal AtlasSurface(){
        Crop=SkinView.FaceBounds(SkinView.FacePixel(0,0,false));
        DoubleBuffered=true;TabStop=true;BackColor=Ink.Stage;Name="FaceCanvas";AccessibleName="头部正面基础层画布";
        tile=new Bitmap(16,16);using(var g=Graphics.FromImage(tile))using(var b=new SolidBrush(Ink.Line)){g.Clear(Ink.Panel);g.FillRectangle(b,0,0,8,8);g.FillRectangle(b,8,8,8,8);}
    }
    internal void SetFace(int part,int side,bool outer){SetFace(part,side,outer?PaintLayer.Outer:PaintLayer.Base);}
    internal void SetFace(int part,int side,PaintLayer target){
        int size=Doc==null?64:Doc.Size;
        Rectangle next=SkinView.FaceBounds(SkinView.FacePixel(part,side,target==PaintLayer.Outer,size),size);
        AccessibleName=SkinView.Parts[part]+SkinView.Sides[side]+
            (target==PaintLayer.Appearance?"可见外观":target==PaintLayer.Outer?"外层装饰":"基础层")+"画布";
        if(Crop==next&&layer==target)return;
        if(painting||panning)EndStroke();
        bool differentArea=Crop!=next;
        IndicatePixel(-1);
        layer=target;Crop=next;RefreshPixels();if(differentArea)Fit();
    }
    internal void RefreshPixels(){
        if(atlas!=null)atlas.Dispose();
        shown=Doc==null?null:layer==PaintLayer.Appearance?SkinView.Fitted(Doc.Pixels):Doc.Pixels;
        atlas=shown==null?null:SkinAtlas.BitmapFrom(shown,Doc.Size,Doc.Size);Invalidate();
    }
    internal void Fit(){IndicatePixel(-1);power=0;pan=PointF.Empty;Invalidate();}
    internal void Zoom(int step,Point p){
        IndicatePixel(-1);
        var o=Origin;double tx=(p.X-o.X)/(double)Cell,ty=(p.Y-o.Y)/(double)Cell;
        power=Math.Max(-4,Math.Min(9,power+step));var next=Origin;
        pan.X+=(float)(p.X-tx*Cell-next.X);pan.Y+=(float)(p.Y-ty*Cell-next.Y);
        Invalidate();
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;StudioArtwork.PaintGrid(g,ClientRectangle);if(atlas==null)return;var o=Origin;int w=Crop.Width*Cell,h=Crop.Height*Cell;
        using(var check=new TextureBrush(tile))g.FillRectangle(check,o.X,o.Y,w,h);
        g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(atlas,new Rectangle(o.X,o.Y,w,h),Crop,GraphicsUnit.Pixel);
        if(Grid && Cell>=4)using(var fine=new Pen(Color.FromArgb(35,Ink.Text)))using(var strong=new Pen(Color.FromArgb(85,Ink.Text))){
            for(int i=0;i<=Crop.Width;i++)g.DrawLine(i%8==0?strong:fine,o.X+i*Cell,o.Y,o.X+i*Cell,o.Y+h);
            for(int i=0;i<=Crop.Height;i++)g.DrawLine(i%8==0?strong:fine,o.X,o.Y+i*Cell,o.X+w,o.Y+i*Cell);
        }
        using(var border=new Pen(Focused?Ink.Night:Ink.Muted))g.DrawRectangle(border,o.X-1,o.Y-1,w+1,h+1);
        if(cursorPixel>=0 && Cell>=5 && !panning && Doc!=null){
            int index=LocalIndex(cursorPixel);
            var rect=new Rectangle(o.X+index%Crop.Width*Cell,o.Y+index/Crop.Width*Cell,Cell-1,Cell-1);
            g.DrawRectangle(Pens.Black,rect);
            rect.Inflate(-1,-1);
            g.DrawRectangle(Pens.White,rect);
        }
    }
    int Address(Point p){
        if(!ClientRectangle.Contains(p))return -1;
        var o=Origin;int x=p.X-o.X,y=p.Y-o.Y;
        if(x<0||y<0||x>=Cell*Crop.Width||y>=Cell*Crop.Height)return -1;
        int address=(Crop.Y+y/Cell)*Doc.Size+Crop.X+x/Cell;
        return SkinView.FaceBounds(address,Doc.Size)==Crop?address:-1;
    }
    int LocalIndex(int pixel){return (pixel/Doc.Size-Crop.Top)*Crop.Width+pixel%Doc.Size-Crop.Left;}
    int StrokeTarget(int pixel){return strokeTargets==null?pixel:strokeTargets[LocalIndex(pixel)];}
    void CaptureVisibleLayers(){
        // Keep each cell on its initial layer throughout a stroke. Revisiting an
        // erased jacket cell must not also erase the previously covered shirt.
        strokeTargets=new int[Crop.Width*Crop.Height];
        for(int y=0;y<Crop.Height;y++)for(int x=0;x<Crop.Width;x++){
            int basePixel=(Crop.Top+y)*Doc.Size+Crop.Left+x;
            strokeTargets[y*Crop.Width+x]=SkinView.VisibleLayerPixel(Doc.Pixels,basePixel,true);
        }
    }
    Color ShownAt(int p){int i=p*4;return Color.FromArgb(shown[i+3],shown[i],shown[i+1],shown[i+2]);}
    void Line(int a,int b){
        int w=Doc.Size,x=a%w,y=a/w,ex=b%w,ey=b/w,dx=Math.Abs(ex-x),dy=-Math.Abs(ey-y),sx=x<ex?1:-1,sy=y<ey?1:-1,err=dx+dy;
        while(true){Doc.Dot(StrokeTarget(y*w+x),Tool==BrushTool.Erase?(Color?)null:ColorValue);if(x==ex&&y==ey)break;int z=2*err;if(z>=dy){err+=dy;x+=sx;}if(z<=dx){err+=dx;y+=sy;}}
    }
    void FillAppearance(int seed){
        Color old=ShownAt(seed);if(old.ToArgb()==ColorValue.ToArgb())return;
        var visited=new bool[Crop.Width*Crop.Height];var pending=new Queue<int>();pending.Enqueue(seed);
        while(pending.Count>0){
            int p=pending.Dequeue(),idx=LocalIndex(p);
            if(visited[idx])continue;visited[idx]=true;
            if(ShownAt(p).ToArgb()!=old.ToArgb())continue;
            Doc.Dot(StrokeTarget(p),ColorValue);
            int x=p%Doc.Size,y=p/Doc.Size;
            if(x>Crop.Left)pending.Enqueue(p-1);if(x+1<Crop.Right)pending.Enqueue(p+1);
            if(y>Crop.Top)pending.Enqueue(p-Doc.Size);if(y+1<Crop.Bottom)pending.Enqueue(p+Doc.Size);
        }
    }
    void Sample(int p){
        if(p<0||p==lastPixel)return;
        if(Tool==BrushTool.Fill){
            if(layer==PaintLayer.Appearance)FillAppearance(p);else Doc.FillWithin(p,ColorValue,Crop);
        }else Line(lastPixel<0?p:lastPixel,p);
        lastPixel=p;RefreshPixels();if(Changed!=null)Changed();
    }
    void ContinueStroke(Point at){
        int p=Address(at);
        if(p>=0){lastPaintPoint=at;Sample(p);return;}
        // Finish at the border even when a fast cursor skips its final cell.
        // Further movement with the same press cannot start another segment.
        Rectangle visible=Rectangle.Intersect(ClientRectangle,new Rectangle(Origin,new Size(Cell*Crop.Width,Cell*Crop.Height)));
        if(visible.Contains(lastPaintPoint)){
            int dx=at.X-lastPaintPoint.X,dy=at.Y-lastPaintPoint.Y;
            double t=1;
            if(dx!=0)t=Math.Min(t,((dx>0?visible.Right-1:visible.Left)-lastPaintPoint.X)/(double)dx);
            if(dy!=0)t=Math.Min(t,((dy>0?visible.Bottom-1:visible.Top)-lastPaintPoint.Y)/(double)dy);
            Sample(Address(new Point(lastPaintPoint.X+(int)Math.Round(t*dx),lastPaintPoint.Y+(int)Math.Round(t*dy))));
        }
        EndStroke();
    }
    protected override void OnMouseWheel(MouseEventArgs e){if(!painting)Zoom(Math.Sign(e.Delta),e.Location);}
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);Focus();if(Doc==null)return;
        if(e.Button==MouseButtons.Middle||Tool==BrushTool.Pan&&e.Button==MouseButtons.Left){panning=true;Capture=true;last=e.Location;return;}
        int p=Address(e.Location);if(p<0)return;
        if(e.Button==MouseButtons.Right||Tool==BrushTool.Pick){if(Pick!=null&&shown!=null)Pick(ShownAt(p));return;}
        if(e.Button!=MouseButtons.Left)return;
        if(layer==PaintLayer.Appearance)CaptureVisibleLayers();
        painting=true;Capture=true;lastPixel=-1;lastPaintPoint=e.Location;Doc.Begin();Sample(p);if(Tool==BrushTool.Fill)EndStroke();
    }
    protected override void OnMouseMove(MouseEventArgs e){
        if(panning){IndicatePixel(-1);pan.X+=e.X-last.X;pan.Y+=e.Y-last.Y;last=e.Location;Invalidate();return;}
        int p=Doc==null?-1:Address(e.Location);
        IndicatePixel(p);
        if(Hover!=null){
            string where="左键绘制 · 右键取色 · 滚轮缩放";
            if(p>=0){
                int actual=layer==PaintLayer.Appearance?SkinView.VisibleLayerPixel(Doc.Pixels,p,true):p;
                where=SkinView.Region(actual,Doc.Size)+"    "+(1+p%Doc.Size-Crop.X)+", "+(1+p/Doc.Size-Crop.Y);
            }
            Hover(where);
        }
        if(painting)ContinueStroke(e.Location);
    }
    void EndStroke(){bool was=painting;painting=false;panning=false;strokeTargets=null;Capture=false;if(was&&Doc.Finish()&&StrokeFinished!=null)StrokeFinished();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(painting&&e.Button==MouseButtons.Left)ContinueStroke(e.Location);EndStroke();}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture&&(panning||painting))EndStroke();base.OnMouseCaptureChanged(e);}
    protected override void Dispose(bool disposing){if(disposing){if(atlas!=null)atlas.Dispose();if(tile!=null)tile.Dispose();}base.Dispose(disposing);}
}
