using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class LibraryStore
{
    internal static JavaScriptSerializer Json { get { return new JavaScriptSerializer(); } }
    internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    readonly string library;
    readonly string selection;
    internal string SelectionPath { get { return selection; } }
    internal LibraryStore(string root)
    {
        library = Path.Combine(Path.GetFullPath(root), "StudioLibrary");
        selection = Path.Combine(Path.GetFullPath(root), "Skins", "skin-selection.v1.json");
    }
    static Dictionary<string,object> Parse(string text)
    {
        var data=String.IsNullOrEmpty(text)?null:Json.Deserialize<Dictionary<string,object>>(text);
        if(data==null)throw new InvalidDataException("作品记录不完整。");
        return data;
    }
    internal static string Text(Dictionary<string,object> args, string key)
    {
        object value;
        if (!args.TryGetValue(key, out value) || !(value is string)) throw new InvalidDataException("缺少有效字段 " + key);
        return (string)value;
    }
    // These pixels are already composited exactly as they were written for the pet.
    internal byte[] ReadWorn(out string bodyProfile, out string sourceWork)
    {
        bodyProfile=null;
        sourceWork=null;
        Dictionary<string,object> record;
        try{
            using(var stream=new FileStream(selection,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var reader=new StreamReader(stream,Utf8)){
                if(stream.Length<1||stream.Length>144*1024)throw new InvalidDataException("穿戴记录尺寸无效。");
                record=Parse(reader.ReadToEnd());
            }
        }catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        if(Convert.ToInt32(record["schema"])!=1||Text(record,"model")!="classic")
            throw new InvalidDataException("无法读取穿戴记录。");
        string mode=Text(record,"mode");
        if(mode=="default"&&record["sha256"]==null&&record["pngBase64"]==null)return null;
        if(mode!="custom")throw new InvalidDataException("穿戴模式无效。");
        object profile;
        if(record.TryGetValue("bodyProfile",out profile)&&!Object.Equals(profile,"classic"))
            bodyProfile=SkinAtlas.ReadProfile(record);
        byte[] bytes=Convert.FromBase64String(Text(record,"pngBase64"));
        if(bytes.Length<57||bytes.Length>96*1024)throw new InvalidDataException("穿戴图像尺寸无效。");
        using(var sha=SHA256.Create()){
            string hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
            if(!String.Equals(hash,Text(record,"sha256"),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("穿戴图像校验失败。");
        }
        byte[] pixels=SkinAtlas.Decode(bytes);
        CheckBase(pixels,SkinAtlas.SizeOf(pixels));
        object source;
        if(record.TryGetValue("sourceWork",out source))sourceWork=source as string;
        return pixels;
    }
    static void CheckBase(byte[] rgba,int size){
        for(int p=0;p<size*size;p++)if(SkinView.IsBase(p,size)&&rgba[p*4+3]!=255)
            throw new InvalidDataException("基础面含透明像素。请导入经典宽臂图集或补全基础面。");
    }
    static byte[] Pixels(Dictionary<string,object> args, string key)
    {
        string value=Text(args,key);
        if(value.Length!=21848&&value.Length!=87384)throw new InvalidDataException("皮肤像素数据尺寸错误。");
        var pixels=Convert.FromBase64String(value);
        SkinAtlas.SizeOf(pixels);
        return pixels;
    }
    static void Write(string path, string value, bool backup)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            byte[] bytes=Utf8.GetBytes(value);
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                stream.Write(bytes,0,bytes.Length);stream.Flush(true);
            }
            if(File.Exists(path)) File.Replace(tmp,path,backup ? path+".bak" : null);
            else File.Move(tmp,path);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    string WorkPath(string id)
    {
        Guid guid;
        if(!Guid.TryParseExact(id,"D",out guid)) throw new InvalidDataException("作品编号无效。");
        return Path.Combine(library,guid.ToString("D")+".work");
    }
    internal IEnumerable<string> WorkIds(string preferred)
    {
        Guid id;
        if(Guid.TryParseExact(preferred,"D",out id))yield return id.ToString("D");
        if(!Directory.Exists(library))yield break;
        foreach(var file in new DirectoryInfo(library).EnumerateFiles("*.work")
            .OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,StringComparer.Ordinal)){
            string next=Path.GetFileNameWithoutExtension(file.Name);
            if(!String.Equals(preferred,next,StringComparison.OrdinalIgnoreCase))yield return next;
        }
    }
    Dictionary<string,object> Read(string path, bool full)
    {
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        using(var r=new StreamReader(f,Utf8)){
            if(f.Length>220000) throw new InvalidDataException("作品超出容量限制。");
            var card=Parse(r.ReadLine());
            Text(card,"id");Text(card,"name");
            var thumb=Text(card,"thumbnail");
            if(thumb.Length!=15360 || Convert.FromBase64String(thumb).Length!=11520)throw new InvalidDataException("缩略图无效。");
            if(full || !card.ContainsKey("thumbnailVersion")){
                var project=Parse(r.ReadLine());
                bool needsPreview=!card.ContainsKey("thumbnailVersion") && SkinAtlas.ReadProfile(project)!=null;
                if(full || needsPreview){
                    var doc=SkinAtlas.FromProject(project);
                    if(needsPreview){
                        byte[] image=SkinView.RenderProfile(SkinView.Fitted(doc.Pixels),48,60,.44,.12,1,null,null,doc.BodyProfile);
                        card["thumbnail"]=Convert.ToBase64String(image);
                    }
                    if(full)card["project"]=project;
                }
            }
            return card;
        }
    }
    Dictionary<string,object> OpenWork(string path,bool full)
    {
        try{return Read(path,full);}
        catch(Exception e){
            if(!(e is IOException || e is InvalidDataException || e is ArgumentException ||
                 e is FormatException || e is InvalidOperationException))throw;
            if(!File.Exists(path+".bak"))throw;
            var backup=Read(path+".bak",full);backup["recovered"]=true;
            return backup;
        }
    }
    object List(Dictionary<string,object> args)
    {
        const int pageSize=24;
        object requested;
        int page=args.TryGetValue("page",out requested)?Convert.ToInt32(requested):0;
        var files=Directory.Exists(library)?new DirectoryInfo(library).GetFiles("*.work"):new FileInfo[0];
        page=Math.Max(0,Math.Min(page,Math.Max(0,files.Length-1)/pageSize));
        var cards=new List<object>();
        foreach(var file in files.OrderByDescending(f=>f.LastWriteTimeUtc)
            .ThenBy(f=>f.Name,StringComparer.Ordinal).Skip(page*pageSize).Take(pageSize)){
                string path=file.FullName;
                try{cards.Add(OpenWork(path,false));}
                catch(Exception e){
                    if(!(e is IOException || e is InvalidDataException || e is ArgumentException ||
                         e is FormatException || e is InvalidOperationException))throw;
                    cards.Add(new{id=Path.GetFileNameWithoutExtension(path),name="损坏的作品",revision=0,thumbnail="",updated=0,damaged=true});
                }
            }
        return new {cards=cards,page=page,total=files.Length,pages=(files.Length+pageSize-1)/pageSize};
    }
    object Save(Dictionary<string,object> args)
    {
        var project=args["project"] as Dictionary<string,object>;
        if(project==null)throw new InvalidDataException("作品格式无效。");
        string name=SkinAtlas.FromProject(project).Name;
        string thumb=Text(args,"thumbnail");
        if(thumb.Length!=15360 || Convert.FromBase64String(thumb).Length!=48*60*4) throw new InvalidDataException("缩略图尺寸错误。");
        string id=Text(args,"id"), path=WorkPath(id);
        int previous=Convert.ToInt32(args["revision"]);
        int actual=File.Exists(path)?Convert.ToInt32(Read(path,false)["revision"]):0;
        if(previous!=actual || previous<0) throw new InvalidDataException("这件作品已在其他窗口更新。请另存为新作品。");
        var card=new { id=id, name=name, revision=checked(actual+1), thumbnail=thumb, thumbnailVersion=1,
            updated=(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalMilliseconds };
        Write(path,Json.Serialize(card)+"\n"+Json.Serialize(project),true);
        return new { id=id,revision=card.revision };
    }
    internal SkinAtlas OpenDraft(string id)
    {
        var entry=(Dictionary<string,object>)Call("load",SkinAtlas.Args("id",id));
        var work=SkinAtlas.FromProject((Dictionary<string,object>)entry["project"]);
        if(entry.ContainsKey("recovered"))work.Dirty=true;
        else { work.Id=id;work.Revision=Convert.ToInt32(entry["revision"]); }
        return work;
    }

    // Applying a saved design never changes a studio document or saves a copy.
    internal void Wear(SkinAtlas work)
    {
        if(work.Id==null || work.Dirty)
            throw new InvalidDataException("请先在工作室保存这件作品。");
        var pixels=SkinView.Fitted(work.Pixels);
        Call("apply",SkinAtlas.Args("pixels",Convert.ToBase64String(pixels),
            "sourceWork",work.Id,"bodyProfile",work.BodyProfile));
    }

    object Apply(Dictionary<string,object> args)
    {
        string bodyProfile=SkinAtlas.ReadProfile(args);
        byte[] rgba=Pixels(args,"pixels");
        int size=SkinAtlas.SizeOf(rgba);
        CheckBase(rgba,size);
        byte[] png;
        using(var image=SkinAtlas.BitmapFrom(rgba,size,size))
        using(var stream=new MemoryStream()){
            image.Save(stream,ImageFormat.Png);png=stream.ToArray();
        }
        string hash; using(var sha=SHA256.Create()) hash=BitConverter.ToString(sha.ComputeHash(png)).Replace("-","").ToLowerInvariant();
        var record=new Dictionary<string,object>{{"schema",1},{"mode","custom"},{"model","classic"},{"sha256",hash},{"pngBase64",Convert.ToBase64String(png)}};
        if(bodyProfile!=null)record["bodyProfile"]=bodyProfile;
        object source;Guid workId;
        if(args.TryGetValue("sourceWork",out source)&&Guid.TryParseExact(source as string,"D",out workId))record["sourceWork"]=workId.ToString("D");
        Write(selection,Json.Serialize(record),false);
        return new { sha256=hash };
    }
    internal object Call(string op,Dictionary<string,object> args)
    {
        if(op=="list")return List(args);
        if(op=="load")return OpenWork(WorkPath(Text(args,"id")),true);
        if(op=="ping" || op=="leave")return new { ok=true };
        using(var mutex=new Mutex(false,@"Local\BlockmateSkinStudioWrite")){
            try {if(!mutex.WaitOne(TimeSpan.FromSeconds(5)))throw new IOException("皮肤库繁忙，请再试一次。");}
            catch(AbandonedMutexException){ }
            try {
                if(op=="save")return Save(args);
                if(op=="apply")return Apply(args);
                if(op=="restore"){
                    Write(selection,Json.Serialize(new {schema=1,mode="default",model="classic",sha256=(string)null,pngBase64=(string)null}),false);
                    return new {ok=true};
                }
                throw new InvalidDataException("未知操作。");
            } finally {mutex.ReleaseMutex();}
        }
    }
}
