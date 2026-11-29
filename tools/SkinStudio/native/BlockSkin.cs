using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Web.Script.Serialization;

// A data-only face description: each character represents a texel on a named face.
internal static class BlockSkin
{
    internal const int MaxBytes = 192 * 1024;
    internal static readonly string[] Parts = {"head","torso","leftArm","rightArm","leftLeg","rightLeg"};
    internal static readonly string[] Faces = {"front","back","right","left","top","bottom"};
    static readonly int[] Widths = {8,8,4,4,4,4}, Heights = {8,12,12,12,12,12}, Depths = {8,4,4,4,4,4};
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=12};
    static Dictionary<string,object> Map(object obj,string field){
        var result=obj as Dictionary<string,object>;
        if(result==null)throw new InvalidDataException(field+" 应为 JSON 对象。");
        return result;
    }
    static object Get(Dictionary<string,object> map,string field){
        object value;if(!map.TryGetValue(field,out value))throw new InvalidDataException("缺少 "+field+"。");
        return value;
    }
    static string Str(object value,string field){
        if(!(value is string))throw new InvalidDataException(field+" 应为文本。");return (string)value;
    }
    static void Only(Dictionary<string,object> map,IEnumerable<string> known,string field){
        foreach(var key in map.Keys)if(!known.Contains(key))throw new InvalidDataException(field+" 包含未知字段 "+key+"。");
    }
    static bool Symbol(char c){return c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9';}
    internal static bool IsSkinFile(string path){
        string extension=Path.GetExtension(path);
        return String.Equals(extension,".json",StringComparison.OrdinalIgnoreCase)
            || String.Equals(extension,".blockskin",StringComparison.OrdinalIgnoreCase);
    }
    // Use editable face grids whenever they can represent every byte of the current texture.
    // The native project representation also fits in a JSON attachment and preserves full RGBA.
    internal static void ExportJson(SkinAtlas skin,string path){
        if(String.IsNullOrWhiteSpace(skin.Name)||skin.Name.Length>60||skin.Name.Any(Char.IsControl))
            throw new InvalidDataException("请先给皮肤起一个 1 至 60 字的名字。");
        var palette=new Dictionary<string,string>();
        var symbols=new char[skin.Size*skin.Size];
        var colors=new Dictionary<int,char>();
        const string keys="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        bool faceFormat=skin.Name==skin.Name.Trim();
        for(int p=0;p<symbols.Length;p++){
            int i=p*4;
            int rgb=skin.Pixels[i]<<16|skin.Pixels[i+1]<<8|skin.Pixels[i+2];
            int alpha=skin.Pixels[i+3];
            if(alpha==0&&rgb==0&&!SkinView.IsBase(p,skin.Size)){symbols[p]='.';continue;}
            if(alpha!=255||SkinView.FaceIndex(p,skin.Size)<0){faceFormat=false;break;}
            char symbol;
            if(!colors.TryGetValue(rgb,out symbol)){
                if(colors.Count==keys.Length){faceFormat=false;break;}
                symbol=keys[colors.Count];colors.Add(rgb,symbol);
                palette.Add(symbol.ToString(),"#"+rgb.ToString("X6",CultureInfo.InvariantCulture));
            }
            symbols[p]=symbol;
        }
        Dictionary<string,object> record;
        if(faceFormat){
            var parts=new Dictionary<string,object>();
            for(int p=0;p<Parts.Length;p++){
                var body=new Dictionary<string,object>();
                var outer=new Dictionary<string,object>();
                body.Add("fill",symbols[SkinView.FacePixel(p,0,false,skin.Size)].ToString());
                for(int f=0;f<Faces.Length;f++){
                    body.Add(Faces[f],EncodeFace(symbols,skin.Size,p,f,false));
                    string detail=EncodeFace(symbols,skin.Size,p,f,true);
                    if(detail!=".")outer.Add(Faces[f],detail);
                }
                if(outer.Count>0)body.Add("outer",outer);
                parts.Add(Parts[p],body);
            }
            record=SkinAtlas.Args("format","blockskin","version",1,"size",skin.Size,"name",skin.Name,"palette",palette,"parts",parts);
            if(skin.BodyProfile!=null)record.Add("bodyProfile",skin.BodyProfile);
        }else record=skin.Project();
        var json=Json.Serialize(record);
        var readback=Parse(json);
        if(readback.Name!=skin.Name||readback.BodyProfile!=skin.BodyProfile||!readback.Pixels.SequenceEqual(skin.Pixels))
            throw new InvalidDataException("导出时像素校验失败。请用「导出作品备份」保留画稿。");
        SkinAtlas.WriteFile(path,LibraryStore.Utf8.GetBytes(json));
    }
    static string EncodeFace(char[] pixels,int size,int part,int face,bool outer){
        int start=SkinView.FacePixel(part,face,outer,size);
        var bounds=SkinView.FaceBounds(start,size);
        string[] rows=new string[bounds.Height];bool solid=true;
        for(int y=0;y<rows.Length;y++){
            rows[y]=new string(pixels,start+y*size,bounds.Width);
            if(solid)solid=rows[y].All(c=>c==pixels[start]);
        }
        return solid?pixels[start].ToString():String.Join("/",rows);
    }
    internal static SkinAtlas OpenZip(string path){
        using(var file=File.OpenRead(path)){
            if(file.Length>256*1024)throw new InvalidDataException("此 ZIP 超过 256 KiB。请先解压，再选择里面的皮肤文件。");
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                var files=zip.Entries.Where(item=>item.Name.Length!=0).ToArray();
                if(files.Length!=1||!IsSkinFile(files[0].Name))
                    throw new InvalidDataException("请先解压，选择其中一份 .json 或 .blockskin 皮肤文件。");
                var entry=files[0];
                if(entry.Length>MaxBytes)throw new InvalidDataException("ZIP 中的皮肤超过 192 KiB。");
                using(var input=entry.Open())
                using(var bytes=new MemoryStream()){
                    var buffer=new byte[8192];int read;
                    while((read=input.Read(buffer,0,buffer.Length))>0){
                        if(bytes.Length+read>MaxBytes)throw new InvalidDataException("ZIP 中的皮肤超过 192 KiB。");
                        bytes.Write(buffer,0,read);
                    }
                    bytes.Position=0;
                    using(var reader=new StreamReader(bytes,LibraryStore.Utf8,true))return Parse(reader.ReadToEnd());
                }
            }
        }
    }
    internal static SkinAtlas Parse(string json){
        if(json==null||json.Length>MaxBytes||LibraryStore.Utf8.GetByteCount(json)>MaxBytes)throw new InvalidDataException("AI 作品超过 192 KiB。");
        object value;
        try{value=Json.DeserializeObject(json);}
        catch(ArgumentException){throw new InvalidDataException("JSON 格式有误。请让 AI 检查引号、逗号与括号，并返回整份作品。");}
        catch(InvalidOperationException){throw new InvalidDataException("无法解析这份 JSON。请让 AI 按 BlockSkin v1 重新输出整份作品。");}
        var root=value as Dictionary<string,object>;
        object format;
        if(root!=null&&root.TryGetValue("format",out format)&&Object.Equals(format,"skinstudio"))
            return SkinAtlas.FromProject(root);
        if(root==null||!root.TryGetValue("format",out format)||!Object.Equals(format,"blockskin"))
            throw new InvalidDataException("这份 JSON 缺少 BlockSkin 皮肤标记。请把创作手册里的提示词发给 AI，让它重新生成可下载的皮肤文件。");
        Only(root,new[]{"format","version","size","name","bodyProfile","palette","parts"},"作品");
        if(!Object.Equals(Get(root,"version"),1))throw new InvalidDataException("需要 BlockSkin 第 1 版作品。");
        object side=Get(root,"size");
        if(!Object.Equals(side,64)&&!Object.Equals(side,128))throw new InvalidDataException("size 应为 64 或 128。");
        int size=(int)side, scale=size/64;
        string name=Str(Get(root,"name"),"name").Trim();
        if(name.Length==0||name.Length>60||name.Any(Char.IsControl))throw new InvalidDataException("名称应为 1–60 个普通字符。");
        string profile=null;
        if(root.ContainsKey("bodyProfile")&&Str(root["bodyProfile"],"bodyProfile")!="classic")profile=SkinAtlas.ReadProfile(root);
        var colors=new Dictionary<char,int>();
        foreach(var pair in Map(Get(root,"palette"),"palette")){
            string code=Str(pair.Value,"palette."+pair.Key);
            int rgb;
            if(pair.Key.Length!=1||!Symbol(pair.Key[0])||code.Length!=7||code[0]!='#'||!Int32.TryParse(code.Substring(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb))
                throw new InvalidDataException("色表请使用单个英文字母或数字映射到 #RRGGBB。");
            colors.Add(pair.Key[0],rgb);
        }
        var parts=Map(Get(root,"parts"),"parts");Only(parts,Parts,"parts");
        var pixels=new byte[size*size*4];
        for(int p=0;p<Parts.Length;p++){
            var part=Map(Get(parts,Parts[p]),Parts[p]); Only(part,Faces.Concat(new[]{"fill","outer"}),Parts[p]);
            string fill=Str(Get(part,"fill"),Parts[p]+".fill");
            if(fill.Length!=1||!colors.ContainsKey(fill[0]))throw new InvalidDataException(Parts[p]+".fill 应为色表中的一个字符。");
            for(int layer=0;layer<=1;layer++){
                if(layer==1&&!part.ContainsKey("outer"))continue;
                var fields=layer==0?part:Map(part["outer"],Parts[p]+".outer");
                if(layer==1)Only(fields,Faces,"outer");
                for(int f=0;f<Faces.Length;f++){
                    object declared;
                    bool provided=fields.TryGetValue(Faces[f],out declared);
                    if(!provided&&layer==1)continue;
                    string field=Parts[p]+(layer==1?".outer.":".")+Faces[f];
                    if(provided&&!(declared is string))throw new InvalidDataException(field+" 应为一个文本字符串，多行图案用 / 分隔。");
                    string grid=provided?(string)declared:fill;
                    int w=(f==2||f==3?Depths[p]:Widths[p])*scale,h=(f>=4?Depths[p]:Heights[p])*scale;
                    string[] rows=grid.Length==1?null:grid.Split('/');
                    if(rows!=null&&rows.Length!=h)throw new InvalidDataException(field+" 实际 "+rows.Length+" 行，需要 "+h+" 行，每行 "+w+" 格。请用 / 分行。");
                    int start=SkinView.FacePixel(p,f,layer==1,size);
                    for(int y=0;y<h;y++){
                        if(rows!=null&&rows[y].Length!=w)throw new InvalidDataException(field+" 第 "+(y+1)+" 行实际 "+rows[y].Length+" 格，需要 "+w+" 格。");
                        for(int x=0;x<w;x++){
                            char key=rows==null?grid[0]:rows[y][x];
                            if(key=='.'&&layer==1)continue;
                            int rgb;if(!colors.TryGetValue(key,out rgb)){
                                string reason=key=='.'?"基础层不能透明，请使用 palette 中的色号。":"色号「"+key+"」尚未在 palette 中定义。";
                                throw new InvalidDataException(field+" 第 "+(y+1)+" 行第 "+(x+1)+" 格："+reason);
                            }
                            int i=(start+y*size+x)*4;
                            pixels[i]=(byte)(rgb>>16);pixels[i+1]=(byte)(rgb>>8);pixels[i+2]=(byte)rgb;pixels[i+3]=255;
                        }
                    }
                }
            }
        }
        return new SkinAtlas(pixels,pixels,name){BodyProfile=profile};
    }
    internal static string Embedded(string resource){
        using(var stream=typeof(BlockSkin).Assembly.GetManifestResourceStream(resource))
        using(var reader=new StreamReader(stream,LibraryStore.Utf8,true))return reader.ReadToEnd();
    }
}
