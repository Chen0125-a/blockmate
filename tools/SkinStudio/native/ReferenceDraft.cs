using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

// A reference draft remembers only the faces the creator actually sampled.
internal sealed class ReferenceDraft
{
    const string Keys="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    readonly SortedDictionary<int,Color[]> faces=new SortedDictionary<int,Color[]>();
    internal int Count {get{return faces.Count;}}
    internal static Size FaceSize(int part,int side){
        return SkinView.FaceBounds(SkinView.FacePixel(part,side,false,128),128).Size;
    }
    internal Color[] Face(int part,int side){
        Color[] result;faces.TryGetValue(part*6+side,out result);return result;
    }
    internal void Remove(int part,int side){faces.Remove(part*6+side);}
    internal string FaceNames(){
        return String.Join("、",faces.Keys.Select(k=>BlockSkin.Parts[k/6]+"."+BlockSkin.Faces[k%6]));
    }
    internal string RemainingFaces(){
        var groups=new List<string>();
        for(int part=0;part<BlockSkin.Parts.Length;part++){
            var names=BlockSkin.Faces.Where((name,side)=>!faces.ContainsKey(part*6+side)).ToArray();
            if(names.Length>0)groups.Add(BlockSkin.Parts[part]+" — "+String.Join("、",names));
        }
        return groups.Count==0?"全部 36 面都已取样，直接按底稿交付。":String.Join(Environment.NewLine,groups);
    }
    internal void Sample(Bitmap photo,int part,int side,PointF[] corners){
        if(corners.Length!=4)throw new ArgumentException("请选择四个角。");
        for(int i=0;i<4;i++){
            PointF a=corners[i],b=corners[(i+1)%4],c=corners[(i+2)%4];
            if(a.X<0||a.Y<0||a.X>photo.Width-1||a.Y>photo.Height-1||
               (b.X-a.X)*(c.Y-b.Y)-(b.Y-a.Y)*(c.X-b.X)<=1)
                throw new ArgumentException("四角需要围成一个面。请按左上、右上、右下、左下的顺序重新点选。");
        }
        var size=FaceSize(part,side);
        var result=new Color[size.Width*size.Height];
        var red=new byte[25];var green=new byte[25];var blue=new byte[25];
        for(int row=0;row<size.Height;row++)for(int col=0;col<size.Width;col++){
            for(int sy=0;sy<5;sy++)for(int sx=0;sx<5;sx++){
                double u=(col+(sx+.5)/5)/size.Width,v=(row+(sy+.5)/5)/size.Height;
                double topX=corners[0].X*(1-u)+corners[1].X*u, bottomX=corners[3].X*(1-u)+corners[2].X*u;
                double topY=corners[0].Y*(1-u)+corners[1].Y*u, bottomY=corners[3].Y*(1-u)+corners[2].Y*u;
                Color color=photo.GetPixel((int)Math.Round(topX*(1-v)+bottomX*v),(int)Math.Round(topY*(1-v)+bottomY*v));
                int i=sy*5+sx;red[i]=color.R;green[i]=color.G;blue[i]=color.B;
            }
            Array.Sort(red);Array.Sort(green);Array.Sort(blue);
            result[row*size.Width+col]=Color.FromArgb(red[12],green[12],blue[12]);
        }
        faces[part*6+side]=result;
    }
    static int Distance(Color a,Color b){
        int r=a.R-b.R,g=a.G-b.G,blue=a.B-b.B;
        return r*r+g*g+blue*blue;
    }
    internal string Serialize(){
        if(faces.Count==0)throw new InvalidOperationException("请先选取至少一个面。");
        Color neutral=Color.FromArgb(150,150,150);
        var counts=faces.Values.SelectMany(v=>v).Concat(new[]{neutral}).GroupBy(c=>c)
                        .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key.ToArgb()).ToArray();
        var palette=new List<Color>{counts[0].Key};
        var closest=Enumerable.Repeat(Int32.MaxValue,counts.Length).ToArray();
        while(palette.Count<Math.Min(48,counts.Length)){
            double best=-1;int winner=0;Color last=palette[palette.Count-1];
            for(int i=0;i<counts.Length;i++){
                closest[i]=Math.Min(closest[i],Distance(counts[i].Key,last));
                double weight=closest[i]*(1+Math.Log(1+counts[i].Count()));
                if(weight>best){best=weight;winner=i;}
            }
            palette.Add(counts[winner].Key);
        }
        if(palette.Count<Keys.Length&&!palette.Contains(neutral))palette.Add(neutral);
        var symbols=new Dictionary<Color,char>();
        foreach(var group in counts){
            int k=0;
            for(int i=1;i<palette.Count;i++)if(Distance(group.Key,palette[i])<Distance(group.Key,palette[k]))k=i;
            symbols[group.Key]=Keys[k];
        }
        var colors=new Dictionary<string,string>();
        for(int i=0;i<palette.Count;i++)colors[Keys[i].ToString()]="#"+(palette[i].ToArgb()&0xffffff).ToString("X6",CultureInfo.InvariantCulture);
        var parts=new Dictionary<string,object>();
        for(int p=0;p<BlockSkin.Parts.Length;p++){
            var part=SkinAtlas.Args("fill",symbols[neutral].ToString());parts[BlockSkin.Parts[p]]=part;
            for(int s=0;s<BlockSkin.Faces.Length;s++){
                Color[] pixels=Face(p,s);if(pixels==null)continue;
                int w=FaceSize(p,s).Width;
                var rows=new string[pixels.Length/w];
                for(int y=0;y<rows.Length;y++){
                    var line=new char[w];
                    for(int x=0;x<w;x++)line[x]=symbols[pixels[y*w+x]];
                    rows[y]=new String(line);
                }
                part[BlockSkin.Faces[s]]=String.Join("/",rows);
            }
        }
        return LibraryStore.Json.Serialize(SkinAtlas.Args("format","blockskin","version",1,"size",128,"name","参考取样底稿","palette",colors,"parts",parts));
    }
}
