using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class LibraryForm:Form
{
    int page,pages;
    readonly LibraryStore store;
    readonly ListView list=new ListView();
    readonly ImageList images=new ImageList();
    readonly Label count=Ink.Label("",9,false,Ink.Muted),choice=Ink.Label("",9,false,Ink.Muted);
    readonly Label empty=Ink.Label("还没有作品",12,false,Ink.Muted);
    readonly Button first,back,next,last,open;
    internal string SelectedId;
    internal LibraryForm(LibraryStore library):this(library,false){}
    internal LibraryForm(LibraryStore library,bool wearing){
        SuspendLayout();store=library;Text="我的皮肤库";BackColor=Ink.Panel;ForeColor=Ink.Text;Font=Ink.Font(9,false);
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Size=new Size(736,504);MinimumSize=new Size(456,320);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;ShowIcon=false;
        var layout=StudioForm.Table(1,4);layout.Dock=DockStyle.Fill;layout.Padding=new Padding(22,12,22,10);
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,58));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,1));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));Controls.Add(layout);
        var top=StudioForm.Table(2,1);top.Dock=DockStyle.Fill;top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var title=Ink.Label("我的皮肤库",18,false,Ink.Text);title.Dock=DockStyle.Fill;count.AutoSize=true;count.Anchor=AnchorStyles.Right;
        top.Controls.Add(title,0,0);top.Controls.Add(count,1,0);layout.Controls.Add(top,0,0);
        layout.Controls.Add(new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Ink.Line},0,1);
        var shelf=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0,12,0,8),BackColor=Ink.Panel};
        list.Dock=DockStyle.Fill;list.BackColor=Ink.Panel;list.ForeColor=Ink.Text;list.View=View.Tile;list.MultiSelect=false;list.HideSelection=false;
        list.BorderStyle=BorderStyle.None;list.AccessibleName="已保存作品";list.OwnerDraw=true;list.DrawItem+=DrawTile;
        list.Name="SavedWorks";list.ShowItemToolTips=true;list.DoubleClick+=delegate{AcceptSelection();};
        list.SelectedIndexChanged+=delegate{if(open!=null)open.Enabled=list.SelectedItems.Count==1&&list.SelectedItems[0].Tag!=null;};
        shelf.Controls.Add(list);empty.Dock=DockStyle.Fill;empty.TextAlign=ContentAlignment.MiddleCenter;shelf.Controls.Add(empty);layout.Controls.Add(shelf,0,2);
        var bottom=StudioForm.Table(6,1);bottom.Dock=DockStyle.Fill;
        for(int i=0;i<4;i++)bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        first=Ink.Button("首页",delegate{LoadPage(0);},false);back=Ink.Button("上一页",delegate{LoadPage(page-1);},false);
        next=Ink.Button("下一页",delegate{LoadPage(page+1);},false);last=Ink.Button("末页",delegate{LoadPage(pages-1);},false);open=Ink.Button(wearing?"穿到桌宠上":"打开作品",AcceptSelection,true);
        int iCol=0;foreach(Button b in new[]{first,back,next,last}){b.Anchor=AnchorStyles.Left;bottom.Controls.Add(b,iCol++,0);}
        choice.Dock=DockStyle.Fill;choice.Margin=new Padding(4,0,0,0);bottom.Controls.Add(choice,4,0);
        open.Anchor=AnchorStyles.Right;bottom.Controls.Add(open,5,0);layout.Controls.Add(bottom,0,3);AcceptButton=open;
        images.ColorDepth=ColorDepth.Depth32Bit;images.ImageSize=new Size(48,60);var handle=images.Handle;list.LargeImageList=images;
        ResumeLayout(true);PerformAutoScale();list.Resize+=delegate{SizeTiles();};SizeTiles();LoadPage(0);
    }
    void SizeTiles(){
        using(var g=list.CreateGraphics()){
            float scale=g.DpiX/96f;int available=list.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-4;
            if(available<100)return;
            int columns=Math.Max(1,available/(int)(184*scale));
            var size=new Size(Math.Max(1,available/columns-2),(int)Math.Round(81*scale));
            if(list.TileSize!=size)list.TileSize=size;
        }
    }
    void DrawTile(object sender,DrawListViewItemEventArgs e){
        float scale=e.Graphics.DpiX/96f;int pad=(int)Math.Round(8*scale);
        var slot=Rectangle.Inflate(e.Bounds,-2,-2);
        bool selected=e.Item.Selected;
        using(var shape=StudioButton.Rounded(slot,8*scale))
        using(var brush=new SolidBrush(selected?Ink.Selected:Ink.Panel))
        using(var pen=new Pen(selected?Ink.Night:Ink.Line,selected?2:1)){
            e.Graphics.FillPath(brush,shape);
            e.Graphics.DrawPath(pen,shape);
        }
        int h=Math.Min(slot.Height-2*pad,(int)Math.Round(60*scale)),w=4*h/5;
        var thumb=new Rectangle(slot.Left+pad,slot.Top+(slot.Height-h)/2,w,h);
        var state=e.Graphics.Save();
        e.Graphics.TranslateTransform(thumb.Left,thumb.Top);
        StudioArtwork.PaintSky(e.Graphics,new Rectangle(Point.Empty,thumb.Size));
        e.Graphics.Restore(state);
        int index=images.Images.IndexOfKey(e.Item.ImageKey);
        if(index>=0){
            var previous=e.Graphics.InterpolationMode;var offset=e.Graphics.PixelOffsetMode;
            e.Graphics.InterpolationMode=InterpolationMode.NearestNeighbor;e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
            using(var bitmap=images.Images[index])e.Graphics.DrawImage(bitmap,thumb);
            e.Graphics.InterpolationMode=previous;e.Graphics.PixelOffsetMode=offset;
        }
        var text=new Rectangle(thumb.Right+pad,slot.Top+slot.Height/2-(int)(20*scale),Math.Max(1,slot.Right-thumb.Right-2*pad),(int)(21*scale));
        Ink.TextAt(e.Graphics,e.Item.Text,Font,e.Item.ForeColor,text,ContentAlignment.MiddleLeft);
        text.Y+=text.Height;
        if(e.Item.SubItems.Count>1)Ink.TextAt(e.Graphics,e.Item.SubItems[1].Text,Font,Ink.Muted,text,ContentAlignment.MiddleLeft);
        if(list.Focused&&e.Item.Focused)ControlPaint.DrawFocusRectangle(e.Graphics,slot);
    }
    void AcceptSelection(){if(list.SelectedItems.Count==1 && list.SelectedItems[0].Tag!=null){SelectedId=(string)list.SelectedItems[0].Tag;DialogResult=DialogResult.OK;}}
    void LoadPage(int wanted){
        var data=StudioForm.AsMap(store.Call("list",SkinAtlas.Args("page",wanted)));page=Convert.ToInt32(data["page"]);pages=Convert.ToInt32(data["pages"]);
        list.BeginUpdate();try{
            list.Items.Clear();images.Images.Clear();
            foreach(var o in (IEnumerable)data["cards"]){
                var card=StudioForm.AsMap(o);string id=(string)card["id"],name=(string)card["name"];var item=new ListViewItem(name);
                if(!card.ContainsKey("damaged")){
                    using(var img=SkinAtlas.BitmapFrom(Convert.FromBase64String((string)card["thumbnail"]),48,60))images.Images.Add(id,img);
                    item.ImageKey=id;item.Tag=id;item.ForeColor=Ink.Text;item.SubItems.Add("第 "+card["revision"]+" 版");item.ToolTipText=name+" · "+item.SubItems[1].Text;
                }else{item.ForeColor=Ink.Muted;item.SubItems.Add("无法打开");}
                list.Items.Add(item);
            }
        }finally{list.EndUpdate();}
        bool hasWorks=list.Items.Count>0;empty.Visible=!hasWorks;list.Visible=hasWorks;
        count.Text=data["total"]+" 件作品";choice.Text=pages>1?(page+1)+" / "+pages+" 页":pages==1?"最近保存优先":"在工作室保存的作品会出现在这里。";
        first.Visible=last.Visible=back.Visible=next.Visible=pages>1;first.Enabled=back.Enabled=page>0;last.Enabled=next.Enabled=page+1<pages;open.Enabled=false;
    }
    protected override void Dispose(bool disposing){if(disposing)images.Dispose();base.Dispose(disposing);}
}

internal sealed class SettingsForm:Form
{
    readonly Label startState=Ink.Label("",9,false,Ink.Muted);
    readonly Button startButton;
    readonly string launcher,profileRoot;
    readonly LibraryStore store;
    readonly PreviewSurface model=new PreviewSurface{Dock=DockStyle.Fill,Interactive=false,Outer=false,Cursor=Cursors.Default,TabStop=false,AccessibleName="当前桌宠外观"};
    readonly Timer skinCheck=new Timer{Interval=1000};
    readonly byte[] defaultPixels;
    readonly Panel rail=new Panel(),content=new Panel();
    readonly Panel appearance,general;
    readonly Label railTitle=Ink.Label("设置",16,true,Ink.Text),groupTitle=Ink.Label("Blockmate",10,true,Ink.Night);
    readonly Label skinName=Ink.Label("",13,true,Ink.Text),skinInfo=Ink.Label("",9,false,Ink.Muted);
    readonly Button styleNav,startNav;
    readonly Bitmap styleIcon,startIcon;
    long fileTime=-1,fileLength=-2;
    bool busy,readable,generalSelected;
    internal SettingsForm(string folder,string root,Action studio){
        profileRoot=root;store=new LibraryStore(root);defaultPixels=SkinAtlas.Open(Path.Combine(folder,"assets","default.png")).Pixels;
        SuspendLayout();launcher=Path.Combine(folder,"Blockmate.exe");Text="设置 · Blockmate";Font=Ink.Font(9,false);ForeColor=Ink.Text;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterScreen;
        BackColor=Ink.Paper;ClientSize=new Size(740,438);MinimumSize=new Size(406,364);
        rail.BackColor=Ink.Paper;content.BackColor=Ink.Panel;Controls.Add(rail);Controls.Add(content);
        groupTitle.Dock=railTitle.Dock=DockStyle.None;rail.Controls.Add(railTitle);rail.Controls.Add(groupTitle);
        float dpiScale;using(var g=CreateGraphics())dpiScale=g.DpiX/96f;
        styleIcon=NavIcon(true,dpiScale);startIcon=NavIcon(false,dpiScale);
        styleNav=Navigation("外观",styleIcon,delegate{SelectPage(false);});startNav=Navigation("常规",startIcon,delegate{SelectPage(true);});
        rail.Controls.Add(styleNav);rail.Controls.Add(startNav);
        appearance=Page("外观","直接换上已有作品，或去工作室设计新皮肤。","当前穿戴");
        var hero=StudioForm.Table(3,1);hero.Dock=DockStyle.Fill;
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,36));hero.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,64));
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        model.Margin=new Padding(0,14,16,14);model.SetSkin(defaultPixels);hero.Controls.Add(model,0,0);
        var details=StudioForm.Table(1,4);details.Dock=DockStyle.Fill;
        details.RowStyles.Add(new RowStyle(SizeType.Percent,50));details.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute,26));details.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        skinName.Dock=skinInfo.Dock=DockStyle.Fill;details.Controls.Add(skinName,0,1);details.Controls.Add(skinInfo,0,2);hero.Controls.Add(details,1,0);
        var wardrobe=Ink.Button("去换肤",ChooseOutfit,false);
        wardrobe.Name="ChooseOutfit";wardrobe.AccessibleName="从皮肤库换肤";
        wardrobe.Anchor=AnchorStyles.Right;hero.Controls.Add(wardrobe,2,0);
        var look=(TableLayoutPanel)appearance.Controls[0];look.Controls.Add(hero,0,4);
        var enter=Ink.Button("打开工作室",studio,true);
        look.Controls.Add(ActionRow("皮肤工作室",Ink.Label("新建、导入或编辑皮肤。",9,false,Ink.Muted),enter),0,6);
        general=Page("常规","管理 Blockmate 在这台电脑上的启动方式。","Windows 启动");
        var generalBody=(TableLayoutPanel)general.Controls[0];
        startButton=Ink.Button("正在读取",delegate{RefreshStart(readable);},false);
        generalBody.Controls.Add(ActionRow("登录时启动",startState,startButton),0,4);
        content.Controls.Add(appearance);content.Controls.Add(general);SelectPage(false);RefreshWorn();
        skinCheck.Tick+=delegate{RefreshWorn();};VisibleChanged+=delegate{WatchSelection();};
        SizeChanged+=delegate{WatchSelection();ArrangeShell();};
        Shown+=delegate{ArrangeShell();};Activated+=delegate{if(Visible&&generalSelected)RefreshStart(false);};
        ResumeLayout(true);PerformAutoScale();ArrangeShell();
    }
    void ChooseOutfit(){
        try{
            if(File.Exists(launcher))
                ProfileBackup.Prepare(profileRoot,new Version(FileVersionInfo.GetVersionInfo(launcher).FileVersion),false);
            using(var shelf=new LibraryForm(store,true)){
                if(shelf.ShowDialog(this)==DialogResult.OK)WearSaved(shelf.SelectedId);
            }
        }catch(Exception ex){
            MessageBox.Show(this,ex.Message,"未能更换皮肤",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    void WearSaved(string id){
        var work=store.OpenDraft(id);
        if(work.Dirty)throw new InvalidDataException("这件作品需从备份恢复。请在工作室打开并另存后再穿上。");
        store.Wear(work);
        fileLength=-2;
        RefreshWorn();
    }
    static Bitmap NavIcon(bool appearance,float scale){
        int size=(int)Math.Ceiling(18*scale);var icon=new Bitmap(size,size);
        using(var g=Graphics.FromImage(icon))using(var pen=new Pen(Ink.Text,1.35f)){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(size/20f,size/20f);pen.StartCap=pen.EndCap=LineCap.Round;
            if(appearance){
                g.DrawEllipse(pen,2.6f,2.6f,14.8f,14.8f);g.DrawArc(pen,5,6,10,8,0,180);
                g.DrawLine(pen,6.7f,7.1f,7.3f,7.1f);g.DrawLine(pen,12.7f,7.1f,13.3f,7.1f);
            }else{
                g.DrawLine(pen,2.8f,6,7,6);g.DrawEllipse(pen,7,3.9f,4.2f,4.2f);g.DrawLine(pen,11.2f,6,17.2f,6);
                g.DrawLine(pen,2.8f,14,11,14);g.DrawEllipse(pen,11,11.9f,4.2f,4.2f);g.DrawLine(pen,15.2f,14,17.2f,14);
            }
        }
        return icon;
    }
    static Button Navigation(string label,Image icon,Action action){
        var b=Ink.Button(label,action,false);b.AutoSize=false;b.FlatAppearance.BorderSize=0;
        b.TextImageRelation=TextImageRelation.ImageBeforeText;b.ImageAlign=ContentAlignment.MiddleLeft;b.TextAlign=ContentAlignment.MiddleLeft;
        b.Image=icon;b.Padding=new Padding(10,0,0,0);b.Margin=Padding.Empty;b.UseMnemonic=false;
        return b;
    }
    void ArrangeShell(){
        if(appearance==null||startNav==null)return;float d;using(var g=CreateGraphics())d=g.DpiX/96f;
        Func<int,int> u=delegate(int n){return (int)Math.Round(n*d);};
        int w=ClientSize.Width,h=ClientSize.Height;bool narrow=w<u(644);
        if(narrow){
            rail.SetBounds(0,0,w,u(58));content.SetBounds(0,rail.Bottom,w,Math.Max(1,h-rail.Height));
            railTitle.SetBounds(u(16),0,u(62),rail.Height);groupTitle.Visible=false;
            styleNav.SetBounds(u(86),u(10),u(88),u(37));startNav.SetBounds(u(178),u(10),u(88),u(37));
        }else{
            rail.SetBounds(0,0,u(158),h);content.SetBounds(rail.Right,0,w-rail.Width,h);
            railTitle.SetBounds(u(21),u(19),u(120),u(40));groupTitle.Visible=true;
            groupTitle.SetBounds(u(22),u(82),u(125),u(26));
            styleNav.SetBounds(u(10),u(112),rail.Width-2*u(10),u(37));startNav.SetBounds(styleNav.Left,styleNav.Bottom+u(3),styleNav.Width,styleNav.Height);
        }
        foreach(var page in new[]{appearance,general}){
            var frame=(TableLayoutPanel)page.Controls[0];
            var pad=new Padding(u(narrow?17:32),u(narrow?8:19),u(narrow?17:32),u(8));
            int[] rows={narrow?38:51,narrow?23:28,narrow?28:43,1,
                page==appearance?(narrow?97:147):83,page==appearance?1:0,page==appearance?(narrow?66:81):0};
            frame.SuspendLayout();frame.Padding=pad;
            int total=pad.Vertical;
            for(int i=0;i<rows.Length;i++){int height=u(rows[i]);frame.RowStyles[i].Height=height;total+=height;}
            frame.SetBounds(0,0,Math.Max(u(306),page.ClientSize.Width),total);
            frame.ResumeLayout(true);
        }
    }
    Panel Page(string title,string subtitle,string section){
        var page=new Panel{Dock=DockStyle.Fill,BackColor=Ink.Panel,AutoScroll=true,Margin=Padding.Empty};
        var frame=StudioForm.Table(1,7);frame.Height=374;frame.Padding=new Padding(32,19,32,8);
        foreach(int height in new[]{48,31,44,1,134,1,85})frame.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
        frame.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;page.Controls.Add(frame);
        var heading=Ink.Label(title,23,false,Ink.Text);heading.Dock=DockStyle.Fill;frame.Controls.Add(heading,0,0);
        var sub=Ink.Label(subtitle,10,false,Ink.Muted);sub.Dock=DockStyle.Fill;frame.Controls.Add(sub,0,1);
        var label=Ink.Label(section,10,true,Ink.Text);label.Dock=DockStyle.Fill;label.TextAlign=ContentAlignment.BottomLeft;label.Padding=new Padding(0,0,0,8);frame.Controls.Add(label,0,2);
        foreach(int row in new[]{3,5})frame.Controls.Add(new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Ink.Line},0,row);
        return page;
    }
    void SelectPage(bool useGeneral){
        generalSelected=useGeneral;appearance.Visible=!useGeneral;general.Visible=useGeneral;
        foreach(var b in new[]{styleNav,startNav}){
            bool selected=(b==startNav)==useGeneral;b.BackColor=selected?Ink.Selected:Ink.Paper;b.ForeColor=selected?Ink.Night:Ink.Text;b.FlatAppearance.MouseOverBackColor=Ink.Hover;
            b.AccessibleDescription=selected?"当前设置页":"打开设置页";
        }
        WatchSelection();ArrangeShell();
        if(useGeneral&&Visible)RefreshStart(false);
    }
    void WatchSelection(){skinCheck.Enabled=Visible&&!generalSelected&&WindowState!=FormWindowState.Minimized;if(skinCheck.Enabled)RefreshWorn();}
    static TableLayoutPanel ActionRow(string label,Label sub,Button button){
        var row=StudioForm.Table(2,1);row.Dock=DockStyle.Fill;
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var labels=StudioForm.Table(1,2);labels.Dock=DockStyle.Fill;labels.Padding=new Padding(0,9,5,8);
        labels.RowStyles.Add(new RowStyle(SizeType.Percent,49));labels.RowStyles.Add(new RowStyle(SizeType.Percent,51));var name=Ink.Label(label,11,true,Ink.Text);
        name.Dock=DockStyle.Fill;sub.Dock=DockStyle.Fill;labels.Controls.Add(name,0,0);labels.Controls.Add(sub,0,1);
        row.Controls.Add(labels,0,0);button.Anchor=AnchorStyles.Right;row.Controls.Add(button,1,0);return row;
    }
    string WornName(string source){
        if(!String.IsNullOrEmpty(source)){
            try{return (string)StudioForm.AsMap(store.Call("load",SkinAtlas.Args("id",source)))["name"];}
            catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}catch(InvalidDataException){}
        }
        return "自定义皮肤";
    }
    void RefreshWorn(){
        try{
            var info=new FileInfo(store.SelectionPath);long length=info.Exists?info.Length:-1;
            long time=length<0?0:info.LastWriteTimeUtc.Ticks;if(length==fileLength&&time==fileTime)return;
            fileLength=length;fileTime=time;
            string profile,source;byte[] pixels=store.ReadWorn(out profile,out source);
            model.BodyProfile=profile;model.SetSkin(pixels??defaultPixels);
            int size=SkinAtlas.SizeOf(pixels??defaultPixels);
            skinInfo.Text=(profile==null?"男性":"女性")+"  ·  "+size+" × "+size;
            skinName.Text=pixels==null?"默认皮肤":WornName(source);
        }catch(IOException){fileLength=-2;}catch(UnauthorizedAccessException){fileLength=-2;}
        catch(Exception){/* Keep the last valid skin when a selection is malformed. */}
    }
    protected override void Dispose(bool disposing){if(disposing){skinCheck.Dispose();styleIcon.Dispose();startIcon.Dispose();}base.Dispose(disposing);}

    int Launch(string arg){using(var process=Process.Start(new ProcessStartInfo(launcher,arg){WorkingDirectory=Path.GetDirectoryName(launcher),UseShellExecute=false,CreateNoWindow=true})){
        if(!process.WaitForExit(16000))throw new IOException("启动设置仍在处理中，请稍后再试。");return process.ExitCode;}}
    async void RefreshStart(bool toggle){
        if(busy)return;busy=true;startButton.Enabled=false;
        try{int s=await Task.Run(delegate{if(toggle&&Launch("--toggle-autostart")!=0)throw new IOException("修改失败。");return Launch("--status-autostart");});
            if(IsDisposed)return;
            if(s!=0&&s!=1&&s!=6)throw new IOException("暂时无法读取启动状态。");
            startState.Text=s==0?"已开启，登录此 Windows 账户时运行。":s==6?"已登记，当前由 Windows 启动应用管理。":"已关闭，需要时可手动打开桌宠。";
            readable=true;startButton.Text=s==0?"关闭自启":s==6?"系统设置":"开启自启";startButton.Enabled=true;
        }catch(Exception ex){readable=false;if(!IsDisposed){startState.Text=ex.Message;startButton.Text="重试";startButton.Enabled=File.Exists(launcher);}}
        finally{busy=false;}
    }
}
