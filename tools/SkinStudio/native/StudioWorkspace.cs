using System;
using System.Drawing;
using System.Windows.Forms;

// Each editor has one instance for the life of the document. Resizing only
// moves controls, so a palette visit never resets the camera or the undo stack.
internal sealed class StudioWorkspace : Panel
{
    enum LayoutMode { Columns, Paired, Tabs }
    readonly TabControl tabs = new TabControl();
    readonly TableLayoutPanel columns;
    readonly TableLayoutPanel pair = StudioForm.Table(2,1);
    readonly Control drawing, preview, palette;
    LayoutMode mode;

    internal StudioWorkspace(TableLayoutPanel columns, Control drawing, Control preview, Control palette)
    {
        this.columns = columns;
        this.drawing = drawing;
        this.preview = preview;
        this.palette = palette;
        Margin = Padding.Empty;
        Dock = DockStyle.Fill;
        pair.Dock = DockStyle.Fill;
        pair.BackColor = Ink.Paper;
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,54));
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,46));
        tabs.Name = "CompactWorkspace";
        tabs.AccessibleName = "创作面板";
        tabs.Dock = DockStyle.Fill;
        tabs.Visible = false;
        tabs.Padding = new Point(14,5);
        tabs.Font = Ink.Font(9,false);
        tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        foreach(string label in new[]{"绘制","三维预览","调色盘"})
            tabs.TabPages.Add(new TabPage(label){BackColor=Ink.Panel});
        // Before the native handle exists WinForms reports -1, even though
        // it will show the first tab. Pair the preview on that first resize.
        tabs.SelectedIndex=0;
        tabs.DrawItem += DrawTab;
        tabs.SelectedIndexChanged += delegate { if(mode==LayoutMode.Paired) ArrangeTabs(); };
        Controls.Add(columns);
        Controls.Add(tabs);
    }

    void DrawTab(object sender, DrawItemEventArgs e)
    {
        bool active = e.Index==tabs.SelectedIndex;
        using(var fill=new SolidBrush(active?Ink.Panel:Ink.Paper))e.Graphics.FillRectangle(fill,e.Bounds);
        TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,e.Font,e.Bounds,active?Ink.Text:Ink.Muted,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        if(active)using(var pen=new Pen(Ink.Night,Math.Max(1,e.Graphics.DpiX/72f)))
            e.Graphics.DrawLine(pen,e.Bounds.Left+5,e.Bounds.Bottom-2,e.Bounds.Right-5,e.Bounds.Bottom-2);
        e.DrawFocusRectangle();
    }

    internal bool PreviewTab { get { return tabs.Visible && tabs.SelectedIndex==1; } }
    internal void OpenPalette() { if(tabs.Visible)tabs.SelectedIndex=2; }
    internal void OpenDrawing() { if(tabs.Visible)tabs.SelectedIndex=0; }

    internal void Adapt(double width)
    {
        LayoutMode next=width>=890?LayoutMode.Columns:width>=748?LayoutMode.Paired:LayoutMode.Tabs;
        if(mode==next)return;
        SuspendLayout();
        try {
            mode=next;
            bool wide=mode==LayoutMode.Columns;
            if(wide){
                columns.Controls.Add(drawing,0,0);
                columns.Controls.Add(preview,1,0);
                columns.Controls.Add(palette,2,0);
                pair.Parent=null;
            }else{
                palette.Parent=tabs.TabPages[2];
                ArrangeTabs();
            }
            columns.Visible=wide;
            tabs.Visible=!wide;
        }finally{ResumeLayout(true);}
    }

    void ArrangeTabs()
    {
        if(mode==LayoutMode.Paired && tabs.SelectedIndex<=0){
            pair.Parent=tabs.TabPages[0];
            pair.Controls.Add(drawing,0,0);
            pair.Controls.Add(preview,1,0);
        }else{
            drawing.Parent=tabs.TabPages[0];
            preview.Parent=tabs.TabPages[1];
            pair.Parent=null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing && pair.Parent==null)pair.Dispose();
        base.Dispose(disposing);
    }
}
