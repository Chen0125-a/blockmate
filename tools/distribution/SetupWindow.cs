using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal sealed class SetupWindow : Form
{
    private readonly InstallOptions options;
    private readonly TextBox folder = new TextBox();
    private readonly CheckBox startup = new CheckBox();
    private readonly CheckBox desktopLink = new CheckBox();
    private readonly Label status = new Label();
    private readonly Button action = new Button(), cancel = new Button(), browse = new Button();
    private readonly ProgressBar progress = new ProgressBar();
    private bool busy, done;
    public int Result = 1602;

    public SetupWindow(InstallOptions options)
    {
        this.options = options;
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Text = ProductIds.Title + " · 安装"; Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(249, 249, 246); ClientSize = new Size(688, 369);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var art = new PictureBox { SizeMode = PictureBoxSizeMode.StretchImage };
        using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("cover.bmp"))
        using (var source = new Bitmap(input))
            art.Image = source.Clone(new Rectangle(0, 0, 164, 312), source.PixelFormat);
        art.Bounds = new Rectangle(0, 0, 194, 369); Controls.Add(art);
        FormClosed += delegate { art.Image.Dispose(); };
        string title = options.Repair ? "修复Blockmate" : options.Registered ? "更新Blockmate" : "安装Blockmate";
        AddLabel(title, 211, 28, 455, 43, 20F, FontStyle.Bold);
        AddLabel("Windows x64   /   " + ProductIds.Version + " Alpha", 214, 75, 430, 24, 9F, FontStyle.Regular);
        AddLabel("安装位置", 214, 115, 430, 24, 10F, FontStyle.Bold);
        folder.SetBounds(215, 143, 353, 29); folder.Text = options.Directory; folder.TabIndex = 0;
        folder.ReadOnly = options.Repair; Controls.Add(folder); folder.AccessibleName = "安装位置";
        browse.Text = "浏览…"; browse.SetBounds(576, 141, 88, 29); browse.TabIndex = 1;
        browse.Enabled = !options.Repair; Controls.Add(browse);
        browse.Click += delegate {
            using (var d = new FolderBrowserDialog { Description = "选择Blockmate的安装文件夹", SelectedPath = folder.Text, ShowNewFolderButton = true })
                if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath;
        };
        startup.FlatStyle = FlatStyle.System;
        startup.Text = "登录 Windows 时自动启动桌宠"; startup.SetBounds(215, 183, 432, 26);
        startup.Checked = options.Start; startup.TabIndex = 2; Controls.Add(startup);
        desktopLink.Text = "在桌面创建 Blockmate 快捷方式"; desktopLink.SetBounds(215, 210, 438, 26);
        desktopLink.Checked = options.DesktopLink; desktopLink.TabIndex = 3; Controls.Add(desktopLink);
        status.SetBounds(215, 244, 446, 42); status.ForeColor = Color.FromArgb(73, 83, 76);
        status.Text = StartupPreference.DisabledByWindows() ? "Windows 已禁用此启动项。可在 Windows 的“启动应用”中启用。" :
            (options.Registered ? "升级会沿用个人皮肤库和当前穿着。" : "安装到当前 Windows 账户，之后可在设置中更改开机启动。");
        Controls.Add(status);
        progress.SetBounds(215, 290, 449, 5); progress.Style = ProgressBarStyle.Marquee;
        progress.MarqueeAnimationSpeed = 30; progress.Visible = false; Controls.Add(progress);
        cancel.Text = "取消"; cancel.SetBounds(435, 312, 88, 35); cancel.TabIndex = 4; Controls.Add(cancel);
        cancel.Click += delegate { Close(); };
        action.Text = options.Repair ? "修复" : options.Registered ? "更新" : "安装"; action.SetBounds(533, 312, 131, 35);
        action.FlatStyle = FlatStyle.Flat; action.FlatAppearance.BorderSize = 0;
        action.BackColor = Color.FromArgb(64, 55, 114); action.ForeColor = Color.White;
        action.TabIndex = 3; Controls.Add(action); AcceptButton = action; CancelButton = cancel;
        ActiveControl = action;
        action.Click += delegate { if (done) Launch(); else BeginInstall(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(this).WorkingArea;
        if (Width <= area.Width && Height <= area.Height) return;
        AutoScrollMinSize = ClientSize;
        AutoScroll = true;
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
    }

    private void AddLabel(string text, int x, int y, int width, int height, float size, FontStyle style)
    {
        var label = new Label { Text = text, Font = new Font(Font.FontFamily, size, style), ForeColor = Color.FromArgb(37, 36, 61) };
        label.SetBounds(x, y, width, height); Controls.Add(label);
    }

    private void BeginInstall()
    {
        options.Directory = folder.Text.Trim(); options.Start = startup.Checked; options.DesktopLink = desktopLink.Checked;
        try { options.Validate(); }
        catch (Exception e) { status.Text = e.Message; folder.Focus(); return; }
        busy = true; browse.Enabled = folder.Enabled = desktopLink.Enabled = startup.Enabled = action.Enabled = cancel.Enabled = false;
        progress.Visible = true; status.Text = "正在安装，个人皮肤将保存在当前账户中。";
        var worker = new BackgroundWorker();
        worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = options.Install(); };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
            worker.Dispose(); progress.Visible = false; busy = false; action.Enabled = cancel.Enabled = true;
            Result = e.Error == null ? (int)e.Result : 1;
            done = Result == 0 || Result == 3010;
            if (done)
            {
                action.Text = "启动桌伴"; cancel.Text = "完成";
                status.Text = options.Start && StartupPreference.DisabledByWindows() ? "安装完成。开机启动仍需在 Windows 的“启动应用”中启用。" : "安装完成。右键系统托盘里的Blockmate图标，可以打开设置。";
            }
            else
            {
                action.Text = "重试"; folder.Enabled = desktopLink.Enabled = startup.Enabled = true; browse.Enabled = !options.Repair;
                status.Text = options.Installed ? "程序已安装，请检查启动设置。" : "安装未完成。请保存并关闭皮肤工作室后重试。";
                MessageBox.Show(this, status.Text + "\n\n" + (e.Error == null ? "Windows Installer 代码 " + Result : e.Error.Message) + "\n安装日志  " + options.Log,
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        worker.RunWorkerAsync();
    }

    private void Launch()
    {
        using (Process.Start(new ProcessStartInfo(Path.Combine(options.Directory, "Blockmate.exe")) { WorkingDirectory = options.Directory, UseShellExecute = false })) { }
        Close();
    }
}
