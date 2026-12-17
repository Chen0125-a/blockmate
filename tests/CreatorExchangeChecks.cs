using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;

internal static class CreatorExchangeChecks {
    const BindingFlags Flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static Assembly asm;
    static JavaScriptSerializer json=new JavaScriptSerializer();
    static object Call(Type type,object obj,string name,params object[] args){return type.GetMethod(name,Flags).Invoke(obj,args);}
    static void Check(bool value,string label){if(!value)throw new Exception(label);}
    static IEnumerable<Control> Tree(Control c){yield return c;foreach(Control child in c.Controls)foreach(var item in Tree(child))yield return item;}
    static void CheckProfile(Form form, RadioButton male, RadioButton female, bool isFemale, string step){
        object doc=form.GetType().GetField("doc",Flags).GetValue(form);
        Control preview=Tree(form).Single(c=>c.Name=="ModelPreview");
        string expected=isFemale?"soft125":null;
        Check((string)doc.GetType().GetField("BodyProfile",Flags).GetValue(doc)==expected,step+" document");
        Check((string)preview.GetType().GetField("BodyProfile",Flags).GetValue(preview)==expected,step+" preview");
        Check(male.Checked==!isFemale&&female.Checked==isFemale,step+" selection");
    }
    static void CheckProfileLayout(Form form, RadioButton male, RadioButton female){
        Control column=Tree(form).Single(c=>c.Name=="PreviewColumn");
        Check(column.Contains(male)&&column.Contains(female),"Profile controls must travel with preview");
        Control title=Tree(column).Single(c=>c.Text=="角色预览");
        Control compare=Tree(column).Single(c=>c.Text=="原稿对比");
        Control pose=Tree(column).Single(c=>c.Name=="TogglePose");
        Control[] controls={title,male,female,compare};
        var occupied=new List<Rectangle>();
        foreach(Control control in controls){
            Rectangle bounds=control.RectangleToScreen(control.ClientRectangle);
            Check(control.Visible&&bounds.Height>0&&bounds.Width>0,"Hidden preview header: "+control.Text);
            for(Control parent=control.Parent;parent!=null;parent=parent.Parent)
                Check(parent.RectangleToScreen(parent.ClientRectangle).Contains(bounds),"Clipped preview header: "+control.Text);
            Size text;
            using(var graphics=control.CreateGraphics())
                text=TextRenderer.MeasureText(graphics,control.Text,control.Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            Check(bounds.Width>=text.Width&&bounds.Height>=text.Height,"Clipped header text: "+control.Text+
                " bounds="+bounds.Size+" text="+text+" window="+form.ClientSize);
            Check(!occupied.Any(other=>other.IntersectsWith(bounds)),"Overlapping header: "+control.Text);
            Check(bounds.Bottom<=pose.PointToScreen(Point.Empty).Y,"Profile header covers pose actions");
            occupied.Add(bounds);
        }
        Rectangle titleBox=occupied[0];
        foreach(Rectangle option in occupied.Skip(1))
            Check(option.Top<titleBox.Bottom&&option.Bottom>titleBox.Top,"Options must share the preview title row");
    }
    static void Screenshot(Form form,string path){
        using(var bitmap=new Bitmap(form.Width,form.Height)){
            form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
            bitmap.Save(path);
        }
    }
    static void SaveAndWear(Form form){
        var file=(ToolStripMenuItem)form.MainMenuStrip.Items[0];
        file.DropDownItems.OfType<ToolStripMenuItem>().Single(i=>i.Text=="保存到皮肤库").PerformClick();
        Tree(form).OfType<Button>().Single(b=>b.Text=="穿上这件作品").PerformClick();
    }
    static object Parse(string text){return Call(asm.GetType("BlockSkin",true),null,"Parse",text);}
    static void CheckReference(string root){
        string image=Path.Combine(root,"reference.png"),file=Path.Combine(root,"reference.blockskin");
        using(var bitmap=new Bitmap(80,80)){
            using(var g=Graphics.FromImage(bitmap)){
                g.Clear(Color.Blue);g.FillRectangle(Brushes.Red,0,0,40,40);g.FillRectangle(Brushes.Lime,40,0,40,40);
                g.FillRectangle(Brushes.White,40,40,40,40);
            }
            bitmap.Save(image,System.Drawing.Imaging.ImageFormat.Png);
        }
        using(var form=(Form)Activator.CreateInstance(asm.GetType("ReferenceDraftForm",true),true)){
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-16000,-16000);
            form.Show();Application.DoEvents();
            var area=Tree(form).Single(c=>c.AccessibleName=="参考图四角选择");
            var save=Tree(form).OfType<Button>().Single(b=>b.Text=="保存取样底稿…");
            var undo=Tree(form).OfType<Button>().Single(b=>b.Text=="撤回上一点");
            Check(!save.Enabled,"Empty template cannot be exported");
            Call(form.GetType(),form,"LoadPhoto",image);
            var rect=(RectangleF)Call(area.GetType(),area,"BoundsOfPhoto");
            Action<double,double> click=delegate(double x,double y){
                rect=(RectangleF)Call(area.GetType(),area,"BoundsOfPhoto");
                Call(area.GetType(),area,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,(int)(rect.Left+x*rect.Width),(int)(rect.Top+y*rect.Height),0));
            };
            click(.05,.05);undo.PerformClick();Check(!undo.Enabled,"Undo removes the unfinished point");
            click(.05,.05);click(.95,.95);click(.95,.05);click(.05,.95);Check(!save.Enabled,"Crossing corners are rejected");
            click(.05,.05);click(.95,.05);click(.95,.95);click(.05,.95);
            Check(save.Enabled,"Fourth valid corner records the visible face at "+rect+"; "+String.Join(" / ",Tree(form).OfType<Label>().Select(l=>l.Text)));
            click(.1,.1);Check(!save.Enabled,"Partial replacement must not silently export the old face");undo.PerformClick();
            Call(form.GetType(),form,"WriteDraft",file);
            var doc=Parse(File.ReadAllText(file));var pixels=(byte[])doc.GetType().GetField("Pixels",Flags).GetValue(doc);
            var viewer=asm.GetType("SkinView",true);int front=(int)Call(viewer,null,"FacePixel",0,0,false,128);
            Func<int,int,Color> at=(x,y)=>{int i=(front+y*128+x)*4;return Color.FromArgb(pixels[i],pixels[i+1],pixels[i+2]);};
            Check(at(2,2).R>240&&at(13,2).G>240&&at(2,13).B>240&&at(13,13).R>240&&at(13,13).B>240,"Four corners remain in the selected face orientation");
            var data=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
            var parts=(Dictionary<string,object>)data["parts"];
            Check(parts.Count==6&&((Dictionary<string,object>)parts["torso"]).Count==1,"Unobserved faces remain open for AI");
            Tree(form).OfType<Button>().Single(b=>b.Text=="移除当前面").PerformClick();Check(!save.Enabled,"Removing the last face clears the template");
        }
    }
    static void CheckArchive(string root,Type atlas,string sample){
        string path=Path.Combine(root,"skin.blockskin.zip");
        Action<string,string> write=delegate(string name,string text){
            using(var stream=File.Open(path,FileMode.Open,FileAccess.ReadWrite))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Update))
            using(var output=new StreamWriter(zip.CreateEntry(name).Open()))
                output.Write(text);
        };
        Action fresh=delegate{
            using(var file=File.Create(path))using(var archive=new ZipArchive(file,ZipArchiveMode.Create)){}
        };
        Action reject=delegate{
            try{Call(atlas,null,"Open",path);}
            catch(TargetInvocationException ex){if(ex.InnerException is InvalidDataException)return;throw;}
            throw new Exception("Invalid skin ZIP accepted");
        };
        fresh();write("作品/海港信使.blockskin",sample);
        object zipped=Call(atlas,null,"Open",path);
        Check(((byte[])atlas.GetField("Pixels",Flags).GetValue(zipped)).SequenceEqual((byte[])atlas.GetField("Pixels",Flags).GetValue(Parse(sample))),"ZIP returns the original skin pixels");
        write("second.blockskin",sample);reject();
        fresh();write("作品/海港信使.JSON",sample);
        var jsonSkin=Call(atlas,null,"Open",path);
        Check(((byte[])atlas.GetField("Pixels",Flags).GetValue(jsonSkin)).SequenceEqual((byte[])atlas.GetField("Pixels",Flags).GetValue(zipped)),"A single JSON attachment in a ZIP imports the same pixels");
        write("second.json",sample);reject();
        fresh();write("note.txt","a plain document");reject();
        fresh();write("too-large.blockskin",new String('x',192*1024+1));reject();
    }
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    delegate bool Visit(IntPtr window,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread,Visit visit,IntPtr arg);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr dialog,int id);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr handle,uint command);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr handle,uint message,IntPtr wParam,IntPtr lParam);
    static void ChooseDraftAnswer(Form form,Action launch,int answer){
        bool answered=false;
        using(var timer=new Timer{Interval=50}){
            timer.Tick+=delegate{
                EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr dialog,IntPtr arg){
                    if(GetWindow(dialog,4)!=form.Handle)return true;
                    IntPtr button=GetDlgItem(dialog,answer);
                    if(button==IntPtr.Zero)return true;
                    answered=PostMessage(button,0xf5,IntPtr.Zero,IntPtr.Zero);
                    if(answered)timer.Stop();
                    return !answered;
                },IntPtr.Zero);
            };
            timer.Start();launch();
        }
        Check(answered,"New blank work must ask about existing edits (response "+answer+", "+form.Text+")");
    }
    static void CheckBlankWork(string root,string template){
        Directory.CreateDirectory(root);
        Type studio=asm.GetType("StudioForm",true),atlas=asm.GetType("SkinAtlas",true),view=asm.GetType("SkinView",true);
        string selection=Path.Combine(root,"Skins","skin-selection.v1.json");
        Func<Form> open=delegate{
            var form=(Form)Activator.CreateInstance(studio,Flags,null,new object[]{root,template,(Action)delegate{}},null);
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-16000,-16000);
            form.Show();Application.DoEvents();return form;
        };
        Func<Form,object> document=f=>studio.GetField("doc",Flags).GetValue(f);
        Func<object,byte[]> pixels=d=>(byte[])atlas.GetField("Pixels",Flags).GetValue(d);
        Func<int> count=delegate{string path=Path.Combine(root,"StudioLibrary");return Directory.Exists(path)?Directory.GetFiles(path,"*.work").Length:0;};
        using(var form=open()){
            object clean=document(form);byte[] reference=(byte[])pixels(clean).Clone();
            Check(reference.Length==64*64*4 && count()==0 && !File.Exists(selection),"Blank skin on first open, unsaved and unworn");
            var faces=new Dictionary<int,byte>();
            for(int p=0;p<4096;p++){
                int offset=p*4;
                if(!(bool)Call(view,null,"IsBase",p,64)){
                    Check(reference.Skip(offset).Take(4).All(v=>v==0),"Overlay and unused UV must be clear");continue;
                }
                byte gray=reference[offset];int face=(int)Call(view,null,"FaceIndex",p,64);
                Check(gray==reference[offset+1]&&gray==reference[offset+2]&&reference[offset+3]==255,"Neutral opaque base");
                if(faces.ContainsKey(face))Check(faces[face]==gray,"Each blank face must be uniform");
                faces[face]=gray;
            }
            Check(faces.Count==36,"Gray template covers all six cuboids");
            var file=(ToolStripMenuItem)form.MainMenuStrip.Items[0];
            var fresh=file.DropDownItems.OfType<ToolStripMenuItem>().Single(i=>i.ShortcutKeys==(Keys.Control|Keys.N));
            Check(fresh.Text=="从灰模新建","Ctrl+N creates a gray skin");
            var button=Tree(form).OfType<Button>().Single(b=>b.Text==fresh.Text);
            var size=form.ClientSize;
            foreach(int width in new[]{430,890,1100}){
                using(var g=form.CreateGraphics())form.ClientSize=new Size((int)Math.Ceiling(width*g.DpiX/96),size.Height);
                var tabs=Tree(form).OfType<TabControl>().Single(c=>c.Name=="CompactWorkspace");
                if(tabs.Visible)tabs.SelectedIndex=0;
                Application.DoEvents();var bounds=button.RectangleToScreen(button.ClientRectangle);
                Check(button.Visible&&bounds.Width>0,"Visible gray model button at "+width);
                for(Control parent=button.Parent;parent!=null;parent=parent.Parent)
                    Check(parent.RectangleToScreen(parent.ClientRectangle).Contains(bounds),"Clipped gray model button at "+width);
                using(var g=button.CreateGraphics())
                    Check(button.ClientSize.Width>=TextRenderer.MeasureText(g,button.Text,button.Font,Size.Empty,TextFormatFlags.NoPadding).Width,"Truncated gray model button at "+width);
                if(width!=890)Screenshot(form,Path.Combine(root,"gray-"+width+".png"));
            }
            file.DropDownItems.OfType<ToolStripMenuItem>().Single(i=>i.Text=="从基础皮肤新建").PerformClick();
            Check(!pixels(document(form)).SequenceEqual(reference),"Original colored starter remains available");
            var shortcut=Message.Create(form.Handle,0x100,(IntPtr)Keys.N,IntPtr.Zero);
            Check((bool)Call(studio,form,"ProcessCmdKey",shortcut,Keys.Control|Keys.N) && pixels(document(form)).SequenceEqual(reference),"Ctrl+N starts a fresh blank");
            Control canvas=Tree(form).Single(c=>c.Name=="FaceCanvas");
            Type surface=canvas.GetType();int cell=(int)surface.GetProperty("Cell",Flags).GetValue(canvas,null);
            Point origin=(Point)surface.GetProperty("Origin",Flags).GetValue(canvas,null);
            var mouse=new MouseEventArgs(MouseButtons.Left,1,origin.X+cell/2,origin.Y+cell/2,0);
            var locatorStage=Tree(form).Single(c=>c.Name=="ModelPreview");
            var marker=locatorStage.GetType().GetField("indicated",Flags);
            var move=new MouseEventArgs(MouseButtons.None,0,mouse.X,mouse.Y,0);
            Call(surface,canvas,"OnMouseMove",move);
            int p0=(int)marker.GetValue(locatorStage);
            Check(p0>=0 && (bool)Call(view,null,"IsBase",p0,64),"Canvas marker must target the base UV");
            var locatorLayer=(ComboBox)Tree(form).Single(c=>c.Name=="SkinLayer");
            locatorLayer.SelectedIndex=2;
            Call(surface,canvas,"OnMouseMove",move);
            Check((int)marker.GetValue(locatorStage)==p0,"Outer and base locator disagree");
            Call(surface,canvas,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,-1,0,0));
            Check((int)marker.GetValue(locatorStage)==-1 && pixels(document(form)).SequenceEqual(reference),"Hover changed pixels or left stale locator");
            locatorLayer.SelectedIndex=0;
            Call(studio,form,"ColorChanged",Color.MediumVioletRed);Call(surface,canvas,"OnMouseDown",mouse);Call(surface,canvas,"OnMouseUp",mouse);
            object painted=document(form);Check(!pixels(painted).SequenceEqual(reference),"Can paint on blank");
            Check((bool)atlas.GetField("Dirty",Flags).GetValue(painted)&&!(bool)atlas.GetProperty("Editing",Flags).GetValue(painted,null),"A completed brush stroke produces an unsaved draft");
            ChooseDraftAnswer(form,button.PerformClick,2);
            Check(document(form)==painted&&count()==0&&!File.Exists(selection),"Cancel new work preserves painting");
            ChooseDraftAnswer(form,button.PerformClick,6);
            Check(count()==1 && pixels(document(form)).SequenceEqual(reference)&&!File.Exists(selection),"Save before new work preserves the previous painting without applying it");
            var saved=Directory.GetFiles(Path.Combine(root,"StudioLibrary"),"*.work").Single();
            byte[] previous=File.ReadAllBytes(saved);
            Tree(form).OfType<RadioButton>().Single(r=>r.Text=="女性").PerformClick();
            ChooseDraftAnswer(form,button.PerformClick,7);
            Check(count()==1 && File.ReadAllBytes(saved).SequenceEqual(previous),"Discard does not overwrite any saved skin");
            Tree(form).OfType<RadioButton>().Single(r=>r.Text=="女性").PerformClick();
            Tree(form).OfType<Button>().Single(b=>b.Name=="FineDetail").PerformClick();
            Check(pixels(document(form)).Length==128*128*4,"Fine-edit the blank");
            SaveAndWear(form);
            Check(count()==2&&File.ReadAllBytes(saved).SequenceEqual(previous),"Save and wear a new library work");
            var worn=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(selection));
            byte[] wornBytes=(byte[])Call(atlas,null,"Decode",Convert.FromBase64String((string)worn["pngBase64"]));
            Check(wornBytes.SequenceEqual((byte[])Call(view,null,"Fitted",pixels(document(form)))),"Worn blank matches preview texture");
            byte[] tracked=File.ReadAllBytes(selection);
            var room=Tree(form).Single(c=>c.Name=="PreviewColumn");
            var layer=(ComboBox)Tree(form).Single(c=>c.Name=="SkinLayer");
            layer.SelectedIndex=2;
            Tree(form).OfType<Button>().Single(b=>b.Text=="橡皮").PerformClick();
            Tree(room).OfType<Button>().Single(b=>b.Text=="展开接缝").PerformClick();
            Tree(room).OfType<Button>().Single(b=>b.Text=="摆姿势").PerformClick();
            Tree(room).OfType<Button>().Single(b=>b.Text=="裤子").PerformClick();
            var mask=(List<int>)room.GetType().GetField("mask",Flags).GetValue(room);
            var highlight=(CheckBox)room.GetType().GetField("highlight",Flags).GetValue(room);
            Check(highlight.Checked&&mask.Any(p=>p>=4096),"Exercise an active 128-only highlight");
            button.PerformClick();Check(File.ReadAllBytes(selection).SequenceEqual(tracked),"New work does not replace worn skin");
            var stage=Tree(room).Single(c=>c.Name=="ModelPreview");
            Check(pixels(document(form)).SequenceEqual(reference)&&!highlight.Checked&&mask.Count==0&&
                !(bool)stage.GetType().GetProperty("Posing",Flags).GetValue(stage,null)&&
                !(bool)stage.GetType().GetProperty("PoseChanged",Flags).GetValue(stage,null)&&
                surface.GetField("Tool",Flags).GetValue(canvas).ToString()=="Pencil"&&layer.SelectedIndex==0,
                "Fresh work resets pose, brush and layer and clears the 128-pixel selection");
            using(var reopened=open())Check(pixels(document(reopened)).Length==128*128*4 &&
                (string)atlas.GetField("Id",Flags).GetValue(document(reopened))==(string)worn["sourceWork"] &&
                (string)atlas.GetField("BodyProfile",Flags).GetValue(document(reopened))=="soft125","Reopen the worn fine skin instead of replacing it with a blank");
        }
        Console.WriteLine("PASS fresh gray model, transparent outer layer, visible creation, drawing, dirty prompt choices, save/wear/reopen, and fine resolution.");
    }
    static void Reject(string text){try{Parse(text);}catch(TargetInvocationException){return;}throw new Exception("Bad input unexpectedly accepted");}
    static void CheckInvalidFile(Type atlas,string file,string contents,string expected){
        File.WriteAllText(file,contents);
        try{Call(atlas,null,"Open",file);}
        catch(TargetInvocationException ex){
            Check(ex.InnerException is InvalidDataException && ex.InnerException.Message.Contains(expected),"File feedback: "+ex.InnerException.Message);
            return;
        }
        throw new Exception("Malformed attachment was accepted");
    }
    static void CheckJsonExport(Type atlas,object skin,string file,string expectedFormat){
        var parser=asm.GetType("BlockSkin",true);
        Call(parser,null,"ExportJson",skin,file);
        var record=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
        Check((string)record["format"]==expectedFormat,"JSON representation "+expectedFormat);
        var imported=Call(atlas,null,"Open",file);
        Check(((byte[])atlas.GetField("Pixels",Flags).GetValue(skin)).SequenceEqual((byte[])atlas.GetField("Pixels",Flags).GetValue(imported)),"Exact RGBA round trip");
        foreach(string field in new[]{"Name","Size","BodyProfile"})
            Check(Object.Equals(atlas.GetField(field,Flags).GetValue(skin),atlas.GetField(field,Flags).GetValue(imported)),"Round trip "+field);
    }
    static void CheckUpgradeBackup(Type atlas,string root,string template){
        Type backup=asm.GetType("ProfileBackup",true);
        string library=Path.Combine(root,"StudioLibrary"),selection=Path.Combine("Skins","skin-selection.v1.json");
        string folders=Path.Combine(root,"Backups"),marker=Path.Combine(root,"studio-profile-version.txt");
        string[] records=Directory.GetFiles(library).Select(p=>Path.Combine("StudioLibrary",Path.GetFileName(p))).Concat(new[]{selection}).ToArray();
        Call(backup,null,"Prepare",root,new Version(0,6,8),true);
        string snapshot=Directory.GetDirectories(folders).Single();
        string restored=Path.Combine(root,"recovered-profile");
        foreach(string relative in records){
            string copy=Path.Combine(snapshot,relative),target=Path.Combine(restored,relative);
            Check(File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(Path.Combine(root,relative))),"Backup preserves "+relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(copy,target);
        }
        var chosen=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(restored,selection)));
        var studio=asm.GetType("StudioForm",true);
        using(var form=(Form)Activator.CreateInstance(studio,Flags,null,new object[]{restored,template,(Action)delegate{}},null)){
            var doc=studio.GetField("doc",Flags).GetValue(form);
            Check((string)atlas.GetField("Id",Flags).GetValue(doc)==(string)chosen["sourceWork"],"Recovered library opens the editable worn work");
        }
        Call(backup,null,"Prepare",root,new Version(0,6,8),false);
        Check(Directory.GetDirectories(folders).Length==1,"Same portable version does not duplicate a backup");
        using(File.Open(Path.Combine(root,selection),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            bool failed=false;
            try{Call(backup,null,"Prepare",root,new Version(0,6,9),false);}
            catch(TargetInvocationException ex){failed=ex.InnerException is IOException;}
            Check(failed&&File.ReadAllText(marker)=="0.6.8"&&Directory.GetDirectories(folders).Length==1,"Incomplete backup cannot advance the version or replace a good backup");
        }
        Call(backup,null,"Prepare",root,new Version(0,6,9),false);
        Check(File.ReadAllText(marker)=="0.6.9"&&Directory.GetDirectories(folders).Length==2,"Retry the portable backup after unlocking the file");
    }
    static void CheckHandbook(Form studio,string root){
        var manual=studio.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(m=>m.Text=="创作手册");
        Check(!manual.HasDropDownItems && manual.ShortcutKeys==Keys.F1,"The handbook opens directly with one menu item or F1");
        bool opened=false;
        using(var timer=new Timer{Interval=100}){
            timer.Tick+=delegate{
                var guide=Application.OpenForms.Cast<Form>().SingleOrDefault(f=>f.GetType().Name=="CreatorGuide");
                if(guide==null)return;
                timer.Stop();
                try{
                    var actions=Tree(guide).OfType<Button>().ToArray();
                    Check(actions.Length==2 && ((Button)guide.AcceptButton).Text=="复制提示词" && ((Button)guide.CancelButton).Text=="关闭","One creation action and a close button");
                    Check(Tree(guide).OfType<Label>().Any(l=>l.Text.Contains(".json")),"Handbook names the returned file");
                    Screenshot(guide,Path.Combine(root,"creator-handbook.png"));
                    opened=true;
                }finally{guide.Close();}
            };
            timer.Start();
            var f1=Message.Create(studio.Handle,0x0100,(IntPtr)Keys.F1,IntPtr.Zero);
            Check(studio.PreProcessMessage(ref f1) && opened,"F1 opens the visible handbook");
        }
    }
    static void CheckSettings(string folder,string root,string template,string selection,object work){
        Type atlas=asm.GetType("SkinAtlas",true),settingsType=asm.GetType("SettingsForm",true);
        byte[] basePixels=(byte[])atlas.GetField("Pixels",Flags).GetValue(Call(atlas,null,"Open",template));
        byte[] original=(byte[])atlas.GetField("Pixels",Flags).GetValue(work);
        // A translucent overlay visibly darkens the outfit if a baked selection is composed twice.
        int cell=(int)Call(asm.GetType("SkinView",true),null,"FacePixel",1,0,true,128)*4;
        original[cell]=231;original[cell+1]=47;original[cell+2]=71;original[cell+3]=128;
        byte[] fitted=(byte[])Call(asm.GetType("SkinView",true),null,"Fitted",original);
        var storeType=asm.GetType("LibraryStore",true);
        object store=Activator.CreateInstance(storeType,Flags,null,new object[]{root},null);
        Action<string> wear=delegate(string body){
            Call(storeType,store,"Call","apply",new Dictionary<string,object>{{"pixels",Convert.ToBase64String(fitted)},{"bodyProfile",body}});
        };
        Func<string,byte[]> readWorn=delegate(string file){
            var saved=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
            return (byte[])Call(atlas,null,"Decode",Convert.FromBase64String((string)saved["pngBase64"]));
        };
        byte[] initial=readWorn(selection);
        string originalId=(string)json.Deserialize<Dictionary<string,object>>(File.ReadAllText(selection))["sourceWork"];
        string[] originals=Directory.GetFiles(Path.Combine(root,"StudioLibrary"),"*.work");
        var originalBytes=originals.ToDictionary(f=>f,f=>File.ReadAllBytes(f));
        using(var form=(Form)Activator.CreateInstance(settingsType,Flags,null,new object[]{folder,root,(Action)delegate{}},null)){
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-16000,-16000);
            form.Show();Application.DoEvents();
            Control model=Tree(form).First(c=>c.AccessibleName=="当前桌宠外观");
            Action<byte[],string> expect=delegate(byte[] pixels,string body){
                var end=DateTime.UtcNow.AddSeconds(3);
                while(true){
                    Application.DoEvents();
                    var worn=(byte[])model.GetType().GetField("texture",Flags).GetValue(model);
                    var profile=(string)model.GetType().GetField("BodyProfile",Flags).GetValue(model);
                    if(worn.SequenceEqual(pixels)&&profile==body)return;
                    Check(DateTime.UtcNow<end,"Settings differs from current wear: "+body);
                    System.Threading.Thread.Sleep(20);
                }
            };
            expect(initial,"soft125");
            wear("full2");expect(fitted,"soft125");
            wear(null);expect(fitted,null);
            File.WriteAllText(selection,"{}");
            Call(settingsType,form,"RefreshWorn");expect(fitted,null);
            Call(storeType,store,"Call","restore",new Dictionary<string,object>());expect(basePixels,null);
            wear("soft15");expect(fitted,"soft125");
            File.Delete(selection);expect(basePixels,null);
            bool clicked=false;
            form.BeginInvoke(new Action(delegate{
                var shelf=Application.OpenForms.Cast<Form>().SingleOrDefault(f=>f.GetType().Name=="LibraryForm");
                if(shelf==null)return;
                try{
                    var list=(ListView)Tree(shelf).Single(c=>c.Name=="SavedWorks");
                    var item=list.Items.Cast<ListViewItem>().Single(i=>(string)i.Tag==originalId);
                    item.Selected=true;
                    ((Button)shelf.AcceptButton).PerformClick();
                    clicked=shelf.DialogResult==DialogResult.OK;
                }finally{if(!clicked)shelf.Close();}
            }));
            ((Button)Tree(form).Single(c=>c.Name=="ChooseOutfit")).PerformClick();
            Check(clicked,"Settings library selection");
            expect(initial,"soft125");
            Check(readWorn(selection).SequenceEqual(initial),"Quick wear changed pixels");
            Check(Directory.GetFiles(Path.Combine(root,"StudioLibrary"),"*.work").Length==originals.Length &&
                originals.All(f=>File.ReadAllBytes(f).SequenceEqual(originalBytes[f])),"Quick wear modified library");
        }
    }
    // Keep this path compatible with 0.6.9. Hold the native preview at the
    // same physical dimensions even if the studio layout or system DPI changes.
    static void MeasurePreview(string root,string template){
        var window=asm.GetType("StudioForm",true);
        using(var form=(Form)Activator.CreateInstance(window,Flags,null,new object[]{root,template,(Action)delegate{}},null)){
            form.StartPosition=FormStartPosition.Manual;
            form.Location=new Point(-16000,-16000);form.ShowInTaskbar=false;
            form.Show();Application.DoEvents();
            Call(window,form,"Use",Call(asm.GetType("SkinAtlas",true),null,"Open",template));
            var model=Tree(form).Single(c=>c.Name=="ModelPreview");
            model.Dock=DockStyle.None;model.Anchor=AnchorStyles.Left|AnchorStyles.Top;
            var size=new Size(506,482);model.Size=size;Application.DoEvents();
            Check(model.Size==size,"Cannot set reference preview size");
            var allocations=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread");
            var times=new double[140];
            var clock=new System.Diagnostics.Stopwatch();
            using(var bmp=new Bitmap(size.Width,size.Height)){
                Action<double> draw=delegate(double yaw){
                    Call(model.GetType(),model,"SetAngle",yaw);
                    model.DrawToBitmap(bmp,model.ClientRectangle);
                };
                for(int i=0;i<10;i++)draw(.3+i*.02);
                GC.Collect();GC.WaitForPendingFinalizers();
                int gc=GC.CollectionCount(2);
                long start=allocations==null?0:(long)allocations.Invoke(null,null);
                for(int i=0;i<times.Length;i++){
                    clock.Restart();draw(i*Math.PI/70);
                    times[i]=clock.Elapsed.TotalMilliseconds;
                }
                long bytes=allocations==null?-1:((long)allocations.Invoke(null,null)-start)/times.Length;
                Array.Sort(times);
                Console.WriteLine("506x482 140 frames, median {0:F2} ms, p95 {1:F2} ms, max {2:F2} ms, GC2 {3}, bytes/frame {4}",
                    times[70],times[133],times.Last(),GC.CollectionCount(2)-gc,bytes);
            }
            using(var sha=System.Security.Cryptography.SHA256.Create())
            using(var bytes=new MemoryStream()){
                var raster=(Bitmap)model.GetType().GetField("render",Flags).GetValue(model);
                raster.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);
                var hits=(short[])model.GetType().GetField("hits",Flags).GetValue(model);
                var uv=new byte[hits.Length*2];Buffer.BlockCopy(hits,0,uv,0,uv.Length);
                Console.WriteLine("PNG {0} UV {1}",Convert.ToBase64String(sha.ComputeHash(bytes.ToArray())),
                    Convert.ToBase64String(sha.ComputeHash(uv)));
            }
        }
    }

    [STAThread] static int Main(string[] args){
        try{
            SetProcessDpiAwarenessContext((IntPtr)(-4));Application.EnableVisualStyles();
            asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));var root=Path.GetFullPath(args[1]);var template=Path.GetFullPath(args[2]);
            if(Directory.Exists(root))throw new IOException("Fresh test directory required");
            Directory.CreateDirectory(root);
            if(args.Length==4 && args[3]=="--measure-preview"){MeasurePreview(root,template);return 0;}
            CheckReference(root);
            CheckBlankWork(Path.Combine(root,"blank-profile"),template);
            var parser=asm.GetType("BlockSkin",true);var atlas=asm.GetType("SkinAtlas",true);var type=asm.GetType("StudioForm",true);
            string text=(string)Call(parser,null,"Embedded","CreatorSample");
            CheckArchive(root,atlas,text);
            string brief=(string)Call(parser,null,"Embedded","CreatorGuide");
            Check(brief.Contains("soft125") && brief.Contains("角色名.json") && brief.Contains("36 面"),"Embedded file and drawing instructions");
            string fence="```json";
            int start=brief.IndexOf(fence,StringComparison.Ordinal);
            int end=brief.IndexOf("```",start+fence.Length,StringComparison.Ordinal);
            Check(start>=0 && end>start,"Embedded syntax example");
            string file=Path.Combine(root,"AI 皮肤.json");
            File.WriteAllText(file,brief.Substring(start+fence.Length,end-start-fence.Length).Trim());
            var syntax=Call(atlas,null,"Open",file);
            Check((string)atlas.GetField("Name",Flags).GetValue(syntax)=="语法示例","The public AI brief includes one valid minimal example");
            CheckInvalidFile(atlas,file,"{}","皮肤标记");
            CheckInvalidFile(atlas,file,text.Replace("HHHHHHHH/KKHHHHKK","HHHHHHHH/KKHH"),"head.front 第 2 行实际 4 格，需要 8 格");
            CheckInvalidFile(atlas,file,text.Replace("HHHHHHHH/KKHHHHKK","HHHHHHHH"),"head.front 实际 7 行，需要 8 行");
            File.WriteAllText(file,text);
            var example=Parse(text);
            string export=Path.Combine(root,"导出作品.json");
            CheckJsonExport(atlas,example,export,"blockskin");
            Check((string)atlas.GetField("BodyProfile",Flags).GetValue(example)=="soft125","New female profile");
            Reject(text.Replace("HHHHHHHH/KKHHHHKK","HH/KKHHHHKK"));Reject(text.Replace("#433954","C:/bad"));Reject(text.Replace("soft125","unknown"));
            foreach(string old in new[]{"soft15","full2"}){
                var restored=Parse(text.Replace("soft125",old));
                var data=(Dictionary<string,object>)Call(atlas,restored,"Project");
                Check((string)data["bodyProfile"]=="soft125","Round-trip of legacy "+old);
            }
            var shape=asm.GetType("Blockmate.Shared.ClothingProfile",true);
            Check((double)Call(shape,null,"Depth",2,5,2d)==1.25,"Max model relief");
            Check((double)Call(shape,null,"Depth",2,5,-2d)==0 && (double)Call(shape,null,"Depth",2,0,2d)==0,"Back and collar anchors");
            Reject(text.Replace("\"head\"","\"xyz\""));Reject(text.Replace("WWFFFFWW/","WWFFFFW./"));Reject(text.Replace("\"size\": 64","\"size\": 68"));
            var map=json.Deserialize<Dictionary<string,object>>(text);
            map["size"]=128;var parts=(Dictionary<string,object>)map["parts"];
            foreach(var part in parts.Values){var item=(Dictionary<string,object>)part;foreach(var key in item.Keys.ToArray()){if(key!="fill")item.Remove(key);}}
            var head=(Dictionary<string,object>)parts["head"];head["back"]="J";head["outer"]=new Dictionary<string,object>{{"front","W"},{"top","."}};
            var texture=Parse(json.Serialize(map));var bytes=(byte[])atlas.GetField("Pixels",Flags).GetValue(texture);
            CheckJsonExport(atlas,texture,export,"blockskin");
            var view=asm.GetType("SkinView",true);
            for(int p=0;p<128*128;p++)if((bool)Call(view,null,"IsBase",p,128))Check(bytes[4*p+3]==255,"Opaque base");
            int pos=(int)Call(view,null,"FacePixel",0,4,true,128);Check(bytes[4*pos+3]==0,"Upper transparent");
            pos=(int)Call(view,null,"FacePixel",0,0,true,128);Check(bytes[4*pos]==255&&bytes[4*pos+3]==255,"Upper white");
            string selection=Path.Combine(root,"Skins","skin-selection.v1.json");
            using(var form=(Form)Activator.CreateInstance(type,Flags,null,new object[]{root,template,(Action)delegate{}},null)){
                form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-16000,-16000);
                form.Show();Application.DoEvents();
                CheckHandbook(form,root);
                Call(type,form,"Receive",Call(atlas,null,"Open",file),false);
                Check(!File.Exists(selection),"Previewing a downloaded JSON preserves the worn skin");
                Tree(form).OfType<Button>().Single(b=>b.Text=="保存新作品并穿上").PerformClick();
                Call(type,form,"Receive",Call(atlas,null,"Open",file),true);
                Check(Directory.GetFiles(Path.Combine(root,"StudioLibrary"),"*.work").Length==1,"Reapplying created duplicates");
                var worn=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(selection));
                Check((string)worn["bodyProfile"]=="soft125","Wear record");
                var options=Tree(form).OfType<RadioButton>().Where(r=>r.Appearance==Appearance.Button).ToArray();
                Check(options.Count(r=>r.Text=="男性"||r.Text=="女性")==2,"Missing or duplicated preview profile option");
                var male=options.Single(r=>r.Text=="男性");
                var female=options.Single(r=>r.Text=="女性");
                Check(!form.MainMenuStrip.Items.Cast<ToolStripItem>().Any(i=>i.Text.StartsWith("角色")),"Duplicate profile menu");
                var tabs=(TabControl)Tree(form).Single(c=>c.Name=="CompactWorkspace");
                if(tabs.Visible){tabs.SelectedIndex=1;Application.DoEvents();}
                var undoButton=Tree(form).OfType<Button>().Single(b=>b.Text=="撤销");
                var redoButton=Tree(form).OfType<Button>().Single(b=>b.Text=="重做");
                CheckProfile(form,male,female,true,"Imported female work");
                Call(type,form,"Receive",Call(atlas,null,"Open",template),false);
                CheckProfile(form,male,female,false,"Opened classic work");
                undoButton.PerformClick();CheckProfile(form,male,female,true,"Undo import");
                redoButton.PerformClick();CheckProfile(form,male,female,false,"Redo import");
                undoButton.PerformClick();
                male.PerformClick();CheckProfile(form,male,female,false,"Select male");
                female.PerformClick();CheckProfile(form,male,female,true,"Select female");
                female.PerformClick();
                undoButton.PerformClick();CheckProfile(form,male,female,false,"Undo after clicking active option");
                redoButton.PerformClick();CheckProfile(form,male,female,true,"Redo profile");
                Check(female.Focus(),"Focus female option");
                var left=Message.Create(female.Handle,0x0100,(IntPtr)Keys.Left,IntPtr.Zero);
                Check(female.PreProcessMessage(ref left)&&male.Focused,"Arrow left focuses male");
                CheckProfile(form,male,female,false,"Arrow left selects male");
                var right=Message.Create(male.Handle,0x0100,(IntPtr)Keys.Right,IntPtr.Zero);
                Check(male.PreProcessMessage(ref right)&&female.Focused,"Arrow right focuses female");
                CheckProfile(form,male,female,true,"Arrow right selects female");
                foreach(int width in new[]{800,630,1100,430,890,748,747,850}){
                    using(var g=form.CreateGraphics()){
                        float dpi=g.DpiX/96;
                        if(width==430)form.Size=form.MinimumSize;
                        else form.ClientSize=new Size((int)Math.Ceiling(width*dpi),(int)(630*dpi));
                    }
                    Application.DoEvents();
                    Check(tabs.Visible==(width<890),"Responsive mode at "+width);
                    if(width==800 && tabs.SelectedIndex==0)
                        Check(Tree(form).Single(c=>c.Name=="ModelPreview").Visible,"Missing preview on first resize");
                    if(tabs.Visible)for(int i=0;i<3;i++){
                        tabs.SelectedIndex=i;Application.DoEvents();var child=tabs.TabPages[i].Controls[0];
                        Check(child.Visible&&child.ClientSize.Width>150&&child.ClientSize.Height>120,"Narrow panel "+i);
                    }
                    if(tabs.Visible){
                        tabs.SelectedIndex=0;Application.DoEvents();
                        var model=Tree(form).Single(c=>c.Name=="ModelPreview");
                        var faceCanvas=Tree(form).Single(c=>c.Name=="FaceCanvas");
                        Check(faceCanvas.Visible && model.Visible==(width>=748),"Paired layout at "+width);
                        if(model.Visible)
                            Check(faceCanvas.PointToScreen(new Point(faceCanvas.Width,0)).X<=model.PointToScreen(Point.Empty).X,"Preview overlaps drawing");
                        ((Button)Tree(form).Single(c=>c.Name=="BrushColor")).PerformClick();
                        Application.DoEvents();Check(tabs.SelectedIndex==2,"Open palette via brush color");
                        ((Button)Tree(form).Single(c=>c.Name=="BackToDrawing")).PerformClick();
                        Application.DoEvents();Check(tabs.SelectedIndex==0 && faceCanvas.Visible,"Return to drawing");
                        CheckProfile(form,male,female,true,"Profile lost after palette visit");
                    }
                    Check(Tree(form).Any(c=>c.Visible&&c is Button&&c.Text.Contains("穿上")),"Wear button clipped");
                    if(tabs.Visible){tabs.SelectedIndex=1;Application.DoEvents();}
                    CheckProfileLayout(form,male,female);
                    male.PerformClick();CheckProfile(form,male,female,false,"Male at "+width);
                    female.PerformClick();CheckProfile(form,male,female,true,"Female at "+width);
                    if(width!=850)
                        Screenshot(form,Path.Combine(root,"preview-"+width+".png"));
                }
                male.PerformClick();SaveAndWear(form);
                worn=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(selection));
                Check(!worn.ContainsKey("bodyProfile")&&worn["sourceWork"]!=null,"Classic save and wear");
            }
            foreach(bool expectFemale in new[]{false,true}){
                using(var reopened=(Form)Activator.CreateInstance(type,Flags,null,new object[]{root,template,(Action)delegate{}},null)){
                    reopened.ShowInTaskbar=false;reopened.StartPosition=FormStartPosition.Manual;reopened.Location=new Point(-16000,-16000);
                    reopened.Show();Application.DoEvents();
                    var tabs=(TabControl)Tree(reopened).Single(c=>c.Name=="CompactWorkspace");
                    if(tabs.Visible){tabs.SelectedIndex=1;Application.DoEvents();}
                    var male=Tree(reopened).OfType<RadioButton>().Single(r=>r.Text=="男性");
                    var female=Tree(reopened).OfType<RadioButton>().Single(r=>r.Text=="女性");
                    CheckProfile(reopened,male,female,expectFemale,"Reopened saved work");
                    var doc=type.GetField("doc",Flags).GetValue(reopened);
                    var worn=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(selection));
                    Check((string)atlas.GetField("Id",Flags).GetValue(doc)==(string)worn["sourceWork"],"Reopened editable original");
                    if(!expectFemale){
                        female.PerformClick();SaveAndWear(reopened);
                        var updated=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(selection));
                        Check((string)updated["bodyProfile"]=="soft125"&&(string)updated["sourceWork"]==(string)worn["sourceWork"],"Female save and wear");
                    }
                }
            }
            CheckUpgradeBackup(atlas,root,template);
            int detail=(int)Call(view,null,"FacePixel",0,0,true,128)*4;
            bytes[detail+3]=127;
            CheckJsonExport(atlas,texture,export,"skinstudio");
            bytes[detail+3]=255;
            int shades=0;
            for(int p=0;p<128*128&&shades<70;p++)if((bool)Call(view,null,"IsBase",p,128)){bytes[p*4]=(byte)shades++;}
            CheckJsonExport(atlas,texture,export,"skinstudio");
            CheckSettings(Path.GetDirectoryName(Path.GetFullPath(args[0])),root,template,selection,texture);
            Console.WriteLine("PASS share JSON exact RGBA/name/profile for 64/128 pixels, overlays, translucency and over 62 colors.");
            Console.WriteLine("PASS recover library and current wear, preserve last backup on failure, retry, and skip repeat portable launches.");
            Console.WriteLine("PASS F1 handbook and JSON file import, preview, save, wear, and ZIP compatibility.");
            Console.WriteLine("PASS native embedded guide/sample, 64/128 faces, malformed files, local save+wear+repeat.");
            Console.WriteLine("PASS reference sampling, corner order, undo, empty and partial selections, UV orientation and single-skin ZIP exchange.");
            Console.WriteLine("PASS preview header clicks and arrow keys, undo/redo, switching works, save/wear/reopen both profiles, palette return, minimum and widths 630/747/748/800/850/890/1100, and unclipped header text.");
            Console.WriteLine("PASS quick wear leaves source files intact, live settings banner follows 64/128 skins, translucent overlays, classic/soft125 and both legacy profiles, restore and missing selection.");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
