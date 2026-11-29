using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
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
    static object Parse(string text){return Call(asm.GetType("BlockSkin",true),null,"Parse",text);}
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    static void Reject(string text){try{Parse(text);}catch(TargetInvocationException){return;}throw new Exception("Bad input unexpectedly accepted");}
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
            expect(initial,"soft15");
            wear("full2");expect(fitted,"full2");
            wear(null);expect(fitted,null);
            File.WriteAllText(selection,"{}");
            Call(settingsType,form,"RefreshWorn");expect(fitted,null);
            Call(storeType,store,"Call","restore",new Dictionary<string,object>());expect(basePixels,null);
            wear("soft15");expect(fitted,"soft15");
            File.Delete(selection);expect(basePixels,null);
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            SetProcessDpiAwarenessContext((IntPtr)(-4));Application.EnableVisualStyles();
            asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));var root=Path.GetFullPath(args[1]);var template=Path.GetFullPath(args[2]);
            if(Directory.Exists(root))throw new IOException("Fresh test directory required");
            Directory.CreateDirectory(root);
            var parser=asm.GetType("BlockSkin",true);var atlas=asm.GetType("SkinAtlas",true);var type=asm.GetType("StudioForm",true);
            string text=(string)Call(parser,null,"Embedded","CreatorSample");
            Check(((string)Call(parser,null,"Embedded","CreatorGuide")).Contains("soft15"),"Embedded guide");
            var example=Parse(text);
            Check((string)atlas.GetField("BodyProfile",Flags).GetValue(example)=="soft15","New female profile");
            Reject(text.Replace("HHHHHHHH/KKHHHHKK","HH/KKHHHHKK"));Reject(text.Replace("#433954","C:/bad"));Reject(text.Replace("soft15","unknown"));
            Reject(text.Replace("\"head\"","\"xyz\""));Reject(text.Replace("WWFFFFWW/","WWFFFFW./"));Reject(text.Replace("\"size\": 64","\"size\": 68"));
            var map=json.Deserialize<Dictionary<string,object>>(text);
            map["size"]=128;var parts=(Dictionary<string,object>)map["parts"];
            foreach(var part in parts.Values){var item=(Dictionary<string,object>)part;foreach(var key in item.Keys.ToArray()){if(key!="fill")item.Remove(key);}}
            var head=(Dictionary<string,object>)parts["head"];head["back"]="J";head["outer"]=new Dictionary<string,object>{{"front","W"},{"top","."}};
            var texture=Parse(json.Serialize(map));var bytes=(byte[])atlas.GetField("Pixels",Flags).GetValue(texture);
            var view=asm.GetType("SkinView",true);
            for(int p=0;p<128*128;p++)if((bool)Call(view,null,"IsBase",p,128))Check(bytes[4*p+3]==255,"Opaque base");
            int pos=(int)Call(view,null,"FacePixel",0,4,true,128);Check(bytes[4*pos+3]==0,"Upper transparent");
            pos=(int)Call(view,null,"FacePixel",0,0,true,128);Check(bytes[4*pos]==255&&bytes[4*pos+3]==255,"Upper white");
            string selection=Path.Combine(root,"Skins","skin-selection.v1.json");
            using(var form=(Form)Activator.CreateInstance(type,Flags,null,new object[]{root,template,(Action)delegate{}},null)){
                form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-16000,-16000);
                form.Show();Application.DoEvents();
                Action<bool> load=delegate(bool apply){Call(type,form,"Receive",Parse(text),apply);};
                load(true);load(true);
                Check(Directory.GetFiles(Path.Combine(root,"StudioLibrary"),"*.work").Length==1,"Reapplying created duplicates");
                var worn=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(selection));
                Check((string)worn["bodyProfile"]=="soft15","Wear record");
                var profiles=(ToolStripMenuItem)type.GetField("profiles",Flags).GetValue(form);
                Check(profiles.Text.Contains("女性"),"Female selection");
                ((ToolStripMenuItem)profiles.DropDownItems[0]).PerformClick();Check(profiles.Text.Contains("男性"),"Male switch");
                ((ToolStripMenuItem)profiles.DropDownItems[2]).PerformClick();Check(profiles.Text.Contains("旧款"),"Legacy switch");
                Call(type,form,"History",false);Check(profiles.Text.Contains("男性"),"Undo profile");
                int[] widths={630,1100,430,850};
                for(int pass=0;pass<widths.Length;pass++){
                    using(var g=form.CreateGraphics()){
                        float dpi=g.DpiX/96;
                        form.Size=new Size((int)(widths[pass]*dpi),(int)((pass==2?415:505)*dpi));
                    }
                    Application.DoEvents();
                    var tabs=(TabControl)Tree(form).First(x=>x.Name=="CompactWorkspace");
                    Check(tabs.Visible==(pass!=1),"Responsive mode");
                    if(pass!=1)for(int i=0;i<3;i++){
                        tabs.SelectedIndex=i;Application.DoEvents();var child=tabs.TabPages[i].Controls[0];
                        Check(child.Visible&&child.ClientSize.Width>150&&child.ClientSize.Height>120,"Narrow panel "+i);
                    }
                    Check(Tree(form).Any(c=>c.Visible&&c is Button&&c.Text.Contains("穿上")),"Wear button clipped");
                    if(pass==0){tabs.SelectedIndex=0;using(var b=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(b,form.ClientRectangle);b.Save(Path.Combine(root,"narrow.png"));}}
                }
            }
            CheckSettings(Path.GetDirectoryName(Path.GetFullPath(args[0])),root,template,selection,texture);
            using(var paste=(Form)Activator.CreateInstance(asm.GetType("PasteSkinDialog",true),true)){
                paste.ShowInTaskbar=false;paste.StartPosition=FormStartPosition.Manual;paste.Location=new Point(-16000,-16000);
                paste.Show();Application.DoEvents();var input=Tree(paste).OfType<TextBox>().Single();
                input.Text="{}";Tree(paste).OfType<Button>().First(b=>b.Text=="预览").PerformClick();Application.DoEvents();
                Check(paste.DialogResult==DialogResult.None&&Tree(paste).Any(c=>c.Text.Contains("缺少 format")),"Paste error must remain visible");
                input.Text="```json\n"+text+"\n```";Tree(paste).OfType<Button>().First(b=>b.Text=="保存并穿上").PerformClick();
                Check(paste.DialogResult==DialogResult.OK&&(bool)paste.GetType().GetField("ApplyNow",Flags).GetValue(paste),"Paste fenced JSON");
            }
            Console.WriteLine("PASS native embedded guide/sample, 64/128 faces, malformed files, local save+wear+repeat, profiles, undo, narrow/wide/narrow.");
            Console.WriteLine("PASS live settings banner follows 64/128 skins, translucent overlays, classic/soft15/full2, restore and missing selection.");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
