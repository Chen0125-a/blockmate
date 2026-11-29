using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class StudioForm:Form
{
    readonly LibraryStore store;
    readonly string template;
    readonly AtlasSurface canvas=new AtlasSurface();
    readonly StudioColorPicker palette=new StudioColorPicker();
    readonly FittingRoom fitting;
    readonly PreviewSurface preview;
    readonly Button historyBack,historyForward,wear,fine;
    readonly ComboBox part=Selector("BodyPart","身体部位"),side=Selector("FaceSide","朝向"),layer=Selector("SkinLayer","绘制层");
    readonly Label message=Ink.Label("",9,false,Ink.Muted),hover=Ink.Label("",9,false,Ink.Muted),surfaceName=Ink.Label("",9,false,Ink.Muted);
    readonly TextBox title=new TextBox();
    readonly Button[] brushes=new Button[5];
    readonly ToolTip tips=new ToolTip();
    ToolStripMenuItem undo,redo,grid;
    readonly List<SkinAtlas> earlierWorks=new List<SkinAtlas>(),laterWorks=new List<SkinAtlas>();
    SkinAtlas doc;bool replacing,selecting;
    internal bool Dirty{get{return doc!=null&&doc.Dirty;}}
    internal StudioForm(string root,string baseFile,Action settings){
        store=new LibraryStore(root);template=baseFile;Text="皮肤工作室 · Blockmate";
        SuspendLayout();Font=Ink.Font(9,false);BackColor=Ink.Paper;ForeColor=Ink.Text;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterScreen;
        Size=new Size(1160,710);MinimumSize=new Size(430,410);
        var layout=Table(1,4);layout.Dock=DockStyle.Fill;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,27));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,66));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,26));Controls.Add(layout);
        fitting=new FittingRoom(delegate{return canvas.ColorValue;},EditDetail,PixelsEdited,ChangeProfile);preview=fitting.Stage;
        var menu=new MenuStrip{Dock=DockStyle.Fill,BackColor=Ink.Paper,ForeColor=Ink.Muted,Font=Ink.Font(9,false),Padding=new Padding(12,1,6,1)};
        menu.Renderer=Ink.MenuRenderer();
        ToolStripMenuItem file=AddMenu(menu,"文件(&F)"),edit=AddMenu(menu,"编辑(&E)"),view=AddMenu(menu,"视图(&V)");
        Command(file,"从灰模新建",Keys.Control|Keys.N,NewWork);
        Command(file,"从基础皮肤新建",Keys.None,delegate{OpenNewDraft(BaseDocument,"已打开基础皮肤画稿。");});
        Command(file,"导入皮肤或作品…",Keys.Control|Keys.O,Import);
        Command(file,"导入并穿上…",Keys.None,delegate{ChooseWork(true);});
        Command(file,"制作取样底稿…",Keys.None,delegate{using(var form=new ReferenceDraftForm())form.ShowDialog(this);});
        Command(file,"我的皮肤库…",Keys.Control|Keys.L,Library);file.DropDownItems.Add(new ToolStripSeparator());
        Command(file,"保存到皮肤库",Keys.Control|Keys.S,delegate{Save(false);});Command(file,"另存为新作品…",Keys.Control|Keys.Shift|Keys.S,delegate{Save(true);});
        Command(file,"导出皮肤 JSON…",Keys.None,ExportJson);
        Command(file,"导出 PNG…",Keys.None,delegate{Export(false);});Command(file,"导出作品备份…",Keys.None,delegate{Export(true);});
        Command(file,"打开升级备份文件夹…",Keys.None,delegate{Run(delegate{
            string folder=ProfileBackup.Folder(root);
            if(Directory.Exists(folder))System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder){UseShellExecute=true});
            else MessageBox.Show(this,"有已保存作品时，升级会在这里留下皮肤库和当前穿戴的备份。","升级备份");
        });});
        file.DropDownItems.Add(new ToolStripSeparator());Command(file,"应用到桌宠",Keys.Control|Keys.Enter,Wear);Command(file,"恢复桌宠默认皮肤",Keys.None,Restore);
        Command(file,"软件设置…",Keys.None,settings);
        undo=Command(edit,"撤销",Keys.None,delegate{History(false);});redo=Command(edit,"重做",Keys.None,delegate{History(true);});undo.ShortcutKeyDisplayString="Ctrl+Z";redo.ShortcutKeyDisplayString="Ctrl+Y";
        var manual=AddMenu(menu,"创作手册");manual.Alignment=ToolStripItemAlignment.Right;
        manual.ShortcutKeys=Keys.F1;manual.ToolTipText="创作手册 · F1";manual.Click+=delegate{OpenGuide();};
        grid=Command(view,"显示像素网格",Keys.None,delegate{canvas.Grid=!canvas.Grid;grid.Checked=canvas.Grid;canvas.Invalidate();});grid.Checked=true;
        Command(view,"画布适应窗口",Keys.None,canvas.Fit).ShortcutKeyDisplayString="0";Command(view,"角色角度复位",Keys.None,preview.ResetView);
        var angles=new ToolStripMenuItem("角色方向");view.DropDownItems.Add(angles);
        Command(angles,"正面",Keys.None,delegate{preview.SetAngle(0);});Command(angles,"侧面",Keys.None,delegate{preview.SetAngle(Math.PI/2);});Command(angles,"背面",Keys.None,delegate{preview.SetAngle(Math.PI);});
        var outer=new ToolStripMenuItem("预览帽子与外衣"){CheckOnClick=true,Checked=true};view.DropDownItems.Add(outer);
        outer.CheckedChanged+=delegate{
            preview.SetOuter(outer.Checked);
            if(!outer.Checked&&layer.SelectedIndex!=(int)PaintLayer.Base)layer.SelectedIndex=(int)PaintLayer.Base;
            else if(outer.Checked&&layer.SelectedIndex==(int)PaintLayer.Base)layer.SelectedIndex=(int)PaintLayer.Appearance;
            fitting.InvalidateSelection();
        };
        MainMenuStrip=menu;layout.Controls.Add(menu,0,0);

        var top=Table(9,1);top.Dock=DockStyle.Fill;top.BackColor=Ink.Paper;top.Padding=new Padding(18,4,14,6);
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=2;i<9;i++)top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var brand=Ink.Label("皮肤工作室",17,false,Ink.Text);brand.AutoSize=true;brand.Margin=new Padding(0,0,20,0);brand.Anchor=AnchorStyles.Left;top.Controls.Add(brand,0,0);
        var namePanel=Table(1,2);namePanel.Dock=DockStyle.Fill;namePanel.Padding=new Padding(4,2,8,0);
        namePanel.RowStyles.Add(new RowStyle(SizeType.Percent,43));namePanel.RowStyles.Add(new RowStyle(SizeType.Percent,57));
        var nl=Ink.Label("作品名称",8,false,Ink.Muted);nl.Dock=DockStyle.Fill;title.Name="WorkTitle";title.AccessibleName="作品名称";title.MaxLength=60;
        title.Dock=DockStyle.Fill;title.BackColor=Ink.Paper;title.ForeColor=Ink.Text;title.BorderStyle=BorderStyle.None;title.Font=Ink.Font(10,false);
        title.Enter+=delegate{title.BackColor=Ink.Panel;};title.Leave+=delegate{title.BackColor=Ink.Paper;};
        title.SizeChanged+=delegate{if(title.IsHandleCreated&&!title.Focused){title.Select(0,0);title.ScrollToCaret();}};
        namePanel.Controls.Add(nl,0,0);namePanel.Controls.Add(title,0,1);top.Controls.Add(namePanel,1,0);
        var library=SmallButton("皮肤库",Library);var import=SmallButton("导入…",Import);
        var export=SmallButton("导出 JSON…",ExportJson);
        tips.SetToolTip(export,"导出正在预览的皮肤，可分享给朋友或交给 AI 修改");
        tips.SetToolTip(import,"打开 AI 生成的皮肤 JSON、皮肤 PNG 或作品备份 · Ctrl+O");
        historyBack=SmallButton("撤销",delegate{History(false);});historyForward=SmallButton("重做",delegate{History(true);});
        tips.SetToolTip(historyBack,"撤销上一步 · Ctrl+Z");tips.SetToolTip(historyForward,"重做 · Ctrl+Y / Ctrl+Shift+Z");
        var save=SmallButton("保存作品",delegate{Save(false);});wear=Ink.Button("保存新作品并穿上",SaveAndWear,true);wear.Padding=new Padding(7,3,7,3);
        var actions=new[]{library,import,export,historyBack,historyForward,save,wear};
        foreach(var secondary in new[]{library,import,export,historyBack,historyForward}){
            secondary.BackColor=Ink.Paper;secondary.FlatAppearance.BorderSize=0;
        }
        historyBack.Margin=new Padding(9,1,0,1);save.Margin=new Padding(9,1,2,1);
        for(int i=0;i<actions.Length;i++){actions[i].Anchor=AnchorStyles.Right;top.Controls.Add(actions[i],i+2,0);}
        layout.Controls.Add(top,0,1);
        var body=Table(3,1);body.Dock=DockStyle.Fill;body.BackColor=Ink.Line;body.Padding=new Padding(1);
        foreach(int n in new[]{41,32,27})body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,n));
        var drawing=Table(1,6);drawing.BackColor=Ink.Panel;drawing.Dock=DockStyle.Fill;drawing.Padding=new Padding(14,9,14,6);
        drawing.Margin=new Padding(0,0,1,0);body.Controls.Add(drawing,0,0);
        foreach(int h in new[]{40,36,34,32,0,27})drawing.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
        var bar=Table(5,1);bar.Dock=DockStyle.Fill;bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));for(int i=0;i<4;i++)bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var paint=Ink.Label("绘制",13,true,Ink.Text);paint.Dock=DockStyle.Fill;bar.Controls.Add(paint,0,0);
        var blank=SmallButton("从灰模新建",NewWork);blank.Name="NewGrayDraft";blank.Anchor=AnchorStyles.Right;
        tips.SetToolTip(blank,"从空白灰模开始画新皮肤 · Ctrl+N");bar.Controls.Add(blank,1,0);
        fine=SmallButton("精细绘制",StartFineCopy);fine.Name="FineDetail";fine.Anchor=AnchorStyles.Right;
        tips.SetToolTip(fine,"创建 128 × 128 副本，每个像素细分为四格，原作保留。");bar.Controls.Add(fine,2,0);
        bar.Controls.Add(ZoomButton("−",-1),3,0);bar.Controls.Add(ZoomButton("+",1),4,0);drawing.Controls.Add(bar,0,0);
        var picks=Table(3,1);picks.Dock=DockStyle.Fill;
        foreach(int n in new[]{34,31,35})picks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,n));
        part.Items.AddRange(SkinView.Parts);side.Items.AddRange(SkinView.Sides);layer.Items.AddRange(new[]{"可见外观","基础层","外层装饰"});
        tips.SetToolTip(layer,"可见外观跟随角色身上的颜色落笔；也可以单独编辑底色或透明外衣。");
        part.SelectedIndex=side.SelectedIndex=layer.SelectedIndex=0;
        int col=0;foreach(var c in new[]{part,side,layer}){c.Anchor=AnchorStyles.Left|AnchorStyles.Right;picks.Controls.Add(c,col++,0);
            c.SelectedIndexChanged+=delegate{if(!selecting){
                if(c==layer)outer.Checked=layer.SelectedIndex!=(int)PaintLayer.Base;
                if(c==side||c==part&&preview.PoseChanged)preview.FaceDirection(part.SelectedIndex,side.SelectedIndex);
                SelectFace(part.SelectedIndex,side.SelectedIndex,false);
            }};}
        drawing.Controls.Add(picks,0,1);
        string[] tools={"画笔","橡皮","填充","取色","平移"},helps={"B · 画一笔","E · 基础层恢复原色，外层擦成透明","F · 填充这个面中的相连同色","I · 从画面取色，右键也可取色","H · 拖动画布，中键也可平移"};
        var toolRow=Table(5,1);toolRow.Dock=DockStyle.Fill;toolRow.BackColor=Ink.Paper;toolRow.Padding=new Padding(2);drawing.Controls.Add(toolRow,0,2);
        for(int i=0;i<5;i++){int j=i;toolRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
            var b=SmallButton(tools[i],delegate{SelectTool((BrushTool)j);});b.AutoSize=false;b.Dock=DockStyle.Fill;b.Margin=new Padding(0,1,i<4?2:0,1);
            b.FlatAppearance.BorderSize=0;b.Padding=Padding.Empty;b.AccessibleName=tools[i];tips.SetToolTip(b,helps[i]);brushes[i]=b;toolRow.Controls.Add(b,i,0);}
        surfaceName.Dock=DockStyle.Fill;drawing.Controls.Add(surfaceName,0,3);
        canvas.Name="FaceCanvas";canvas.Dock=DockStyle.Fill;canvas.Margin=Padding.Empty;drawing.Controls.Add(canvas,0,4);
        hover.Dock=DockStyle.Fill;drawing.Controls.Add(hover,0,5);
        fitting.Margin=new Padding(0,0,1,0);palette.Margin=Padding.Empty;body.Controls.Add(fitting,1,0);body.Controls.Add(palette,2,0);
        layout.Controls.Add(body,0,2);message.Padding=new Padding(14,0,0,0);message.Dock=DockStyle.Fill;layout.Controls.Add(message,0,3);

        palette.Changed=delegate(Color c){canvas.ColorValue=c;};
        canvas.Changed=fitting.LivePaint;canvas.StrokeFinished=PixelsEdited;canvas.Hover=delegate(string s){hover.Text=s;};canvas.Pick=ColorChanged;
        title.TextChanged+=delegate{if(doc!=null&&!replacing){doc.Name=title.Text.Trim();doc.Dirty=true;UpdateState();}};
        KeyPreview=true;KeyDown+=KeyShortcut;SelectTool(BrushTool.Pencil);ColorChanged(palette.Selected);
        SkinAtlas active=CurrentWork();Use(active??SkinAtlas.NewGrayDraft());
        Say(active==null?"从灰模开始绘制，保存后可在皮肤库找到作品。":active.Id==null?"已打开当前穿戴的合成外观，可保存为新作品。":"已打开桌宠当前穿戴的库中原作。");
        var compactTabs=new TabControl{Dock=DockStyle.Fill,Visible=false,Name="CompactWorkspace",AccessibleName="创作面板",
            Padding=new Point(14,5),DrawMode=TabDrawMode.OwnerDrawFixed,Font=Ink.Font(9,false)};
        foreach(string panel in new[]{"绘制","三维预览","调色盘"})compactTabs.TabPages.Add(panel);
        compactTabs.DrawItem+=delegate(object sender,DrawItemEventArgs e){
            bool selected=e.Index==compactTabs.SelectedIndex;
            using(var fill=new SolidBrush(selected?Ink.Panel:Ink.Paper))e.Graphics.FillRectangle(fill,e.Bounds);
            TextRenderer.DrawText(e.Graphics,compactTabs.TabPages[e.Index].Text,e.Font,e.Bounds,selected?Ink.Text:Ink.Muted,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            if(selected){using(var pen=new Pen(Ink.Night,Math.Max(1,e.Graphics.DpiX/72f))){
                e.Graphics.DrawLine(pen,e.Bounds.Left+5,e.Bounds.Bottom-2,e.Bounds.Right-5,e.Bounds.Bottom-2);}}
            e.DrawFocusRectangle();
        };
        var workspace=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
        layout.Controls.Remove(body);workspace.Controls.Add(body);workspace.Controls.Add(compactTabs);layout.Controls.Add(workspace,0,2);
        bool compact=false;
        Action adapt=delegate{
            double scale=CreateScale();
            bool narrow=ClientSize.Width<890*scale;
            if(narrow!=compact){
                compact=narrow;workspace.SuspendLayout();
                Control[] panels={drawing,fitting,palette};
                for(int i=0;i<panels.Length;i++){
                    if(narrow)compactTabs.TabPages[i].Controls.Add(panels[i]);else body.Controls.Add(panels[i],i,0);
                }
                compactTabs.Visible=narrow;body.Visible=!narrow;
                workspace.ResumeLayout(true);
            }
            bool tiny=ClientSize.Width<670*scale;
            brand.Visible=!narrow;library.Visible=import.Visible=save.Visible=!tiny;
            export.Visible=!tiny;
            // The full command set is also available in File on narrow displays.
        };
        FormClosing+=ClosingStudio;ResumeLayout(true);PerformAutoScale();
        var area=Screen.FromControl(this).WorkingArea;MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width),Math.Min(MinimumSize.Height,area.Height));
        Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));ClientSizeChanged+=delegate{adapt();};Shown+=delegate{adapt();canvas.Focus();title.SelectionLength=0;};
    }
    double CreateScale(){using(var g=CreateGraphics())return g.DpiX/96.0;}
    static ComboBox Selector(string key,string name){return new ComboBox{ Name=key,AccessibleName=name,DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Ink.Paper,ForeColor=Ink.Text,Margin=new Padding(0,0,4,0),IntegralHeight=true};}
    internal static TableLayoutPanel Table(int cols,int rows){
        var t=new TableLayoutPanel{ColumnCount=cols,RowCount=rows,Padding=Padding.Empty,Margin=Padding.Empty};
        if(cols==1)t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));if(rows==1)t.RowStyles.Add(new RowStyle(SizeType.Percent,100));return t;
    }
    static Button SmallButton(string name,Action action){var b=Ink.Button(name,action,false);b.Padding=new Padding(5,2,5,2);b.Margin=new Padding(2,1,2,1);return b;}
    Button ZoomButton(string s,int step){var b=SmallButton(s,delegate{canvas.Zoom(step,new Point(canvas.Width/2,canvas.Height/2));});b.Anchor=AnchorStyles.Right;b.AccessibleName=step>0?"放大画布":"缩小画布";return b;}
    static ToolStripMenuItem AddMenu(MenuStrip menu,string name){var item=new ToolStripMenuItem(name);menu.Items.Add(item);return item;}
    static ToolStripMenuItem Command(ToolStripMenuItem m,string name,Keys keys,Action action){var item=new ToolStripMenuItem(name);if(keys!=Keys.None)item.ShortcutKeys=keys;item.Click+=delegate{action();};m.DropDownItems.Add(item);return item;}
    bool TextEntry{get{return title.Focused||palette.EditingValue;}}
    protected override bool ProcessCmdKey(ref Message m, Keys keys){
        if(!TextEntry&&(keys==(Keys.Control|Keys.Z)||keys==(Keys.Control|Keys.Y)||keys==(Keys.Control|Keys.Shift|Keys.Z))){
            if(doc!=null)History(keys!=(Keys.Control|Keys.Z));return true;}
        return base.ProcessCmdKey(ref m,keys);
    }
    void KeyShortcut(object sender,KeyEventArgs e){
        if(e.Modifiers!=Keys.None||TextEntry||part.Focused||side.Focused||layer.Focused)return;
        if(e.KeyCode==Keys.G){SelectTool(BrushTool.Fill);e.Handled=true;return;}
        if(e.KeyCode==Keys.D0){canvas.Fit();e.Handled=true;return;}
        Keys[] keys={Keys.B,Keys.E,Keys.F,Keys.I,Keys.H};int i=Array.IndexOf(keys,e.KeyCode);
        if(i>=0){SelectTool((BrushTool)i);e.Handled=true;}
    }
    void SelectTool(BrushTool tool){canvas.Tool=tool;canvas.Cursor=tool==BrushTool.Pan?Cursors.Hand:Cursors.Cross;
        for(int i=0;i<brushes.Length;i++){bool active=(int)tool==i;var b=brushes[i];b.BackColor=active?Ink.Stage:Ink.Paper;b.ForeColor=active?Ink.Text:Ink.Muted;}}
    void ColorChanged(Color c){palette.SetColor(c);}
    void PixelsEdited(){laterWorks.Clear();TrimHistory();palette.Remember();canvas.RefreshPixels();fitting.SelectPixels();UpdateState();}
    void EditDetail(int p){int face=SkinView.FaceIndex(p,doc.Size);if(face>=0)SelectFace(face/6,face%6,true);}
    void SelectFace(int bodyPart,int face,bool syncControls){
        if(bodyPart<0||face<0||doc==null)return;
        if(syncControls){selecting=true;part.SelectedIndex=bodyPart;side.SelectedIndex=face;selecting=false;}
        var target=(PaintLayer)layer.SelectedIndex;canvas.SetFace(bodyPart,face,target);
        surfaceName.Text=part.Text+" / "+side.Text+"   "+canvas.Crop.Width+" × "+canvas.Crop.Height+" 格";
        hover.Text=target==PaintLayer.Appearance?"画在角色当前可见的颜色上。":target==PaintLayer.Outer?"透明格可添加装饰。":"正在单独查看并编辑基础层。";
    }
    SkinAtlas BaseDocument(){var d=SkinAtlas.Open(template);d.Name="原创基础皮肤";return d;}
    SkinAtlas CurrentWork(){
        // Prefer an editable original, but an applied skin need not have a library entry.
        byte[] current=null;string bodyProfile=null;
        try{
            string preferred;
            current=store.ReadWorn(out bodyProfile,out preferred);
            if(current==null)return null;
            foreach(string id in store.WorkIds(preferred)){
                try{var entry=AsMap(store.Call("load",SkinAtlas.Args("id",id)));
                    if(entry.ContainsKey("recovered"))continue;var original=SkinAtlas.FromProject((Dictionary<string,object>)entry["project"]);
                    if(original.BodyProfile!=bodyProfile||!SkinView.Fitted(original.Pixels).SequenceEqual(current))continue;
                    original.Id=id;original.Revision=Convert.ToInt32(entry["revision"]);return original;
                }catch(Exception){continue;}
            }
        }catch(Exception){return null;}
        if(current==null)return null;
        // The host receives a baked base. Compositing its retained overlay again
        // would darken semi-transparent hats or clothing when the work is reopened.
        int size=SkinAtlas.SizeOf(current);
        for(int p=0;p<size*size;p++)if(!SkinView.IsBase(p,size))Array.Clear(current,p*4,4);
        return new SkinAtlas(current,current,"当前穿戴"){BodyProfile=bodyProfile};
    }
    void Use(SkinAtlas d){replacing=true;doc=d;title.Text=d.Name;replacing=false;canvas.Doc=d;canvas.RefreshPixels();fitting.Bind(d);SelectFace(part.SelectedIndex,side.SelectedIndex,false);UpdateState();}
    void UpdateState(){Text=(Dirty?"● ":"")+(String.IsNullOrWhiteSpace(doc.Name)?"未命名":doc.Name)+" · 皮肤工作室";historyBack.Enabled=undo.Enabled=doc.CanUndo||earlierWorks.Count>0;historyForward.Enabled=redo.Enabled=doc.CanRedo||laterWorks.Count>0;wear.Text=doc.Id!=null&&!Dirty?"穿上这件作品":"保存新作品并穿上";
        fine.Enabled=doc.Size==64;fine.Text=doc.Size==64?"精细绘制":"128 × 128";}
    void ChangeProfile(string profile){
        if(doc==null||doc.Editing||doc.BodyProfile==profile)return;
        doc.Begin();doc.BodyProfile=profile;doc.Finish();laterWorks.Clear();TrimHistory();
        fitting.InvalidateSelection();UpdateState();Say("已切换作品体型，可撤销。导出作品备份可保留体型。");
    }
    void Say(string s){message.Text=s;tips.SetToolTip(message,s);}
    bool LeaveDraft(){
        if(!Dirty)return true;
        var answer=MessageBox.Show(this,"保存对「"+doc.Name+"」的修改吗？","尚未保存",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
        return answer==DialogResult.No||(answer==DialogResult.Yes&&Save(false));
    }
    void ClosingStudio(object sender,FormClosingEventArgs e){if(!LeaveDraft())e.Cancel=true;}
    void Run(Action action){try{action();}catch(Exception ex){Say(ex.Message);MessageBox.Show(this,ex.Message,"皮肤工作室",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
    void NewWork(){OpenNewDraft(SkinAtlas.NewGrayDraft,"已新建灰模，保存后可在皮肤库找到作品。");}
    void OpenNewDraft(Func<SkinAtlas> create,string notice){Run(delegate{
        if(doc.Editing||!LeaveDraft())return;
        var fresh=create();
        earlierWorks.Clear();laterWorks.Clear();
        fitting.ResetPose();
        Use(fresh);
        part.SelectedIndex=0;side.SelectedIndex=0;layer.SelectedIndex=(int)PaintLayer.Appearance;
        SelectTool(BrushTool.Pencil);canvas.Fit();Say(notice);
    });}
    // Imports and fine copies each consume one of the same 64 undo steps as strokes.
    void TrimHistory(){
        int remaining=64-doc.UndoCount;
        for(int i=earlierWorks.Count-1;i>=0;i--){
            if(remaining==0){earlierWorks.RemoveRange(0,i+1);return;}
            var earlier=earlierWorks[i];earlier.TrimUndo(--remaining);remaining-=earlier.UndoCount;
        }
    }
    void BeginDerivedWork(SkinAtlas next){
        doc.DiscardRedo();earlierWorks.Add(doc);laterWorks.Clear();Use(next);TrimHistory();UpdateState();
    }
    void StartFineCopy(){Run(delegate{
        if(doc.Size!=64||doc.Editing)return;
        BeginDerivedWork(doc.FineCopy());canvas.Fit();Say("已生成 128 × 128 精绘副本，保存后可在皮肤库找回。");
    });}
    void History(bool forward){
        if(doc.Editing)return;
        if(!doc.History(forward)){
            var from=forward?laterWorks:earlierWorks;var to=forward?earlierWorks:laterWorks;
            if(from.Count==0)return;
            to.Add(doc);var next=from[from.Count-1];from.RemoveAt(from.Count-1);Use(next);
        }else{canvas.RefreshPixels();fitting.InvalidateSelection();}
        UpdateState();Say(forward?"已重做。":"已撤销。");
    }
    void Import(){ChooseWork(false);}
    void ChooseWork(bool apply){
        using(var dlg=new OpenFileDialog{
            Filter="支持的皮肤文件|*.json;*.png;*.skinstudio;*.blockskin;*.zip|AI 皮肤 (*.json)|*.json|皮肤图集 (*.png)|*.png|作品与压缩包|*.skinstudio;*.blockskin;*.zip",
            Title=apply?"选择作品，保存并穿上":"导入皮肤"}){
            if(dlg.ShowDialog(this)==DialogResult.OK)Run(delegate{Receive(SkinAtlas.Open(dlg.FileName),apply);});
        }
    }
    void OpenGuide(){Run(delegate{using(var guide=new CreatorGuide())guide.ShowDialog(this);});}
    void Receive(SkinAtlas next,bool apply){
        if(apply){
            var fitted=SkinView.Fitted(next.Pixels);
            for(int p=0;p<next.Size*next.Size;p++)if(SkinView.IsBase(p,next.Size)&&fitted[p*4+3]!=255)
                throw new InvalidDataException("基础面含透明像素。可先导入修补后再穿戴。");
        }
        if(!LeaveDraft())return;
        next.Dirty=true;BeginDerivedWork(next);
        if(!apply){Say("已导入，可继续绘制、撤销或穿到桌宠上。");return;}
        foreach(string id in store.WorkIds(null)){
            Dictionary<string,object> entry;
            try{entry=AsMap(store.Call("load",SkinAtlas.Args("id",id)));}
            catch(Exception e){if(e is IOException||e is FormatException||e is ArgumentException||e is InvalidDataException||e is InvalidOperationException)continue;throw;}
            if(entry.ContainsKey("recovered"))continue;
            var other=SkinAtlas.FromProject((Dictionary<string,object>)entry["project"]);
            if(other.Name!=next.Name||other.BodyProfile!=next.BodyProfile||!other.Pixels.SequenceEqual(next.Pixels)||!other.Original.SequenceEqual(next.Original))continue;
            next.Id=id;next.Revision=Convert.ToInt32(entry["revision"]);next.Dirty=false;UpdateState();break;
        }
        if(next.Id!=null||SaveWork(false,false))Wear();
    }
    bool Save(bool copy){return SaveWork(copy,true);}
    void SaveAndWear(){if(doc.Id!=null&&!Dirty||SaveWork(doc.Id!=null,false))Wear();}
    bool SaveWork(bool copy,bool askName){
        bool ok=false;Run(delegate{
            string name=doc.Name;if(copy){name=name.Substring(0,Math.Min(name.Length,57))+" 副本";if(askName){name=NameDialog.Ask(this,name);if(name==null)return;}}
            if(String.IsNullOrWhiteSpace(name))throw new InvalidDataException("先给作品起一个名字。");
            var project=doc.Project();project["name"]=name;
            string id=copy||doc.Id==null?Guid.NewGuid().ToString("D"):doc.Id;int rev=copy?0:doc.Revision;
            var thumbnail=SkinView.RenderProfile(SkinView.Fitted(doc.Pixels),48,60,.44,.12,1,null,null,doc.BodyProfile);
            var data=AsMap(store.Call("save",SkinAtlas.Args("project",project,"id",id,"revision",rev,"thumbnail",Convert.ToBase64String(thumbnail))));
            doc.Id=id;doc.Revision=Convert.ToInt32(data["revision"]);doc.Name=name;doc.Dirty=false;
            replacing=true;title.Text=name;replacing=false;UpdateState();Say("已保存到我的皮肤库 · 第 "+doc.Revision+" 版");ok=true;
        });return ok;
    }
    internal static Dictionary<string,object> AsMap(object o){var m=o as Dictionary<string,object>;return m??LibraryStore.Json.Deserialize<Dictionary<string,object>>(LibraryStore.Json.Serialize(o));}
    void Library(){Run(delegate{using(var lib=new LibraryForm(store))if(lib.ShowDialog(this)==DialogResult.OK){
        var entry=AsMap(store.Call("load",SkinAtlas.Args("id",lib.SelectedId)));
        var next=SkinAtlas.FromProject((Dictionary<string,object>)entry["project"]);bool recovered=entry.ContainsKey("recovered");
        if(!recovered){next.Id=lib.SelectedId;next.Revision=Convert.ToInt32(entry["revision"]);}else next.Dirty=true;
        if(!LeaveDraft())return;earlierWorks.Clear();laterWorks.Clear();Use(next);Say(recovered?"已从备份恢复，保存后将生成新作品。":"已打开库中作品 · 第 "+next.Revision+" 版");
    }});}
    string ExportName(){return String.Concat(doc.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c));}
    void ExportJson(){Run(delegate{
        using(var dialog=new SaveFileDialog{Title="导出皮肤 JSON",FileName=ExportName(),Filter="皮肤 JSON (*.json)|*.json",DefaultExt="json",AddExtension=true}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            BlockSkin.ExportJson(doc,dialog.FileName);Say("已导出 "+Path.GetFileName(dialog.FileName));
        }
    });}
    void Export(bool backup){Run(delegate{
        string safe=ExportName();
        using(var dlg=new SaveFileDialog{Title=(backup?"导出可继续编辑的作品备份":"导出 PNG 皮肤")+" · "+doc.Size+" × "+doc.Size,FileName=safe,Filter=backup?"工作室作品 (*.skinstudio)|*.skinstudio":"PNG 皮肤 (*.png)|*.png",DefaultExt=backup?"skinstudio":"png",AddExtension=true}){
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            if(backup){var p=doc.Project();SkinAtlas.FromProject(p);SkinAtlas.WriteFile(dlg.FileName,LibraryStore.Utf8.GetBytes(LibraryStore.Json.Serialize(p)));}
            else doc.Export(dlg.FileName);Say("已导出 "+Path.GetFileName(dlg.FileName));}
    });}
    void Wear(){Run(delegate{store.Call("apply",SkinAtlas.Args("pixels",Convert.ToBase64String(SkinView.Fitted(doc.Pixels)),"sourceWork",doc.Id,"bodyProfile",doc.BodyProfile));Say("桌宠已收到「"+doc.Name+"」的换肤设置。");});}
    void Restore(){Run(delegate{store.Call("restore",SkinAtlas.Args());Say("已恢复桌宠默认皮肤。");});}
    protected override void Dispose(bool disposing){if(disposing)tips.Dispose();base.Dispose(disposing);}
}

internal sealed class NameDialog:Form{
    readonly TextBox nameBox;
    internal NameDialog(string value){
        SuspendLayout();
        Text="另存为新作品";FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
        MinimizeBox=MaximizeBox=ShowInTaskbar=false;Font=Ink.Font(9,false);BackColor=Ink.Panel;ForeColor=Ink.Text;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(360,160);
        var content=StudioForm.Table(1,3);content.Dock=DockStyle.Fill;
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));content.RowStyles.Add(new RowStyle(SizeType.Percent,100));content.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(content);
        var label=Ink.Label("作品名称",13,false,Ink.Text);label.AutoSize=true;label.Margin=new Padding(20,18,20,6);content.Controls.Add(label,0,0);
        nameBox=new TextBox{MaxLength=60,Text=value.Substring(0,Math.Min(value.Length,60)),BorderStyle=BorderStyle.FixedSingle,
            Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right,Margin=new Padding(20,2,20,4),AccessibleName="作品名称",BackColor=Ink.Panel,ForeColor=Ink.Text};
        content.Controls.Add(nameBox,0,1);
        var actions=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=new Padding(12,6,14,6),BackColor=Ink.Paper};
        content.Controls.Add(actions,0,2);
        var save=Ink.Button("保存",delegate{DialogResult=DialogResult.OK;},true);
        var cancel=Ink.Button("取消",delegate{DialogResult=DialogResult.Cancel;},false);
        actions.Controls.Add(save);actions.Controls.Add(cancel);
        save.Enabled=!String.IsNullOrWhiteSpace(nameBox.Text);
        nameBox.TextChanged+=delegate{save.Enabled=!String.IsNullOrWhiteSpace(nameBox.Text);};
        AcceptButton=save;CancelButton=cancel;ResumeLayout(true);PerformAutoScale();CreatorGuide.FitScreen(this);
    }
    internal static string Ask(IWin32Window parent,string value){
        using(var f=new NameDialog(value)){
            return f.ShowDialog(parent)==DialogResult.OK?f.nameBox.Text.Trim():null;
        }
    }
}


