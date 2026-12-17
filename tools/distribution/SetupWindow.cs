using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Windows.Forms;

internal sealed class SetupWindow : Form
{
    private readonly InstallOptions options;
    private readonly TextBox folder = new TextBox();
    private readonly CheckBox startup = new CheckBox();
    private readonly CheckBox desktopLink = new CheckBox();
    private readonly Label status = new Label();
    private readonly Button action = new SetupButton(true), cancel = new SetupButton(false), browse = new SetupButton(false);
    private static readonly Color Canvas = SystemInformation.HighContrast ? SystemColors.Window : Color.White;
    private static readonly Color Rail = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(244, 247, 251);
    private static readonly Color Ink = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(26, 38, 57);
    private static readonly Color Secondary = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(80, 98, 121);
    private static readonly Color Line = SystemInformation.HighContrast ? SystemColors.ControlDark : Color.FromArgb(214, 223, 235);
    private static readonly Color ErrorInk = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(163, 49, 56);
    private readonly Label title = new Label();
    private readonly Label subtitle = new Label();
    private readonly ProgressBar progress = new ProgressBar();
    private bool busy, done;
    public int Result = 1602;

    public SetupWindow(InstallOptions options)
    {
        this.options = options;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Text = ProductIds.Title + " · 安装"; Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Canvas; ForeColor = Ink; ClientSize = new Size(692, 422);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var sidebar = new Panel { BackColor = Rail, Dock = DockStyle.Left, Width = 176, TabStop = false };
        Controls.Add(sidebar);
        var mark = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Image = Icon.ToBitmap(), TabStop = false };
        mark.SetBounds(22, 28, 24, 24); sidebar.Controls.Add(mark);
        var brand = new Label { Text = "Blockmate", Font = new Font("Segoe UI", 14F, FontStyle.Bold),
            ForeColor = Ink, TextAlign = ContentAlignment.MiddleLeft };
        brand.SetBounds(53, 23, 119, 34); sidebar.Controls.Add(brand);
        var platform = new Label { Text = "Windows x64", Font = new Font("Segoe UI", 9F), ForeColor = Secondary };
        platform.SetBounds(23, 354, 133, 21); sidebar.Controls.Add(platform);
        var version = new Label { Text = ProductIds.Version + " Alpha", Font = platform.Font, ForeColor = Secondary };
        version.SetBounds(23, 376, 133, 22); sidebar.Controls.Add(version);
        Bitmap character;
        using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("showcase.png"))
        using (var image = new Bitmap(input)) character = new Bitmap(image);
        sidebar.Paint += delegate(object sender, PaintEventArgs e) {
            var g = e.Graphics;
            int width = Math.Max(1, sidebar.Width * 42 / 100);
            int height = width * character.Height / character.Width;
            int x = (sidebar.Width - width) / 2, y = (sidebar.Height - height) / 2;
            if (!SystemInformation.HighContrast) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var shadow = new SolidBrush(Color.FromArgb(225, 229, 233)))
                    g.FillEllipse(shadow, x - width / 8, y + height - width / 18, width * 5 / 4, width / 8);
            }
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(character, new Rectangle(x, y, width, height));
            using (var pen = new Pen(Line)) g.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
        };
        Disposed += delegate { character.Dispose(); mark.Image.Dispose(); };
        string verb = options.Repair ? "修复" : options.Registered ? "更新" : "安装";
        title.Text = verb + " Blockmate"; title.Font = new Font(Font.FontFamily, 19F); title.ForeColor = Ink;
        title.SetBounds(205, 22, 461, 42); Controls.Add(title);
        subtitle.Text = options.Repair ? "修复当前安装的桌宠和皮肤工作室。" : "为当前 Windows 账户选择安装位置和启动方式。";
        subtitle.ForeColor = Secondary; subtitle.SetBounds(207, 70, 457, 25); Controls.Add(subtitle);
        AddHeading("安装位置", 110);
        var field = new Panel { BackColor = Canvas };
        field.SetBounds(207, 142, 365, 33); Controls.Add(field);
        folder.BorderStyle = BorderStyle.None; folder.BackColor = Canvas;
        field.Padding = new Padding(9, 6, 9, 3); folder.Dock = DockStyle.Top;
        folder.Text = options.Directory; folder.TabIndex = 0; field.TabIndex = 0;
        folder.ReadOnly = options.Repair; field.Controls.Add(folder); folder.AccessibleName = "安装位置";
        field.Paint += delegate(object sender, PaintEventArgs e) {
            using (var p = new Pen(folder.Focused ? Ink : Line))
            using (var outline = SetupButton.Outline(field.ClientSize, 5 * field.Font.Height / 16))
                e.Graphics.DrawPath(p, outline);
        };
        folder.Enter += delegate { field.Invalidate(); }; folder.Leave += delegate { field.Invalidate(); };
        browse.Text = "浏览…"; browse.SetBounds(582, 142, 80, 33); browse.TabIndex = 1;
        browse.Enabled = !options.Repair; Controls.Add(browse);
        browse.Click += delegate {
            using (var d = new FolderBrowserDialog { Description = "选择 Blockmate 的安装文件夹", SelectedPath = folder.Text, ShowNewFolderButton = true })
                if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath;
        };
        AddHeading("桌面选项", 199);
        startup.FlatStyle = desktopLink.FlatStyle = FlatStyle.System;
        startup.Text = "登录 Windows 时自动启动桌宠"; startup.SetBounds(208, 229, 449, 27);
        startup.Checked = options.Start; startup.TabIndex = 2; Controls.Add(startup);
        desktopLink.Text = "在桌面创建 Blockmate 快捷方式"; desktopLink.SetBounds(208, 260, 449, 27);
        desktopLink.Checked = options.DesktopLink; desktopLink.TabIndex = 3; Controls.Add(desktopLink);
        status.SetBounds(207, 304, 455, 42); status.ForeColor = Secondary;
        status.Text = StartupPreference.DisabledByWindows() ? "Windows 已禁用此启动项。可在 Windows 的“启动应用”中启用。" :
            (options.Registered ? "更新会保留你的皮肤库和当前穿着。" : "安装后，可以在桌宠设置中更改开机启动。");
        Controls.Add(status);
        var divider = new Panel { BackColor = Line }; divider.SetBounds(207, 350, 455, 1); Controls.Add(divider);
        progress.SetBounds(207, 346, 455, 4); progress.Style = ProgressBarStyle.Marquee;
        progress.MarqueeAnimationSpeed = 30; progress.Visible = false; Controls.Add(progress);
        cancel.Text = "取消"; cancel.SetBounds(478, 367, 82, 34); cancel.TabIndex = 4; Controls.Add(cancel);
        cancel.Click += delegate { Close(); };
        action.Text = verb; action.SetBounds(568, 367, 94, 34);
        action.TabIndex = 5; Controls.Add(action); AcceptButton = action; CancelButton = cancel;
        ActiveControl = action;
        action.Click += delegate { if (done) Launch(); else BeginInstall(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
        ResumeLayout(true); PerformAutoScale();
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

    private void AddHeading(string text, int y)
    {
        var label = new Label { Text = text, AutoSize = true,
            Font = new Font(Font.FontFamily, 10F, FontStyle.Bold), ForeColor = Ink, Location = new Point(206, y) };
        Controls.Add(label);
    }

    private void BeginInstall()
    {
        options.Directory = folder.Text.Trim(); options.Start = startup.Checked; options.DesktopLink = desktopLink.Checked;
        try { options.Validate(); }
        catch (Exception e) { status.ForeColor = ErrorInk; status.Text = e.Message; folder.Focus(); return; }
        busy = true; browse.Enabled = folder.Enabled = desktopLink.Enabled = startup.Enabled = action.Enabled = cancel.Enabled = false;
        status.ForeColor = Secondary; progress.Visible = true; status.Text = "正在安装，个人皮肤将保存在当前账户中。";
        var worker = new BackgroundWorker();
        worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = options.Install(); };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
            worker.Dispose(); progress.Visible = false; busy = false; action.Enabled = cancel.Enabled = true;
            Result = e.Error == null ? (int)e.Result : 1;
            done = Result == 0 || Result == 3010;
            if (done)
            {
                title.Text = "安装完成"; subtitle.Text = "Blockmate 已准备就绪。"; action.Text = "启动桌伴"; cancel.Text = "完成";
                status.Text = options.Start && StartupPreference.DisabledByWindows() ? "安装完成。开机启动仍需在 Windows 的“启动应用”中启用。" : "安装完成。右键系统托盘里的Blockmate图标，可以打开设置。";
            }
            else
            {
                status.ForeColor = ErrorInk; action.Text = "重试"; folder.Enabled = desktopLink.Enabled = startup.Enabled = true; browse.Enabled = !options.Repair;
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

internal sealed class SetupButton : Button
{
    private readonly bool primary;
    private bool over, pressed;

    internal SetupButton(bool primary)
    {
        this.primary = primary; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }
    internal static GraphicsPath Outline(Size size, int radius)
    {
        int diameter = Math.Max(2, Math.Min(radius * 2, Math.Min(size.Width, size.Height) - 2));
        var path = new GraphicsPath();
        path.AddArc(1, 1, diameter, diameter, 180, 90);
        path.AddArc(size.Width - diameter - 2, 1, diameter, diameter, 270, 90);
        path.AddArc(size.Width - diameter - 2, size.Height - diameter - 2, diameter, diameter, 0, 90);
        path.AddArc(1, size.Height - diameter - 2, diameter, diameter, 90, 90);
        path.CloseFigure(); return path;
    }
    protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { over = pressed = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; base.OnMouseUp(e); Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) pressed = true; base.OnKeyDown(e); Invalidate(); }
    protected override void OnKeyUp(KeyEventArgs e) { pressed = false; base.OnKeyUp(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { pressed = false; base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        var ink = Color.FromArgb(26, 38, 57);
        var muted = Color.FromArgb(121, 127, 135);
        Color fill = !Enabled ? Color.FromArgb(242, 244, 246) :
            primary ? (pressed ? Color.FromArgb(27, 58, 139) : over ? Color.FromArgb(52, 99, 212) : Color.FromArgb(42, 84, 188)) :
            pressed ? Color.FromArgb(221, 233, 255) : over ? Color.FromArgb(242, 244, 246) : Color.White;
        e.Graphics.Clear(Parent.BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Outline(ClientSize, 6 * Font.Height / 16))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(primary && Enabled ? fill : Color.FromArgb(214, 223, 235))) {
            e.Graphics.FillPath(brush, path); e.Graphics.DrawPath(pen, path);
        }
        var foreground = !Enabled ? muted : primary ? Color.White : ink;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -5, -5), foreground, fill);
    }
}
