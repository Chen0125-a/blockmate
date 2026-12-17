using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

internal sealed class SkinAtlas
{
    internal byte[] Pixels, Original;
    internal string Name, Id;
    internal int Revision;
    internal bool Dirty;
    sealed class Snapshot {
        internal readonly byte[] Pixels;
        internal readonly string Profile;
        internal Snapshot(byte[] pixels,string profile){Pixels=pixels;Profile=profile;}
    }
    readonly List<Snapshot> undo = new List<Snapshot>(), redo = new List<Snapshot>();
    Snapshot before;
    internal string BodyProfile;
    internal readonly int Size;
    internal int Scale {get{return Size/64;}}
    internal static int SizeOf(byte[] pixels){
        if(pixels!=null){
            if(pixels.Length==64*64*4)return 64;
            if(pixels.Length==128*128*4)return 128;
        }
        throw new InvalidDataException("皮肤尺寸须为 64 × 64 或 128 × 128。");
    }
    internal SkinAtlas(byte[] pixels, byte[] original, string name)
    {
        Size=SizeOf(pixels);
        if(original==null||original.Length!=pixels.Length)throw new InvalidDataException("底稿尺寸与作品不符。");
        Pixels = pixels; Original = (byte[])original.Clone(); Name = name;
    }
    internal static SkinAtlas NewGrayDraft(){
        const int size=64;
        var pixels=new byte[size*size*4];
        // Same part and face order as SkinView. A few neutral values keep adjacent
        // blocks legible in the unlit preview and match the exported texture.
        int[] partTone={181,171,166,163,160,150};
        int[] faceLight={0,-6,-18,-12,14,-21};
        for(int p=0;p<size*size;p++){
            if(!SkinView.IsBase(p,size))continue;
            int face=SkinView.FaceIndex(p,size);
            byte gray=(byte)(partTone[face/6]+faceLight[face%6]);
            int i=p*4;
            pixels[i]=gray;pixels[i+1]=gray;pixels[i+2]=gray;pixels[i+3]=255;
        }
        return new SkinAtlas(pixels,pixels,"未命名皮肤");
    }
    internal SkinAtlas FineCopy(){
        if(Size!=64)throw new InvalidOperationException("当前作品已是 128 × 128。");
        string name=Name.Substring(0,Math.Min(Name.Length,57))+" 精绘";
        return new SkinAtlas(DoublePixels(Pixels),DoublePixels(Original),name){Dirty=true,BodyProfile=this.BodyProfile};
    }
    static byte[] DoublePixels(byte[] source){
        var result=new byte[128*128*4];
        for(int y=0;y<128;y++)for(int x=0;x<128;x++)
            Buffer.BlockCopy(source,(y/2*64+x/2)*4,result,(y*128+x)*4,4);
        return result;
    }
    // Recognise a known garment template in a fine copy even after reopening it.
    internal byte[] StandardReference(){
        if(Size==64)return Original;
        var small=new byte[64*64*4];
        for(int y=0;y<128;y++)for(int x=0;x<128;x++){
            int i=(y*128+x)*4, j=(y/2*64+x/2)*4;
            if(x%2==0&&y%2==0)Buffer.BlockCopy(Original,i,small,j,4);
            else for(int c=0;c<4;c++)if(Original[i+c]!=small[j+c])return null;
        }
        return small;
    }
    internal static Dictionary<string,object> Args(params object[] pairs)
    {
        var result = new Dictionary<string,object>();
        for(int i=0;i<pairs.Length;i+=2) result.Add((string)pairs[i],pairs[i+1]);
        return result;
    }
    internal Dictionary<string,object> Project()
    {
        var project=Args("format","skinstudio","version",Size==64?1:2,"model",Size==64?"classic64":"classic128","name",Name,
            "pixels",Convert.ToBase64String(Pixels),"original",Convert.ToBase64String(Original));
        if(BodyProfile!=null)project["bodyProfile"]=BodyProfile;
        return project;
    }
    internal static string ReadProfile(Dictionary<string,object> record){
        object value;
        if(!record.TryGetValue("bodyProfile",out value)||value==null)return null;
        if(Blockmate.Shared.ClothingProfile.IsFemale(value as string))return Blockmate.Shared.ClothingProfile.Female;
        throw new InvalidDataException("无法识别这件作品的躯干款式。");
    }
    internal static SkinAtlas FromProject(Dictionary<string,object> p)
    {
        object formatVersion;
        if(!p.TryGetValue("version",out formatVersion))throw new InvalidDataException("作品版本信息缺失。");
        string model=LibraryStore.Text(p,"model");int version=Convert.ToInt32(formatVersion);
        int size=version==1&&model=="classic64"?64:version==2&&model=="classic128"?128:0;
        if(LibraryStore.Text(p,"format")!="skinstudio" || size==0)throw new InvalidDataException("无法打开此版本的作品。");
        string name=LibraryStore.Text(p,"name");
        if(String.IsNullOrWhiteSpace(name)||name.Length>60) throw new InvalidDataException("作品名需要 1 至 60 个字符。");
        var pixels=Convert.FromBase64String(LibraryStore.Text(p,"pixels"));
        if(SizeOf(pixels)!=size)throw new InvalidDataException("作品标记的尺寸与像素数据不符。");
        return new SkinAtlas(pixels,Convert.FromBase64String(LibraryStore.Text(p,"original")),name){BodyProfile=ReadProfile(p)};
    }
    internal static SkinAtlas Open(string file)
    {
        var info=new FileInfo(file);
        if(info.Extension.Equals(".zip",StringComparison.OrdinalIgnoreCase))return BlockSkin.OpenZip(info.FullName);
        if(BlockSkin.IsSkinFile(info.Name)){
            if(info.Length>BlockSkin.MaxBytes)throw new InvalidDataException("AI 作品超过 192 KiB。");
            return BlockSkin.Parse(File.ReadAllText(info.FullName,LibraryStore.Utf8));
        }
        if(info.Extension.Equals(".skinstudio",StringComparison.OrdinalIgnoreCase)){
            if(info.Length>200000)throw new InvalidDataException("作品备份超过大小上限。");
            return FromProject(LibraryStore.Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file)));
        }
        if(info.Length>2097152)throw new InvalidDataException("皮肤 PNG 超过 2 MB。");
        byte[] data=Decode(File.ReadAllBytes(file));
        string title=Path.GetFileNameWithoutExtension(file);
        return new SkinAtlas(data,data,title.Substring(0,Math.Min(60,title.Length)));
    }
    internal static byte[] Decode(byte[] bytes){
        // Inspect size before handing the stream to a decoder. Reject animated PNG.
        byte[] signature={137,80,78,71,13,10,26,10};
        int size=bytes.Length<33?0:(int)NetworkInt(bytes,16);
        if((size!=64&&size!=128)||!signature.SequenceEqual(bytes.Take(8))||NetworkInt(bytes,20)!=size)
            throw new InvalidDataException("请选择经典宽臂 64 × 64 或 128 × 128 像素的 PNG 皮肤。");
        for(int pos=8;pos<=bytes.Length-12;){
            uint n=NetworkInt(bytes,pos);
            if(n>bytes.Length-pos-12)throw new InvalidDataException("PNG 文件不完整。");
            if(System.Text.Encoding.ASCII.GetString(bytes,pos+4,4)=="acTL")throw new InvalidDataException("请选择静态 PNG。");
            pos+=12+(int)n;
        }
        byte[] data=new byte[size*size*4];
        using(var stream=new MemoryStream(bytes)){
            var png=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
            var image=new FormatConvertedBitmap(png.Frames[0],System.Windows.Media.PixelFormats.Bgra32,null,0);
            image.CopyPixels(data,size*4,0);
        }
        Swap(data);
        return data;
    }
    static uint NetworkInt(byte[] b,int i){return ((uint)b[i]<<24)|((uint)b[i+1]<<16)|((uint)b[i+2]<<8)|b[i+3];}
    static void Swap(byte[] b){for(int i=0;i<b.Length;i+=4){byte r=b[i];b[i]=b[i+2];b[i+2]=r;}}
    internal static Bitmap BitmapFrom(byte[] rgba,int w,int h)
    {
        var bitmap=new Bitmap(w,h,PixelFormat.Format32bppArgb);
        WriteFrame(bitmap,(byte[])rgba.Clone());
        return bitmap;
    }
    // Takes ownership of a scratch RGBA frame until the next raster pass.
    internal static void WriteFrame(Bitmap bitmap,byte[] data){
        int w=bitmap.Width,h=bitmap.Height;
        Swap(data);
        var bits=bitmap.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
        try {
            if(bits.Stride==w*4) Marshal.Copy(data,0,bits.Scan0,data.Length);
            else for(int y=0;y<h;y++)Marshal.Copy(data,y*w*4,IntPtr.Add(bits.Scan0,y*bits.Stride),w*4);
        } finally {bitmap.UnlockBits(bits);}
    }
    internal void Export(string path){
        byte[] bgra=(byte[])Pixels.Clone();Swap(bgra);
        var bmp=BitmapSource.Create(Size,Size,96,96,System.Windows.Media.PixelFormats.Bgra32,null,bgra,Size*4);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var stream=new MemoryStream()){encoder.Save(stream);WriteFile(path,stream.ToArray());}
    }
    internal static void WriteFile(string path,byte[] bytes){
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(tmp,bytes);if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal bool CanUndo{get{return undo.Count>0;}}
    internal int UndoCount{get{return undo.Count;}}
    internal void TrimUndo(int remaining){if(undo.Count>remaining)undo.RemoveRange(0,undo.Count-remaining);}
    internal bool Editing{get{return before!=null;}}
    internal bool CanRedo{get{return redo.Count>0;}}
    internal void DiscardRedo(){redo.Clear();}
    internal void Begin(){if(before==null)before=new Snapshot((byte[])Pixels.Clone(),BodyProfile);}
    internal bool Finish(){
        if(before==null)return false;
        var old=before;before=null;
        if(old.Profile==BodyProfile&&old.Pixels.SequenceEqual(Pixels))return false;
        undo.Add(old);if(undo.Count>64)undo.RemoveAt(0);redo.Clear();Dirty=true;return true;
    }
    internal bool History(bool forward){
        var from=forward?redo:undo;var to=forward?undo:redo;
        if(before!=null||from.Count==0)return false;
        to.Add(new Snapshot(Pixels,BodyProfile));
        var next=from[from.Count-1];from.RemoveAt(from.Count-1);
        Pixels=next.Pixels;BodyProfile=next.Profile;Dirty=true;return true;
    }
    internal Color At(int p){int i=p*4;return Color.FromArgb(Pixels[i+3],Pixels[i],Pixels[i+1],Pixels[i+2]);}
    internal void Dot(int p,Color? color){
        if(SkinView.FaceIndex(p,Size)<0)return;
        int i=p*4;
        if(color.HasValue){Color c=color.Value;Pixels[i]=c.R;Pixels[i+1]=c.G;Pixels[i+2]=c.B;Pixels[i+3]=c.A;}
        else if(SkinView.IsBase(p,Size))Buffer.BlockCopy(Original,i,Pixels,i,4);
        else Array.Clear(Pixels,i,4);
    }
    internal void Fill(int p,Color color){FillWithin(p,color,SkinView.FaceBounds(p,Size));}
    internal void FillWithin(int p,Color color,Rectangle region){
        region=Rectangle.Intersect(region,SkinView.FaceBounds(p,Size));
        if(region.IsEmpty||!region.Contains(p%Size,p/Size))return;
        var old=At(p);if(old.ToArgb()==color.ToArgb())return;
        var q=new Queue<int>();q.Enqueue(p);Dot(p,color);
        while(q.Count>0){int t=q.Dequeue();
            if(t%Size>region.Left)Enqueue(t-1,old,color,q);if(t%Size<region.Right-1)Enqueue(t+1,old,color,q);
            if(t/Size>region.Top)Enqueue(t-Size,old,color,q);if(t/Size<region.Bottom-1)Enqueue(t+Size,old,color,q);
        }
    }
    void Enqueue(int p,Color old,Color color,Queue<int> q){if(At(p).ToArgb()!=old.ToArgb())return;Dot(p,color);q.Enqueue(p);}
}
