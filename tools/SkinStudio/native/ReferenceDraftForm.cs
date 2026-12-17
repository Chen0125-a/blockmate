using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class ReferenceDraftForm:Form
{
    readonly ReferenceDraft draft=new ReferenceDraft();
    readonly ReferencePhoto photo=new ReferencePhoto();
    readonly Dictionary<int,PointF[]> photoSelections=new Dictionary<int,PointF[]>();
    readonly ComboBox part=new ComboBox(),side=new ComboBox();
    readonly Label hint=Ink.Label("",10,false,Ink.Text);
    readonly Label feedback=Ink.Label("",9,false,Ink.Muted);
    readonly Button undo,remove,save,copy;
    readonly PictureBox swatch=new PictureBox();
    bool unsaved;
    static readonly string[] Corners={"左上角","右上角","右下角","左下角"};

    internal ReferenceDraftForm(){
        Text="制作取样底稿 · Blockmate";Font=Ink.Font(10,false);ForeColor=Ink.Text;BackColor=Ink.Panel;ShowInTaskbar=false;
        StartPosition=FormStartPosition.CenterParent;MinimizeBox=false;AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(760,620);MinimumSize=new Size(355,400);
        var layout=StudioForm.Table(1,5);layout.Dock=DockStyle.Fill;Controls.Add(layout);
        foreach(var type in new[]{SizeType.AutoSize,SizeType.AutoSize,SizeType.Percent,SizeType.AutoSize,SizeType.AutoSize})
            layout.RowStyles.Add(new RowStyle(type,type==SizeType.Percent?100:0));
        var tools=Bar();layout.Controls.Add(tools,0,0);
        tools.Controls.Add(Ink.Button("选择参考图…",ChoosePhoto,false));
        foreach(var pair in new[]{part,side}){
            pair.DropDownStyle=ComboBoxStyle.DropDownList;pair.Width=86;pair.Margin=new Padding(6,6,2,4);tools.Controls.Add(pair);
        }
        part.AccessibleName="取样部位";side.AccessibleName="取样朝向";
        part.Items.AddRange(SkinView.Parts);side.Items.AddRange(SkinView.Sides);part.SelectedIndex=side.SelectedIndex=0;
        hint.AutoSize=true;hint.Margin=new Padding(18,7,12,7);layout.Controls.Add(hint,0,1);
        photo.Dock=DockStyle.Fill;photo.Margin=new Padding(14,0,14,0);layout.Controls.Add(photo,0,2);
        var detail=Bar();layout.Controls.Add(detail,0,3);
        swatch.Size=new Size(48,52);swatch.SizeMode=PictureBoxSizeMode.Zoom;swatch.AccessibleName="当前面取样结果";
        detail.Controls.Add(swatch);
        undo=Ink.Button("撤回上一点",delegate{photo.UndoPoint();UpdateSelection();},false);detail.Controls.Add(undo);
        remove=Ink.Button("移除当前面",delegate{draft.Remove(part.SelectedIndex,side.SelectedIndex);photoSelections.Remove(part.SelectedIndex*6+side.SelectedIndex);unsaved=true;photo.ClearPoints();feedback.Text="";UpdateSelection();},false);detail.Controls.Add(remove);
        feedback.AutoSize=true;feedback.Margin=new Padding(8,9,2,2);detail.Controls.Add(feedback);
        var actions=Bar();layout.Controls.Add(actions,0,4);
        save=Ink.Button("保存取样底稿…",delegate{SaveDraft();},true);actions.Controls.Add(save);
        copy=Ink.Button("复制补面要求",CopyRequest,false);actions.Controls.Add(copy);
        photo.Picked+=delegate{
            feedback.Text="";
            if(photo.Points.Count==4){
                try{
                    PointF[] corners=photo.Points.ToArray();
                    draft.Sample(photo.Source,part.SelectedIndex,side.SelectedIndex,corners);
                    photoSelections[part.SelectedIndex*6+side.SelectedIndex]=corners;
                    unsaved=true;feedback.Text="已记录，可继续选其他面。";
                }
                catch(ArgumentException ex){feedback.Text=ex.Message;}
                photo.ClearPoints();
            }
            UpdateSelection();
        };
        EventHandler select=delegate{photo.ClearPoints();feedback.Text="";UpdateSelection();};
        part.SelectedIndexChanged+=select;side.SelectedIndexChanged+=select;
        FormClosing+=delegate(object sender,FormClosingEventArgs e){
            if(!unsaved||draft.Count==0)return;
            var answer=MessageBox.Show(this,"保存已记录的 "+draft.Count+" 个面吗？","关闭取样底稿",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
            e.Cancel=answer==DialogResult.Cancel||(answer==DialogResult.Yes&&!SaveDraft());
        };
        layout.SizeChanged+=delegate{int w=Math.Max(180,layout.ClientSize.Width-52);hint.MaximumSize=new Size(w,0);feedback.MaximumSize=new Size(w,0);};
        UpdateSelection();CreatorGuide.FitScreen(this);
    }
    static FlowLayoutPanel Bar(){
        return new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Margin=Padding.Empty,Padding=new Padding(12,5,10,5),BackColor=Ink.Paper};
    }
    void UpdateSelection(){
        int p=part.SelectedIndex,s=side.SelectedIndex;var pixels=draft.Face(p,s);var size=ReferenceDraft.FaceSize(p,s);
        PointF[] marked;photoSelections.TryGetValue(p*6+s,out marked);
        photo.Marked=marked;photo.Invalidate();
        hint.Text=photo.Source==null?"选择参考图，再选要保留的身体部位和朝向。":
            SkinView.Parts[p]+" · "+SkinView.Sides[s]+"    "+(pixels!=null&&photo.Points.Count==0?"已取样，可另选部位或重新点选四角。":
            "点选"+Corners[photo.Points.Count]+"    （左上 → 右上 → 右下 → 左下）");
        undo.Enabled=photo.Points.Count>0;remove.Enabled=pixels!=null;save.Enabled=copy.Enabled=draft.Count>0&&photo.Points.Count==0;
        var old=swatch.Image;swatch.Image=null;if(old!=null)old.Dispose();
        if(pixels!=null){
            var bm=new Bitmap(size.Width,size.Height);
            for(int i=0;i<pixels.Length;i++)bm.SetPixel(i%size.Width,i/size.Width,pixels[i]);
            using(bm){
                var enlarged=new Bitmap(size.Width*3,size.Height*3);
                using(var g=Graphics.FromImage(enlarged)){g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(bm,new Rectangle(Point.Empty,enlarged.Size));}
                swatch.Image=enlarged;
            }
        }
        if(String.IsNullOrEmpty(feedback.Text))feedback.Text="已记录 "+draft.Count+" 个面";
    }
    void ChoosePhoto(){
        using(var dlg=new OpenFileDialog{Title="选择角色参考图",Filter="参考图片|*.png;*.jpg;*.jpeg"}){
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            try{LoadPhoto(dlg.FileName);}catch(Exception ex){feedback.Text="打开参考图失败。"+ex.Message;}
        }
    }
    internal void LoadPhoto(string path){
        using(var stream=File.OpenRead(path)){
            if(stream.Length>32*1024*1024)throw new InvalidDataException("请选择 32 MB 以内的 PNG 或 JPEG。");
            using(var image=Image.FromStream(stream,false,false)){
                Guid format=image.RawFormat.Guid;
                if((format!=ImageFormat.Png.Guid&&format!=ImageFormat.Jpeg.Guid)||(long)image.Width*image.Height>50000000L)
                    throw new InvalidDataException("请选择不超过 5000 万像素的 PNG 或 JPEG。");
                if(image.PropertyIdList.Contains(274)){
                    byte[] rotation=image.GetPropertyItem(274).Value;
                    var modes=new[]{RotateFlipType.RotateNoneFlipNone,RotateFlipType.RotateNoneFlipX,RotateFlipType.Rotate180FlipNone,RotateFlipType.Rotate180FlipX,RotateFlipType.Rotate90FlipX,RotateFlipType.Rotate90FlipNone,RotateFlipType.Rotate270FlipX,RotateFlipType.Rotate270FlipNone};
                    if(rotation.Length>0&&rotation[0]>=1&&rotation[0]<=8)image.RotateFlip(modes[rotation[0]-1]);
                }
                double scale=Math.Min(1,2048d/Math.Max(image.Width,image.Height));
                var normalized=new Bitmap(Math.Max(1,(int)Math.Round(scale*image.Width)),Math.Max(1,(int)Math.Round(scale*image.Height)));
                try{using(var g=Graphics.FromImage(normalized)){
                    g.Clear(Ink.Paper);g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(image,new Rectangle(Point.Empty,normalized.Size));
                }}catch{normalized.Dispose();throw;}
                photo.Replace(normalized);photoSelections.Clear();
            }
        }
        feedback.Text="";UpdateSelection();
    }
    bool SaveDraft(){
        using(var dlg=new SaveFileDialog{FileName="参考取样底稿",Filter="给 AI 的文本底稿|*.txt|可直接导入的 Blockmate 皮肤|*.blockskin",AddExtension=true,OverwritePrompt=true}){
            if(dlg.ShowDialog(this)!=DialogResult.OK)return false;
            try{WriteDraft(dlg.FileName);feedback.Text="已保存。把底稿和「补面要求」一起发给 AI。";return true;}
            catch(Exception ex){feedback.Text="保存失败。"+ex.Message;return false;}
        }
    }
    internal void WriteDraft(string path){
        string text=draft.Serialize();BlockSkin.Parse(text);SkinAtlas.WriteFile(path,LibraryStore.Utf8.GetBytes(text));unsaved=false;
    }
    void CopyRequest(){
        string request="本次请从随消息附上的 BlockSkin v1 底稿继续创作，保留原尺寸、体型和已有色号。"+
            "请逐字符保留以下基础面，外层也避开这些面。"+Environment.NewLine+draft.FaceNames()+
            Environment.NewLine+Environment.NewLine+"待补的基础面按角色部位列在下面。结合全身图和局部照片，先画看得见的部分，再推断遮住的部分。"+
            Environment.NewLine+draft.RemainingFaces()+Environment.NewLine+Environment.NewLine+
            "为成品命名，按下面的完整说明交付。"+Environment.NewLine+Environment.NewLine+BlockSkin.Embedded("CreatorGuide");
        try{Clipboard.SetText(request);feedback.Text="已复制完整说明和面清单。请与底稿、参考图一起发给 AI。";}
        catch(System.Runtime.InteropServices.ExternalException){feedback.Text="剪贴板暂时被占用，请重试。";}
    }
    protected override void Dispose(bool disposing){if(disposing&&swatch.Image!=null)swatch.Image.Dispose();base.Dispose(disposing);}
}

internal sealed class ReferencePhoto:Control
{
    internal Bitmap Source;
    internal readonly List<PointF> Points=new List<PointF>();
    internal PointF[] Marked;
    internal event Action Picked;
    internal ReferencePhoto(){DoubleBuffered=true;BackColor=Ink.Paper;AccessibleName="参考图四角选择";Cursor=Cursors.Cross;}
    internal void ClearPoints(){Points.Clear();Invalidate();}
    internal void UndoPoint(){if(Points.Count>0)Points.RemoveAt(Points.Count-1);Invalidate();}
    internal void Replace(Bitmap next){var old=Source;Source=next;if(old!=null)old.Dispose();ClearPoints();}
    internal RectangleF BoundsOfPhoto(){
        if(Source==null)return RectangleF.Empty;
        double scale=Math.Min((double)ClientSize.Width/Source.Width,(double)ClientSize.Height/Source.Height);
        float w=(float)(Source.Width*scale),h=(float)(Source.Height*scale);
        return new RectangleF((ClientSize.Width-w)/2,(ClientSize.Height-h)/2,w,h);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);var rect=BoundsOfPhoto();
        if(e.Button!=MouseButtons.Left||Source==null||!rect.Contains(e.Location))return;
        Points.Add(new PointF(Math.Min(Source.Width-1,(e.X-rect.Left)*Source.Width/rect.Width),Math.Min(Source.Height-1,(e.Y-rect.Top)*Source.Height/rect.Height)));
        if(Picked!=null)Picked();Invalidate();
    }
    protected override void OnResize(EventArgs e){base.OnResize(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(Source==null)return;
        var rect=BoundsOfPhoto();e.Graphics.DrawImage(Source,rect);
        bool complete=Points.Count==0&&Marked!=null;
        IEnumerable<PointF> selection=complete?(IEnumerable<PointF>)Marked:Points;
        var points=selection.Select(p=>new PointF(rect.Left+p.X*rect.Width/Source.Width,rect.Top+p.Y*rect.Height/Source.Height)).ToArray();
        using(var outline=new Pen(Color.White,4))using(var pen=new Pen(Color.FromArgb(34,100,164),2)){
            if(complete){e.Graphics.DrawPolygon(outline,points);e.Graphics.DrawPolygon(pen,points);}
            else if(points.Length>1){e.Graphics.DrawLines(outline,points);e.Graphics.DrawLines(pen,points);}
            foreach(var p in points){e.Graphics.FillEllipse(Brushes.White,p.X-5,p.Y-5,10,10);e.Graphics.DrawEllipse(pen,p.X-5,p.Y-5,10,10);}
        }
    }
    protected override void Dispose(bool disposing){if(disposing&&Source!=null)Source.Dispose();base.Dispose(disposing);}
}
