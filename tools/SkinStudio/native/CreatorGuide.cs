using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class CreatorGuide : Form
{
    readonly Button copy;

    internal CreatorGuide()
    {
        SuspendLayout();
        Text = "创作手册 · Blockmate";
        Font = Ink.Font(10, false);
        BackColor = Ink.Panel;
        ForeColor = Ink.Text;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(492, 254);
        MinimumSize = new Size(320, 240);

        var shell = StudioForm.Table(1, 3);
        shell.Dock = DockStyle.Fill;
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(shell);

        var title = Ink.Label("用参考图做皮肤", 17, false, Ink.Text);
        title.AutoSize = true;
        title.Margin = new Padding(22, 18, 20, 10);
        shell.Controls.Add(title, 0, 0);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(22, 0, 16, 6) };
        shell.Controls.Add(scroll, 0, 1);
        var steps = StudioForm.Table(2, 3);
        steps.Dock = DockStyle.Top;
        steps.AutoSize = true;
        steps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        steps.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scroll.Controls.Add(steps);
        string[] lines = {
            "把提示词和角色参考图一起发给能生成文件的 AI。",
            "下载 AI 返回的皮肤文件（.json）。",
            "在工作室点「导入…」预览，喜欢就点「保存新作品并穿上」。"
        };
        for (int i = 0; i < lines.Length; i++) {
            steps.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var number = Ink.Label((i + 1).ToString(), 10, true, Ink.Muted);
            number.AutoSize = true;
            number.Margin = new Padding(0, 5, 12, 5);
            steps.Controls.Add(number, 0, i);
            var line = Ink.Label(lines[i], 10, false, Ink.Text);
            line.AutoSize = true;
            line.Dock = DockStyle.Fill;
            line.Margin = new Padding(0, 5, 3, 5);
            steps.Controls.Add(line, 1, i);
        }

        var actions = new FlowLayoutPanel {
            Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty,
            Padding = new Padding(18, 8, 12, 10), BackColor = Ink.Paper
        };
        shell.Controls.Add(actions, 0, 2);
        copy = Ink.Button("复制提示词", delegate {
            try {
                Clipboard.SetText(BlockSkin.Embedded("CreatorGuide"));
                copy.Text = "已复制提示词";
            } catch (System.Runtime.InteropServices.ExternalException) {
                MessageBox.Show(this, "剪贴板正在被占用，请再点一次「复制提示词」。", "复制提示词");
            }
        }, true);
        actions.Controls.Add(copy);
        var close = Ink.Button("关闭", Close, false);
        actions.Controls.Add(close);
        AcceptButton = copy;
        CancelButton = close;
        Shown += delegate { copy.Focus(); };
        ResumeLayout(true);
        PerformAutoScale();
        FitScreen(this);
    }

    internal static void FitScreen(Form form)
    {
        form.Load += delegate {
            var area = Screen.FromControl(form).WorkingArea;
            form.MinimumSize = new Size(Math.Min(area.Width, form.MinimumSize.Width), Math.Min(area.Height, form.MinimumSize.Height));
            form.Size = new Size(Math.Min(area.Width, form.Width), Math.Min(area.Height, form.Height));
        };
    }
}
