using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

// A data-only face description: each character represents a texel on a named face.
internal static class BlockSkin
{
    internal const int MaxBytes = 192 * 1024;
    static readonly string[] Parts = {"head","torso","leftArm","rightArm","leftLeg","rightLeg"};
    static readonly string[] Faces = {"front","back","right","left","top","bottom"};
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
    internal static SkinAtlas Parse(string json){
        if(json==null||json.Length>MaxBytes)throw new InvalidDataException("AI 作品过大。");
        var root=Map(Json.DeserializeObject(json),"作品");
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
                    string grid=provided?Str(declared,Parts[p]+"."+Faces[f]):fill;
                    int w=(f==2||f==3?Depths[p]:Widths[p])*scale,h=(f>=4?Depths[p]:Heights[p])*scale;
                    string[] rows=grid.Length==1?null:grid.Split('/');
                    string field=Parts[p]+(layer==1?".outer.":".")+Faces[f];
                    if(rows!=null&&(rows.Length!=h||rows.Any(row=>row.Length!=w)))throw new InvalidDataException(field+" 应为 "+h+" 行，每行 "+w+" 格，用 / 分行；也可用单个色号填满。");
                    int start=SkinView.FacePixel(p,f,layer==1,size);
                    for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                        char key=rows==null?grid[0]:rows[y][x];
                        if(key=='.'&&layer==1)continue;
                        int rgb;if(!colors.TryGetValue(key,out rgb))throw new InvalidDataException(field+" 第 "+(y+1)+" 行存在未定义色号 "+key+"。");
                        int i=(start+y*size+x)*4;
                        pixels[i]=(byte)(rgb>>16);pixels[i+1]=(byte)(rgb>>8);pixels[i+2]=(byte)rgb;pixels[i+3]=255;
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
