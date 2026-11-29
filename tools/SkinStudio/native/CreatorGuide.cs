using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed class CreatorGuide:Form
{
    internal CreatorGuide(){
        SuspendLayout();
        Text="创作帮助 · Blockmate";Font=Ink.Font(10,false);BackColor=Ink.Panel;ForeColor=Ink.Text;
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(600,460);MinimumSize=new Size(330,290);
        var shell=StudioForm.Table(1,4);shell.Dock=DockStyle.Fill;
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(shell);
        var title=Ink.Label("从一张参考图开始",19,false,Ink.Text);title.AutoSize=true;title.Margin=new Padding(24,20,20,12);shell.Controls.Add(title,0,0);
        string guide=BlockSkin.Embedded("CreatorGuide"),sample=BlockSkin.Embedded("CreatorSample");
        var article=new RichTextBox{Dock=DockStyle.Fill,ReadOnly=true,BackColor=Ink.Panel,ForeColor=Ink.Text,Font=Font,BorderStyle=BorderStyle.None,
            Margin=new Padding(24,0,24,0),DetectUrls=false,AccessibleName="皮肤创作步骤"};
        using(var heading=Ink.Font(11,true))
        using(var detail=Ink.Font(10,false)){
            AddStep(article,"把图发给 AI","点「复制给 AI 的说明」。在能看图的 AI（例如豆包）中新建普通对话，附上角色图、粘贴说明，再一起发送。有正背面就一起给，只有一面也可以。",heading,detail);
            AddStep(article,"把作品带回来","下载 .blockskin，或豆包把它打包得到的 .zip，点顶栏「导入」。压缩包里有多件作品就先解压、选一件。收到文本，点下方「粘贴 AI 作品」再点「预览」。只有效果图时，请 AI 改发完整 JSON。",heading,detail);
            AddStep(article,"原图只露出一部分","四角齐全的面可以取样。只露半张头甲、一段袖口或一条侧边时，把全身图和局部图一起发给 AI，指出部位。AI 会按说明保留看得见的细节，再沿相邻面的材质补画遮挡处。",heading,detail);
            AddStep(article,"转身看侧面","在预览里拖动角色，先比较左右两侧和斜后方的花纹。点「展开接缝」能看到臂内侧、腿内侧和下巴，检查图案过转角时的高度。",heading,detail);
            AddStep(article,"有出入就改一轮","粘贴报错时，点「复制修正要求」发回原对话。外观有偏差就发试穿截图，具体指出哪一面、哪种颜色或形状要改。细纹挤成色团时可要求 128 × 128 精绘，并索要整份新版。",heading,detail);
            AddStep(article,"想保住原图的花纹","点「制作取样底稿」，选参考图和身体面，按左上、右上、右下、左下点四角。保存底稿，点「复制补面要求」。这条消息带有文件格式、保留清单和待补清单，开一个新 AI 对话也能用。",heading,detail);
            AddStep(article,"穿上、找回或分享","满意后点「保存新作品并穿上」。回到桌面看实际大小，作品可在「我的皮肤库」找回。「文件 → 导出作品备份」可把可编辑的 .skinstudio 分享给朋友。",heading,detail);
        }
        article.Select(0,0);
        shell.Controls.Add(article,0,1);
        var status=Ink.Label("",9,false,Ink.Muted);status.AutoSize=true;status.Margin=new Padding(24,2,16,2);status.AccessibleName="操作结果";shell.Controls.Add(status,0,2);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Margin=Padding.Empty,Padding=new Padding(18,8,12,8),BackColor=Ink.Paper};shell.Controls.Add(actions,0,3);
        var copy=Ink.Button("复制给 AI 的说明",delegate{
            try{Clipboard.SetText(guide);status.Text="已复制。请在 AI 的同一条消息中附上参考图并粘贴说明。";}
            catch(System.Runtime.InteropServices.ExternalException){status.Text="剪贴板暂时被占用，请重试。";}
        },true);actions.Controls.Add(copy);Shown+=delegate{copy.Focus();};
        actions.Controls.Add(Ink.Button("制作取样底稿…",delegate{using(var form=new ReferenceDraftForm())form.ShowDialog(this);},false));
        actions.Controls.Add(Ink.Button("保存示例",delegate{
            using(var save=new SaveFileDialog{FileName="海港信使.blockskin",Filter="Blockmate 分享作品|*.blockskin",DefaultExt="blockskin",AddExtension=true}){
                if(save.ShowDialog(this)!=DialogResult.OK)return;
                try{SkinAtlas.WriteFile(save.FileName,LibraryStore.Utf8.GetBytes(sample));status.Text="已保存可导入的示例。";}
                catch(Exception ex){MessageBox.Show(this,ex.Message,"保存示例");}
            }
        },false));
        actions.Controls.Add(Ink.Button("粘贴 AI 作品…",delegate{DialogResult=DialogResult.OK;},false));
        ResumeLayout(true);PerformAutoScale();FitScreen(this);
    }
    static void AddStep(RichTextBox article,string heading,string text,Font headingFont,Font textFont){
        article.SelectionFont=headingFont;article.SelectionColor=Ink.Text;article.AppendText(heading+"\n");
        article.SelectionFont=textFont;article.SelectionColor=Ink.Muted;article.AppendText(text+"\n\n");
    }
    internal static void FitScreen(Form form){
        form.Load+=delegate{var a=Screen.FromControl(form).WorkingArea;
            form.MinimumSize=new Size(Math.Min(a.Width,form.MinimumSize.Width),Math.Min(a.Height,form.MinimumSize.Height));
            form.Size=new Size(Math.Min(a.Width,form.Width),Math.Min(a.Height,form.Height));};
    }
}

internal sealed class PasteSkinDialog:Form
{
    internal SkinAtlas Work;internal bool ApplyNow;
    internal PasteSkinDialog(){
        SuspendLayout();
        Text="粘贴 AI 作品 · Blockmate";Font=Ink.Font(9,false);BackColor=Ink.Panel;
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(540,370);MinimumSize=new Size(320,240);
        var shell=StudioForm.Table(1,4);shell.Dock=DockStyle.Fill;Controls.Add(shell);
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var note=Ink.Label("粘贴作品 JSON",17,false,Ink.Text);note.AutoSize=true;note.Margin=new Padding(20,16,20,10);shell.Controls.Add(note,0,0);
        var frame=new Panel{Dock=DockStyle.Fill,Margin=new Padding(20,0,20,0),Padding=new Padding(9),BackColor=Ink.Paper};shell.Controls.Add(frame,0,1);
        var input=new TextBox{Dock=DockStyle.Fill,Multiline=true,ScrollBars=ScrollBars.Both,WordWrap=false,BackColor=Ink.Paper,ForeColor=Ink.Text,
            Font=new Font("Consolas",10),BorderStyle=BorderStyle.None,MaxLength=BlockSkin.MaxBytes,AcceptsReturn=true,AccessibleName="AI 作品 JSON"};frame.Controls.Add(input);
        const string hint="可粘贴完整 JSON，或包含一个 JSON 代码块的 AI 回复。";
        var status=Ink.Label(hint,9,false,Ink.Muted);status.AutoSize=true;status.Margin=new Padding(20,6,20,8);status.AccessibleName="作品校验结果";shell.Controls.Add(status,0,2);
        shell.Resize+=delegate{status.MaximumSize=new Size(Math.Max(150,shell.ClientSize.Width-status.Margin.Horizontal),0);};
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty,Padding=new Padding(14,8,12,8),BackColor=Ink.Paper};shell.Controls.Add(buttons,0,3);
        string error=null;
        var repair=Ink.Button("复制修正要求",delegate{
            try{Clipboard.SetText("Blockmate 提示："+error+"\r\n请修复这个问题，复查所有面的行数、每行格数与色号，保留原图的设计，返回一份完整的修订版 JSON。");status.Text="已复制。把修正要求发回原来的 AI 对话。";}
            catch(System.Runtime.InteropServices.ExternalException){status.Text="剪贴板暂时被占用。可以把上一条提示转述给 AI："+error;}
        },false);
        repair.Visible=false;
        input.TextChanged+=delegate{error=null;repair.Visible=false;status.ForeColor=Ink.Muted;status.Text=hint;};
        Action<bool> load=delegate(bool apply){
            try{Work=BlockSkin.ParseReply(input.Text);ApplyNow=apply;DialogResult=DialogResult.OK;}
            catch(Exception ex){error=ex.Message;status.ForeColor=Color.Firebrick;status.Text=error;repair.Visible=true;input.Focus();}
        };
        buttons.Controls.Add(Ink.Button("预览",delegate{load(false);},false));
        buttons.Controls.Add(Ink.Button("保存并穿上",delegate{load(true);},true));
        buttons.Controls.Add(repair);
        ResumeLayout(true);PerformAutoScale();CreatorGuide.FitScreen(this);
    }
}
