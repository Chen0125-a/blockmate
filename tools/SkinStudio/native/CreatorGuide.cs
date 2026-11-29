using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed class CreatorGuide:Form
{
    internal CreatorGuide(){
        Text="创作帮助 · Blockmate";Font=Ink.Font(10,false);BackColor=Ink.Panel;ForeColor=Ink.Text;
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(600,430);MinimumSize=new Size(330,290);
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(14)};
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(shell);
        var title=Ink.Label("从一张参考图开始",16,true,Ink.Text);title.AutoSize=true;title.Padding=new Padding(0,0,0,9);shell.Controls.Add(title,0,0);
        string guide=BlockSkin.Embedded("CreatorGuide"),sample=BlockSkin.Embedded("CreatorSample");
        var article=new RichTextBox{Dock=DockStyle.Fill,ReadOnly=true,BackColor=Ink.Panel,ForeColor=Ink.Text,Font=Font,BorderStyle=BorderStyle.None,
            DetectUrls=false,Text="1　将参考图和创作说明发给你自己的 AI。\n\n2　让 AI 返回 .blockskin 文件或 JSON 文本。只有正面时，可以先请它展示补画侧背的依据。\n\n3　在工作室预览，看正面、侧面和背面。喜欢就保存并穿上；需要调整可直接绘制或把具体修改发回 AI。\n\n拿到现成的分享文件，可直接选「文件 → 导入并穿上」。\n分享自己的成品，可选「文件 → 导出作品备份」让对方保留画稿和体型。"};
        shell.Controls.Add(article,0,1);
        var status=Ink.Label("",9,false,Ink.Muted);status.AutoSize=true;status.AccessibleName="操作结果";shell.Controls.Add(status,0,2);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Margin=Padding.Empty};shell.Controls.Add(actions,0,3);
        actions.Controls.Add(Ink.Button("复制给 AI 的说明",delegate{
            try{Clipboard.SetText(guide+"\r\n\r\n## 可导入示例\r\n"+sample);status.Text="已复制说明和完整示例，可以发给你的 AI。";}
            catch(System.Runtime.InteropServices.ExternalException){status.Text="剪贴板暂时被占用，请重试。";}
        },true));
        actions.Controls.Add(Ink.Button("保存示例",delegate{
            using(var save=new SaveFileDialog{FileName="海港信使.blockskin",Filter="Blockmate 分享作品|*.blockskin",DefaultExt="blockskin",AddExtension=true}){
                if(save.ShowDialog(this)!=DialogResult.OK)return;
                try{SkinAtlas.WriteFile(save.FileName,LibraryStore.Utf8.GetBytes(sample));status.Text="已保存可导入的示例。";}
                catch(Exception ex){MessageBox.Show(this,ex.Message,"保存示例");}
            }
        },false));
        actions.Controls.Add(Ink.Button("粘贴 AI 作品…",delegate{DialogResult=DialogResult.OK;},false));
        FitScreen(this);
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
        Text="粘贴 AI 作品 · Blockmate";Font=Ink.Font(9,false);BackColor=Ink.Panel;
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(540,370);MinimumSize=new Size(320,240);
        var shell=StudioForm.Table(1,4);shell.Dock=DockStyle.Fill;shell.Padding=new Padding(14);Controls.Add(shell);
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var note=Ink.Label("粘贴 AI 返回的完整 .blockskin JSON 文本",11,true,Ink.Text);note.AutoSize=true;note.Margin=new Padding(0,0,0,8);shell.Controls.Add(note,0,0);
        var input=new TextBox{Dock=DockStyle.Fill,Multiline=true,ScrollBars=ScrollBars.Both,WordWrap=false,MaxLength=BlockSkin.MaxBytes,AcceptsReturn=true,AccessibleName="AI 作品 JSON"};shell.Controls.Add(input,0,1);
        var status=Ink.Label("",9,false,Ink.Muted);status.AutoSize=true;shell.Controls.Add(status,0,2);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};shell.Controls.Add(buttons,0,3);
        Action<bool> load=delegate(bool apply){
            string s=input.Text.Trim();
            if(s.StartsWith("```",StringComparison.Ordinal)&&s.EndsWith("```",StringComparison.Ordinal)){
                int start=s.IndexOf('\n');
                if(start>=0&&s.Length-start>=4)s=s.Substring(start+1,s.Length-start-4).Trim();
            }
            try{Work=BlockSkin.Parse(s);ApplyNow=apply;DialogResult=DialogResult.OK;}
            catch(Exception ex){status.MaximumSize=new Size(Math.Max(150,shell.ClientSize.Width-shell.Padding.Horizontal-8),0);status.Text=ex.Message;input.Focus();}
        };
        buttons.Controls.Add(Ink.Button("预览",delegate{load(false);},false));
        buttons.Controls.Add(Ink.Button("保存并穿上",delegate{load(true);},true));
        CreatorGuide.FitScreen(this);
    }
}
