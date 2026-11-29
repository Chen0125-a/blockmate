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
    internal static SkinAtlas OpenZip(string path){
        using(var file=File.OpenRead(path)){
            if(file.Length>256*1024)throw new InvalidDataException("此 ZIP 超过 256 KiB。请先解压，再选择 .blockskin 文件。");
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                var files=zip.Entries.Where(item=>item.Name.Length!=0).ToArray();
                if(files.Length!=1||!files[0].Name.EndsWith(".blockskin",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("直接导入的 ZIP 需仅含一份 .blockskin。请先解压，再选择需要的皮肤文件。");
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
    internal static SkinAtlas ParseReply(string reply){
        if(String.IsNullOrWhiteSpace(reply))throw new InvalidDataException("请粘贴 AI 返回的作品 JSON，或从「导入」打开 .blockskin 附件。");
        if(reply.Length>MaxBytes)throw new InvalidDataException("回复太长，请只复制作品的 JSON 代码块。");
        string text=reply.Trim();
        if(text.StartsWith("{",StringComparison.Ordinal)&&text.EndsWith("}",StringComparison.Ordinal))return Parse(text);
        string[] lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        int open=-1,close=-1;
        for(int i=0;i<lines.Length;i++){
            string line=lines[i].Trim();
            if(!line.StartsWith("```",StringComparison.Ordinal))continue;
            if(open<0&&(line=="```"||line.Equals("```json",StringComparison.OrdinalIgnoreCase)))open=i;
            else if(open>=0&&close<0&&line=="```")close=i;
            else throw new InvalidDataException("请只复制最终作品的一个 JSON 代码块。");
        }
        if(open<0)throw new InvalidDataException("没有找到作品 JSON。请复制从 { 到 } 的完整作品，或让 AI 返回一个 JSON 代码块。");
        if(close<=open+1)throw new InvalidDataException("作品代码块不完整。请让 AI 重新发一份完整 JSON。");
        return Parse(String.Join("\n",lines,open+1,close-open-1));
    }
    internal static SkinAtlas Parse(string json){
        if(json==null||json.Length>MaxBytes||LibraryStore.Utf8.GetByteCount(json)>MaxBytes)throw new InvalidDataException("AI 作品超过 192 KiB。");
        object value;
        try{value=Json.DeserializeObject(json);}
        catch(ArgumentException){throw new InvalidDataException("JSON 格式有误。请让 AI 检查引号、逗号与括号，并返回整份作品。");}
        catch(InvalidOperationException){throw new InvalidDataException("无法解析这份 JSON。请让 AI 按 BlockSkin v1 重新输出整份作品。");}
        var root=Map(value,"作品");
        Only(root,new[]{"format","version","size","name","bodyProfile","palette","parts"},"作品");
        if(Str(Get(root,"format"),"format")!="blockskin"||!Object.Equals(Get(root,"version"),1))throw new InvalidDataException("需要 blockskin 第 1 版作品。");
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
