using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
    readonly Button first,back,next,last,open;
    internal string SelectedId;
    internal LibraryForm(LibraryStore library){
        SuspendLayout();store=library;Text="我的皮肤库";BackColor=Ink.Paper;Font=Ink.Font(9,false);AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Size=new Size(640,470);MinimumSize=new Size(470,330);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        var layout=StudioForm.Table(1,3);layout.Dock=DockStyle.Fill;layout.Padding=new Padding(18,8,18,10);layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));Controls.Add(layout);
        var top=StudioForm.Table(2,1);top.Dock=DockStyle.Fill;top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        var title=Ink.Label("我的皮肤库",16,true,Ink.Text);title.Dock=DockStyle.Fill;count.Dock=DockStyle.Fill;count.TextAlign=ContentAlignment.MiddleRight;top.Controls.Add(title,0,0);top.Controls.Add(count,1,0);layout.Controls.Add(top,0,0);
        images.ColorDepth=ColorDepth.Depth32Bit;images.ImageSize=new Size(64,80);var imageHandle=images.Handle;list.LargeImageList=images;list.Dock=DockStyle.Fill;list.View=View.LargeIcon;list.MultiSelect=false;list.HideSelection=false;list.BorderStyle=BorderStyle.FixedSingle;list.AccessibleName="已保存作品";
        list.DoubleClick+=delegate{AcceptSelection();};list.SelectedIndexChanged+=delegate{if(open!=null)open.Enabled=list.SelectedItems.Count==1;};layout.Controls.Add(list,0,1);
        var bottom=StudioForm.Table(6,1);bottom.Dock=DockStyle.Fill;for(int i=0;i<4;i++)bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        first=Ink.Button("首页",delegate{LoadPage(0);},false);back=Ink.Button("上一页",delegate{LoadPage(page-1);},false);next=Ink.Button("下一页",delegate{LoadPage(page+1);},false);last=Ink.Button("末页",delegate{LoadPage(pages-1);},false);open=Ink.Button("打开作品",AcceptSelection,true);
        first.Anchor=back.Anchor=next.Anchor=last.Anchor=open.Anchor=AnchorStyles.Left;choice.Dock=DockStyle.Fill;bottom.Controls.Add(first,0,0);bottom.Controls.Add(back,1,0);bottom.Controls.Add(next,2,0);bottom.Controls.Add(last,3,0);bottom.Controls.Add(choice,4,0);bottom.Controls.Add(open,5,0);layout.Controls.Add(bottom,0,2);AcceptButton=open;
        ResumeLayout(true);PerformAutoScale();LoadPage(0);
    }
    void AcceptSelection(){if(list.SelectedItems.Count==1 && list.SelectedItems[0].Tag!=null){SelectedId=(string)list.SelectedItems[0].Tag;DialogResult=DialogResult.OK;}}
    void LoadPage(int wanted){
        var data=StudioForm.AsMap(store.Call("list",SkinAtlas.Args("page",wanted)));page=Convert.ToInt32(data["page"]);pages=Convert.ToInt32(data["pages"]);
        list.BeginUpdate();try{
            list.Items.Clear();images.Images.Clear();
            foreach(var o in (IEnumerable)data["cards"]){
                var card=StudioForm.AsMap(o);string id=(string)card["id"],name=(string)card["name"];var item=new ListViewItem(name);
                if(!card.ContainsKey("damaged")){
                    using(var img=SkinAtlas.BitmapFrom(Convert.FromBase64String((string)card["thumbnail"]),48,60))
                    using(var tile=new Bitmap(64,80)){using(var g=Graphics.FromImage(tile)){g.Clear(Ink.Night);g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;g.DrawImage(img,new Rectangle(0,0,64,80));}images.Images.Add(id,tile);}
                    item.ImageKey=id;item.Tag=id;item.ToolTipText=name+" · 第 "+card["revision"]+" 版";
                }else item.ForeColor=Ink.Muted;
                list.Items.Add(item);
            }
        }finally{list.EndUpdate();}
        list.ShowItemToolTips=true;count.Text=data["total"]+" 件作品";choice.Text=pages==0?"保存作品后可在这里重新打开。":"  "+(page+1)+" / "+pages+" 页";
        first.Visible=last.Visible=pages>1;first.Enabled=back.Enabled=page>0;last.Enabled=next.Enabled=page+1<pages;open.Enabled=false;
    }
    protected override void Dispose(bool disposing){if(disposing)images.Dispose();base.Dispose(disposing);}
}

internal sealed class SettingsForm:Form
{
    readonly Label startState=Ink.Label("",9,false,Ink.Muted);
    readonly Button startButton;
    readonly string launcher;
    readonly LibraryStore store;
    readonly PreviewSurface model=new PreviewSurface{Dock=DockStyle.Fill,Interactive=false,Outer=false,Cursor=Cursors.Default,TabStop=false,AccessibleName="当前桌宠外观"};
    readonly Timer skinCheck=new Timer{Interval=1000};
    readonly byte[] defaultPixels;
    long fileTime=-1,fileLength=-2;
    bool busy,readable;
    internal SettingsForm(string folder,string root,Action studio){
        store=new LibraryStore(root);
        defaultPixels=SkinAtlas.Open(Path.Combine(folder,"assets","default.png")).Pixels;
        SuspendLayout();launcher=Path.Combine(folder,"Blockmate.exe");Text="设置 · Blockmate";Font=Ink.Font(9,false);AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;BackColor=Ink.Paper;ClientSize=new Size(530,424);
        var panel=StudioForm.Table(1,4);panel.Dock=DockStyle.Fill;panel.RowStyles.Add(new RowStyle(SizeType.Absolute,125));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,121));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,97));panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));Controls.Add(panel);
        var banner=StudioForm.Table(2,1);banner.Dock=DockStyle.Fill;banner.BackColor=Ink.Night;banner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));banner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,137));panel.Controls.Add(banner,0,0);
        var identity=StudioForm.Table(1,2);identity.Dock=DockStyle.Fill;identity.Padding=new Padding(26,20,0,13);identity.RowStyles.Add(new RowStyle(SizeType.Percent,60));identity.RowStyles.Add(new RowStyle(SizeType.Percent,40));
        var name=Ink.Label("Blockmate",23,true,Color.White);name.Dock=DockStyle.Fill;var sub=Ink.Label("桌面设置",10,false,Ink.Mint);sub.Dock=DockStyle.Fill;identity.Controls.Add(name,0,0);identity.Controls.Add(sub,0,1);banner.Controls.Add(identity,0,0);
        model.SetSkin(defaultPixels);RefreshWorn();banner.Controls.Add(model,1,0);
        skinCheck.Tick+=delegate{RefreshWorn();};
        VisibleChanged+=delegate{skinCheck.Enabled=Visible;};
        var enter=Ink.Button("打开工作室",studio,true);var note=Ink.Label("绘制皮肤、旋转试衣，或打开已保存的作品。",9,false,Ink.Muted);
        panel.Controls.Add(Row("皮肤工作室",note,enter),0,1);startButton=Ink.Button("正在读取",delegate{RefreshStart(readable);},false);
        panel.Controls.Add(Row("登录时启动",startState,startButton),0,2);
        var foot=Ink.Label("右键桌宠可控制行动，通知区域图标可打开软件设置。",9,false,Ink.Muted);foot.Dock=DockStyle.Fill;foot.Padding=new Padding(26,0,16,0);panel.Controls.Add(foot,0,3);
        Shown+=delegate{RefreshStart(false);};Activated+=delegate{if(Visible)RefreshStart(false);};ResumeLayout(true);PerformAutoScale();
    }
    void RefreshWorn(){
        try{
            var info=new FileInfo(store.SelectionPath);
            long length=info.Exists?info.Length:-1;
            long time=length<0?0:info.LastWriteTimeUtc.Ticks;
            if(length==fileLength&&time==fileTime)return;
            fileLength=length;fileTime=time;
            string profile,source;
            byte[] pixels=store.ReadWorn(out profile,out source);
            model.BodyProfile=profile;
            model.SetSkin(pixels??defaultPixels);
        }catch(IOException){fileLength=-2;}
        catch(UnauthorizedAccessException){fileLength=-2;}
        catch(Exception){
            // A rejected selection must leave the last valid look on screen, as in the pet.
        }
    }
    protected override void Dispose(bool disposing){if(disposing)skinCheck.Dispose();base.Dispose(disposing);}
    static TableLayoutPanel Row(string label,Label sub,Button button){
        var row=StudioForm.Table(2,1);row.Dock=DockStyle.Fill;row.BackColor=Ink.Panel;row.Margin=new Padding(13,12,13,0);row.Padding=new Padding(13,11,12,11);
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));var labels=StudioForm.Table(1,2);labels.Dock=DockStyle.Fill;
        labels.RowStyles.Add(new RowStyle(SizeType.Percent,54));labels.RowStyles.Add(new RowStyle(SizeType.Percent,46));var l=Ink.Label(label,13,true,Ink.Text);l.Dock=DockStyle.Fill;sub.Dock=DockStyle.Fill;labels.Controls.Add(l,0,0);labels.Controls.Add(sub,0,1);
        row.Controls.Add(labels,0,0);button.Anchor=AnchorStyles.Right;row.Controls.Add(button,1,0);return row;
    }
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
