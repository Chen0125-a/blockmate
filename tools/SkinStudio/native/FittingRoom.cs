using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;

internal sealed class FittingRoom:UserControl
{
    internal readonly PreviewSurface Stage=new PreviewSurface();
    readonly Label summary=Ink.Label("",8,false,Ink.Muted);
    readonly CheckBox highlight=new CheckBox{Text="显示范围",AutoSize=true},near=new CheckBox{Text="相近色",AutoSize=true};
    readonly Button apply,compare;
    readonly RadioButton maleOption,femaleOption;
    bool comparing,applying;
    byte[] pickedColors;
    readonly Action<int> edit;
    readonly Func<Color> brush;
    readonly Action changed;
    readonly Action<bool> setPosing;
    static readonly int[][] originalPigments={new[]{0x278e95,0x227b84,0x329ba1,0x247f87,0x237f86,0x31979b,0x2d9499},new[]{0x48588d,0x3d4c7b,0x526399,0x435381}};
    static readonly int[][] classicPigments={new[]{0x00afaf,0x005b5b,0x006060,0x006868,0x007f7f,0x009999,0x009e9e,0x00a8a8,0x00cccc},new[]{0x463aa5,0x26215b,0x302872,0x3a3189,0x5649cc}};
    int[][] pigments;
    SkinAtlas doc;int point=-1,group=-1;bool familiar,syncing;List<int> mask=new List<int>();
    // 0 = torso and arms, 1 = legs, 2 = head. Each layer is always selected separately.
    internal FittingRoom(Func<Color> get,Action<int> selectFace,Action update,Action<string> changeProfile){
        brush=get;edit=selectFace;changed=update;BackColor=Ink.Panel;Dock=DockStyle.Fill;Name="PreviewColumn";
        var body=StudioForm.Table(1,7);body.Dock=DockStyle.Fill;body.Padding=new Padding(12,9,12,6);Controls.Add(body);
        int[] regularRows={40,33,0,29,34,22,32};
        foreach(int h in regularRows)body.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
        var heading=StudioForm.Table(3,1);heading.Dock=DockStyle.Fill;
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));body.Controls.Add(heading,0,0);
        var title=Ink.Label("角色预览",13,true,Ink.Text);title.AutoSize=true;title.Anchor=AnchorStyles.Left;heading.Controls.Add(title,0,0);
        var optionsBar=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=AnchorStyles.Left,
            WrapContents=false,Margin=new Padding(6,0,0,0),AccessibleRole=AccessibleRole.Grouping,AccessibleName="角色性别"};
        maleOption=ProfileOption("男性","MaleProfile",null,changeProfile);
        femaleOption=ProfileOption("女性","FemaleProfile",Blockmate.Shared.ClothingProfile.Female,changeProfile);
        optionsBar.Controls.Add(maleOption);optionsBar.Controls.Add(femaleOption);heading.Controls.Add(optionsBar,1,0);
        compare=SmallButton("原稿对比",delegate{Compare(!comparing);});compare.Anchor=AnchorStyles.Right;compare.FlatAppearance.BorderSize=0;heading.Controls.Add(compare,2,0);
        Stage.Dock=DockStyle.Fill;Stage.Margin=new Padding(0,5,0,0);Stage.Picked=Pick;Stage.SetPosing(false);Stage.Name="ModelPreview";Stage.AccessibleName="三维角色预览，点击选择要画的面，拖动旋转";body.Controls.Add(Stage,0,2);
        const string orbitHint="点击选面  ·  拖动旋转  ·  滚轮缩放";
        var hint=Ink.Label(orbitHint,8,false,Ink.Muted);hint.Dock=DockStyle.Fill;body.Controls.Add(hint,0,3);
        var poses=StudioForm.Table(3,1);poses.Dock=DockStyle.Fill;poses.BackColor=Ink.Paper;poses.Padding=new Padding(2);
        foreach(int width in new[]{35,40,25})poses.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,width));
        body.Controls.Add(poses,0,1);
        Button poseButton=null;
        setPosing=delegate(bool on){
            Stage.SetPosing(on);poseButton.Text=on?"完成摆姿":"摆姿势";
            poseButton.BackColor=on?Ink.Selected:Ink.Paper;poseButton.ForeColor=on?Ink.Night:Ink.Muted;
            hint.Text=on?"拖手臂或腿展开，上拖抬头，拖空白转身":orbitHint;
        };
        poseButton=SmallButton("摆姿势",delegate{setPosing(!Stage.Posing);});poseButton.Name="TogglePose";poseButton.Dock=DockStyle.Fill;poses.Controls.Add(poseButton,0,0);
        var open=SmallButton("展开接缝",delegate{setPosing(false);Stage.SpreadSeams();hint.Text="点击接缝选面，或在左侧选部位和朝向";});
        open.Dock=DockStyle.Fill;poses.Controls.Add(open,1,0);
        var reset=SmallButton("复位",ResetPose);reset.Dock=DockStyle.Fill;poses.Controls.Add(reset,2,0);
        foreach(var button in new[]{poseButton,open,reset}){
            button.BackColor=Ink.Paper;button.ForeColor=Ink.Muted;button.FlatAppearance.BorderSize=0;
            button.Margin=Padding.Empty;
        }
        var groups=StudioForm.Table(3,1);groups.Dock=DockStyle.Fill;groups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));groups.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));groups.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var recolor=Ink.Label("衣物换色",10,true,Ink.Text);recolor.Dock=DockStyle.Fill;groups.Controls.Add(recolor,0,0);
        groups.Controls.Add(SmallButton("上衣",delegate{SelectGroup(0);}),1,0);groups.Controls.Add(SmallButton("裤子",delegate{SelectGroup(1);}),2,0);body.Controls.Add(groups,0,4);
        summary.Dock=DockStyle.Fill;body.Controls.Add(summary,0,5);
        var options=StudioForm.Table(3,1);options.Dock=DockStyle.Fill;options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        highlight.Anchor=near.Anchor=AnchorStyles.Left;near.Margin=highlight.Margin=Padding.Empty;
        highlight.CheckedChanged+=delegate{if(!syncing)DrawSkin();};near.CheckedChanged+=delegate{if(!syncing)SelectPixels();};
        options.Controls.Add(highlight,0,0);options.Controls.Add(near,1,0);apply=SmallButton("应用换色",Apply);options.Controls.Add(apply,2,0);body.Controls.Add(options,0,6);
        bool? compact=null;
        Action fitHeight=delegate{
            if(!body.IsHandleCreated)return;
            float scale;using(var graphics=body.CreateGraphics())scale=graphics.DpiY/96f;
            bool shortPanel=body.Height<320*scale;
            if(compact==shortPanel)return;
            compact=shortPanel;
            int[] rows=shortPanel?new[]{32,27,0,0,27,19,27}:regularRows;
            body.SuspendLayout();
            for(int i=0;i<rows.Length;i++)if(i!=2)body.RowStyles[i].Height=rows[i]*scale;
            hint.Visible=!shortPanel;
            body.ResumeLayout(true);
        };
        body.SizeChanged+=delegate{fitHeight();};body.HandleCreated+=delegate{fitHeight();};
    }
    static Button SmallButton(string name,Action action){
        var b=Ink.Button(name,action,false);b.Padding=new Padding(4,0,4,0);b.Margin=new Padding(2,1,0,1);return b;
    }
    RadioButton ProfileOption(string text,string name,string profile,Action<string> changeProfile){
        var option=new RadioButton{Name=name,Text=text,AccessibleName=text,Appearance=Appearance.Button,AutoSize=true,
            FlatStyle=FlatStyle.Flat,Margin=Padding.Empty,Padding=new Padding(4,1,4,1),Font=Ink.Font(9,false),
            TextAlign=ContentAlignment.MiddleCenter,UseVisualStyleBackColor=false,BackColor=Ink.Panel,ForeColor=Ink.Text,Cursor=Cursors.Hand};
        option.FlatAppearance.BorderColor=Ink.Line;
        option.FlatAppearance.CheckedBackColor=Ink.Selected;
        option.CheckedChanged+=delegate{
            option.ForeColor=option.Checked?Ink.Night:Ink.Muted;
            option.FlatAppearance.BorderColor=option.Checked?Ink.Night:Ink.Line;
            option.FlatAppearance.MouseOverBackColor=option.Checked?Ink.Selected:Ink.Paper;
            option.FlatAppearance.MouseDownBackColor=Ink.Stage;
        };
        option.Click+=delegate{changeProfile(profile);SyncProfile();};
        return option;
    }
    void SyncProfile(){
        if(doc==null)return;
        bool female=doc.BodyProfile==Blockmate.Shared.ClothingProfile.Female;
        femaleOption.Checked=female;maleOption.Checked=!female;
    }
    int Group(int p){
        int face=SkinView.FaceIndex(p,doc.Size);
        if(face<0)return -1;
        int part=face/6;return part==0?2:part<4?0:1;
    }
    static int RGB(byte[] rgba,int p){int i=p*4;return rgba[i]<<16|rgba[i+1]<<8|rgba[i+2];}
    internal void ResetPose(){setPosing(false);Stage.RestPose();}
    internal void Bind(SkinAtlas work){
        doc=work;point=-1;group=-1;mask.Clear();
        syncing=true;highlight.Checked=false;near.Checked=false;syncing=false;
        Compare(false);
        using(var sha=SHA256.Create()){
            byte[] reference=doc.StandardReference();
            string hash=reference==null?null:BitConverter.ToString(sha.ComputeHash(reference)).Replace("-","").ToLowerInvariant();
            pigments=hash=="fd8b4f3983e8104c7ad9f243adb002848e70a065ae7789c2d9f4c8bdfa670041"?originalPigments:hash=="2de9f1efb4cf85f020c68465acf41f8211e2402e7425ffc902537b0e7046e4f0"?classicPigments:null;
        }
        familiar=pigments!=null;
        if(familiar)SelectGroup(0);else SelectPixels();
    }
    void SelectGroup(int g){
        if(doc==null)return;
        int p=(g==0?doc.Size*25+23:doc.Size*27+6)*doc.Scale;
        if(familiar){
            p=Enumerable.Range(0,doc.Size*doc.Size).First(i=>SkinView.IsBase(i,doc.Size)&&Group(i)==g&&RGB(doc.Original,i)==pigments[g][0]);
        }else{
            var popular=Enumerable.Range(0,doc.Size*doc.Size).Where(i=>SkinView.IsBase(i,doc.Size)&&Group(i)==g).Select(i=>SkinView.VisibleLayerPixel(doc.Pixels,i,Stage.Outer))
                .Where(i=>doc.Pixels[i*4+3]>0).GroupBy(i=>RGB(doc.Pixels,i)).OrderByDescending(a=>a.Count()).FirstOrDefault();
            if(popular!=null)p=popular.First();
        }
        SetSelection(g,p,true);
    }
    void Pick(int basePixel){
        if(comparing)return;
        int p=SkinView.VisibleLayerPixel(doc.Pixels,basePixel,Stage.Outer),g=Group(p);
        edit(basePixel);if(g>=0&&g<2)SetSelection(g,p,false);else ClearSelection();
    }
    void SetSelection(int g,int p,bool showRange){
        Compare(false);group=g;point=p;syncing=true;near.Checked=false;highlight.Checked=showRange&&!IsGarment();syncing=false;SelectPixels();
    }
    bool IsGarment(){return familiar&&group>=0&&group<2&&point>=0&&SkinView.IsBase(point,doc.Size)&&pigments[group].Contains(RGB(doc.Original,point));}
    internal void SelectPixels(){
        if(applying){DrawSkin();return;}
        mask.Clear();bool garment=IsGarment();bool selected=point>=0&&group>=0;
        near.Visible=selected&&!garment;
        if(selected){
            int sample=RGB(doc.Pixels,point);var seed=doc.At(point);Color anchor=Color.Empty;
            if(garment){
                var baseColor=Enumerable.Range(0,doc.Size*doc.Size).Where(i=>SkinView.IsBase(i,doc.Size)&&Group(i)==group&&doc.Pixels[i*4+3]>0&&RGB(doc.Original,i)==pigments[group][0])
                    .GroupBy(i=>RGB(doc.Pixels,i)).OrderByDescending(colors=>colors.Count()).FirstOrDefault();
                if(baseColor!=null)anchor=Color.FromArgb(baseColor.Key);
            }
            for(int p=0;p<doc.Size*doc.Size;p++){
                if(Group(p)!=group||SkinView.IsBase(p,doc.Size)!=SkinView.IsBase(point,doc.Size)||doc.Pixels[p*4+3]==0)continue;
                bool include;
                if(garment){
                    int original=RGB(doc.Original,p);if(!pigments[group].Contains(original))continue;
                    double tone=Light(Color.FromArgb(original))/Light(Color.FromArgb(pigments[group][0]));
                    Color actual=doc.At(p);
                    include=RGB(doc.Pixels,p)==original||(!anchor.IsEmpty&&Math.Abs(actual.R-Shade(anchor.R,tone))<=1&&
                        Math.Abs(actual.G-Shade(anchor.G,tone))<=1&&Math.Abs(actual.B-Shade(anchor.B,tone))<=1);
                }else include=RGB(doc.Pixels,p)==sample||near.Checked&&Similar(seed,doc.At(p));
                if(include)mask.Add(p);
            }
        }
        summary.Text=selected?(group==0?"上衣":"裤子")+" · "+(garment?"含衣料明暗":near.Checked?"相近色":"同色")+" · "+mask.Count+" 格":"在预览中点衣服后可换色";
        pickedColors=doc==null?null:(byte[])doc.Pixels.Clone();
        highlight.Enabled=apply.Enabled=mask.Count>0;DrawSkin();
    }
    static bool Similar(Color a,Color b){
        double hue=Math.Abs(a.GetHue()-b.GetHue());hue=Math.Min(hue,360-hue);
        return Math.Abs(a.GetBrightness()-b.GetBrightness())<=.21&&Math.Abs(a.GetSaturation()-b.GetSaturation())<=.23&&
            (a.GetSaturation()<.12?b.GetSaturation()<.12:hue<=20);
    }
    void DrawSkin(){
        if(doc==null)return;byte[] rgba=doc.Pixels;
        SyncProfile();
        Stage.BodyProfile=doc.BodyProfile;
        if(comparing){Stage.SetSkin(doc.Original);return;}
        if(highlight.Checked&&mask.Count>0){rgba=(byte[])rgba.Clone();foreach(int p in mask){int i=p*4;rgba[i]=(byte)(rgba[i]/4+174);rgba[i+1]=(byte)(rgba[i+1]/4+134);rgba[i+2]=(byte)(rgba[i+2]/4+40);}}
        Stage.SetSkin(rgba);
    }
    internal void Compare(bool on){comparing=on;compare.Text=on?"回到编辑":"原稿对比";DrawSkin();}
    static double Light(Color c){return c.R*.2126+c.G*.7152+c.B*.0722;}
    static byte Shade(byte c,double v){return (byte)Math.Min(255,Math.Round(c*v));}
    internal void Apply(){
        if(mask.Count==0)return;Color target=brush();bool known=IsGarment();
        double reference=known?Light(Color.FromArgb(pigments[group][0])):Light(Color.FromArgb(RGB(pickedColors,point)));
        doc.Begin();foreach(int p in mask){
            int i=p*4;Color shade=Color.FromArgb(RGB(known?doc.Original:pickedColors,p));
            double ratio=reference>0?Light(shade)/reference:1;
            doc.Pixels[i]=Shade(target.R,ratio);doc.Pixels[i+1]=Shade(target.G,ratio);doc.Pixels[i+2]=Shade(target.B,ratio);
        }
        syncing=true;highlight.Checked=false;syncing=false;Compare(false);
        applying=true;try{if(doc.Finish())changed();else DrawSkin();}finally{applying=false;}
    }
    internal void LivePaint(){if(comparing||highlight.Checked){syncing=true;highlight.Checked=false;syncing=false;Compare(false);}else DrawSkin();}
    internal void ClearSelection(){point=group=-1;syncing=true;highlight.Checked=false;syncing=false;SelectPixels();}
    internal void InvalidateSelection(){if(!familiar&&point>=0){point=group=-1;syncing=true;highlight.Checked=false;syncing=false;}SelectPixels();}
}

