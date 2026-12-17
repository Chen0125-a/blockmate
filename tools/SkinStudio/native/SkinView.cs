using System;
using System.Collections.Generic;

// Angles in degrees. This inspection pose belongs to a preview window, never to a skin.
internal sealed class PreviewPose
{
    readonly double[] angles=new double[6];
    internal bool IsNeutral { get { foreach(double angle in angles)if(angle!=0)return false;return true; } }
    internal double GetValue(int part){return angles[part];}
    internal static double MaxValue(int part){return part==0?40:part==2||part==3?130:part==4||part==5?70:0;}
    internal void SetValue(int part,double value){angles[part]=Math.Max(0,Math.Min(MaxValue(part),value));}
    internal void Reset(){Array.Clear(angles,0,angles.Length);}
    internal void Spread(){angles[0]=35;angles[2]=angles[3]=95;angles[4]=angles[5]=43;}
}

// The same classic-wide 36 atlas rectangles are used for region labels, wearing and rendering.
internal static class SkinView
{
    struct V {
        public double X,Y,Z;
        public V(double x,double y,double z){X=x;Y=y;Z=z;}
        public static V operator +(V a,V b){return new V(a.X+b.X,a.Y+b.Y,a.Z+b.Z);}
        public static V operator -(V a,V b){return new V(a.X-b.X,a.Y-b.Y,a.Z-b.Z);}
        public static V operator *(V a,double k){return new V(a.X*k,a.Y*k,a.Z*k);}
    }
    sealed class Face {
        internal V Normal,Origin,Right,Down;
        internal int U,Vv,W,H,Du,Dv;
        internal string Name;
    }
    sealed class Box {
        internal V Center,Half;
    }
    // Poses are rigid transforms of the original box. The same transform feeds
    // projection, face orientation and the occlusion check for the face selector.
    struct Frame {
        internal V Rest,Center;
        readonly double cosine,sine;
        readonly bool pitch;
        internal Frame(V rest,V pivot,double angle,bool head,V shift){
            Rest=rest;Center=rest;pitch=head;cosine=Math.Cos(angle);sine=Math.Sin(angle);
            Center=pivot+Rotate(rest-pivot,sine)+shift;
        }
        V Rotate(V v,double sn){
            return pitch ? new V(v.X,cosine*v.Y-sn*v.Z,sn*v.Y+cosine*v.Z)
                         : new V(cosine*v.X-sn*v.Y,sn*v.X+cosine*v.Y,v.Z);
        }
        internal V Dir(V v){return Rotate(v,sine);}
        internal V LocalDir(V v){return Rotate(v,-sine);}
        internal V Point(V v){return Center+Dir(v-Rest);}
    }
    static readonly List<Box> boxes=new List<Box>();
    static readonly List<Face> faces=new List<Face>();
    internal static readonly string[] Parts={"头部","上身","左臂","右臂","左腿","右腿"};
    internal static readonly string[] Sides={"正面","背面","右侧","左侧","顶部","底部"};
    internal static readonly bool[] Base=new bool[4096];
    static readonly string[] regions=new string[4096];
    static readonly byte[] faceNumbers=new byte[4096]; // Zero is unused atlas space.
    static SkinView(){
        Part("头部",0,28,8,8,8,0,0,32,0);Part("上身",0,18,8,12,4,16,16,0,16);
        Part("左臂",6,18,4,12,4,32,48,16,0);Part("右臂",-6,18,4,12,4,40,16,0,16);
        Part("左腿",2,6,4,12,4,16,48,-16,0);Part("右腿",-2,6,4,12,4,0,16,0,16);
    }
    static void Part(string name,int x,int y,int w,int h,int d,int u,int v,int du,int dv){
        var center=new V(x,y,0);var right=new V(1,0,0);var up=new V(0,1,0);var front=new V(0,0,1);
        boxes.Add(new Box{Center=center,Half=new V(w/2.0,h/2.0,d/2.0)});
        Action<string,V,V,V,int,int,int,int,double> face=delegate(string side,V n,V r,V a,int fw,int fh,int fu,int fv,double dist){
            var f=new Face{Normal=n,Right=r,Down=a*(-1),Origin=center+n*dist+r*(-fw/2.0)+a*(fh/2.0),U=fu,Vv=fv,W=fw,H=fh,Du=du,Dv=dv,Name=name+" · "+side};
            faces.Add(f);
            for(int j=0;j<fh;j++)for(int i=0;i<fw;i++){
                int p=(fv+j)*64+fu+i,outer=p+64*dv+du;
                Base[p]=true;regions[p]=f.Name;regions[outer]=f.Name+" · 外层";
                faceNumbers[p]=faceNumbers[outer]=(byte)faces.Count;
            }
        };
        face("正面",front,right,up,w,h,u+d,v+d,d/2.0);
        face("背面",front*(-1),right*(-1),up,w,h,u+2*d+w,v+d,d/2.0);
        face("右侧",right*(-1),front,up,d,h,u,v+d,w/2.0);
        face("左侧",right,front*(-1),up,d,h,u+d+w,v+d,w/2.0);
        face("顶部",up,right,front*(-1),w,d,u+d,v,h/2.0);
        face("底部",up*(-1),right,front,w,d,u+d+w,v,h/2.0);
    }
    static int StandardPixel(int p,int size){
        if(p<0||p>=size*size)return -1;
        return size==64?p:(p/size/2)*64+(p%size/2);
    }
    internal static int FaceIndex(int p,int size=64){int canonical=StandardPixel(p,size);return canonical>=0?faceNumbers[canonical]-1:-1;}
    internal static bool IsBase(int p,int size){int canonical=StandardPixel(p,size);return canonical>=0&&Base[canonical];}
    internal static int FacePixel(int part,int side,bool outer,int size=64){
        if(part<0||part>=Parts.Length||side<0||side>=Sides.Length)throw new ArgumentOutOfRangeException();
        Face f=faces[part*Sides.Length+side];
        return ((f.Vv+(outer?f.Dv:0))*size+f.U+(outer?f.Du:0))*(size/64);
    }
    internal static string Region(int p,int size=64){return FaceIndex(p,size)<0?"图集留白":regions[StandardPixel(p,size)];}
    internal static int VisibleLayerPixel(byte[] pixels,int p,bool outer){
        int size=SkinAtlas.SizeOf(pixels),index=FaceIndex(p,size);
        if(index>=0&&IsBase(p,size)){
            Face f=faces[index];
            int over=p+(f.Du+size*f.Dv)*(size/64);
            return outer&&pixels[over*4+3]!=0?over:p;
        }
        return p;
    }
    internal static System.Drawing.Rectangle FaceBounds(int p,int size=64){
        int index=FaceIndex(p,size);if(index<0)return System.Drawing.Rectangle.Empty;
        Face f=faces[index];bool outer=!IsBase(p,size);int scale=size/64;
        return new System.Drawing.Rectangle((f.U+(outer?f.Du:0))*scale,(f.Vv+(outer?f.Dv:0))*scale,f.W*scale,f.H*scale);
    }
    internal static byte[] Fitted(byte[] src){
        int size=SkinAtlas.SizeOf(src),scale=size/64;
        byte[] dst=(byte[])src.Clone();
        foreach(var f in faces)for(int y=0;y<f.H*scale;y++)for(int x=0;x<f.W*scale;x++){
            int i=4*((f.Vv*scale+y)*size+f.U*scale+x), j=i+4*scale*(size*f.Dv+f.Du);
            double a=src[j+3]/255.0, under=src[i+3]/255.0*(1-a), total=a+under;
            if(a<=0)continue;
            for(int k=0;k<3;k++)dst[i+k]=(byte)Math.Round((src[j+k]*a+src[i+k]*under)/total);
            dst[i+3]=(byte)Math.Round(total*255);
        }
        return dst;
    }
    static Frame[] PosedFrames(PreviewPose pose){
        var frames=new Frame[boxes.Count];
        for(int part=0;part<frames.Length;part++){
            V rest=boxes[part].Center,pivot=rest,shift=new V();
            double angle=pose.GetValue(part)*Math.PI/180.0;
            switch(part){
                case 0:
                    pivot=new V(0,24,0);angle=-angle;
                    // Lift the head for neck inspection without changing its box.
                    shift=new V(0,pose.GetValue(0)*.12,0);break;
                case 2:case 3:
                    pivot=new V(part==2?5:-5,23,0);break;
                case 4:case 5:
                    pivot=new V(rest.X,12,0);break;
            }
            if(part==3||part==5)angle=-angle;
            frames[part]=new Frame(rest,pivot,angle,part==0,shift);
        }
        return frames;
    }
    static bool ClipRay(double p,double d,double half,ref double near,ref double far){
        if(Math.Abs(d)<1e-8)return Math.Abs(p)<=half;
        double a=(-half-p)/d,b=(half-p)/d;
        near=Math.Max(near,Math.Min(a,b));far=Math.Min(far,Math.Max(a,b));return near<far;
    }
    static bool Occluded(V point,V towardCamera,int target,Frame[] frames){
        for(int i=0;i<frames.Length;i++){
            if(i==target)continue;
            var p=frames[i].LocalDir(point-frames[i].Center);var d=frames[i].LocalDir(towardCamera);
            var half=boxes[i].Half;double near=.0001,far=double.PositiveInfinity;
            if(ClipRay(p.X,d.X,half.X,ref near,ref far)&&ClipRay(p.Y,d.Y,half.Y,ref near,ref far)&&
                ClipRay(p.Z,d.Z,half.Z,ref near,ref far))return true;
        }
        return false;
    }
    static double VisibleArea(V[] samples,V direction,int part,Frame[] frames,double facing){
        int visible=0;
        foreach(var sample in samples)if(!Occluded(sample,direction,part,frames))visible++;
        return visible*facing;
    }
    internal static void FaceDirection(int part,int side,PreviewPose pose,out double yaw,out double pitch){
        var f=faces[part*6+side];var best=f.Normal;
        if(pose!=null&&!pose.IsNeutral){
            var frames=PosedFrames(pose);var frame=frames[part];
            var n=frame.Dir(f.Normal);var right=frame.Dir(f.Right);var down=frame.Dir(f.Down);
            var samples=new V[16];var origin=frame.Point(f.Origin);
            for(int y=0;y<4;y++)for(int x=0;x<4;x++)
                samples[y*4+x]=origin+right*((x+.5)*f.W/4)+down*((y+.5)*f.H/4);
            best=n;
            double score=VisibleArea(samples,n,part,frames,1);
            // The front-on view can be hidden behind the other leg or the head.
            // Try increasingly oblique views and favour visible projected area.
            for(int ring=1;ring<=4;ring++){
                double a=ring*Math.PI/9,cos=Math.Cos(a),sin=Math.Sin(a);
                if(samples.Length*cos<=score)break;
                for(int k=0;k<8;k++){
                    double azimuth=k*Math.PI/4;
                    var dir=n*cos+(right*Math.Cos(azimuth)+down*Math.Sin(azimuth))*sin;
                    double value=VisibleArea(samples,dir,part,frames,cos);
                    if(value>score){score=value;best=dir;}
                }
            }
        }
        yaw=Math.Atan2(best.X,best.Z);
        pitch=Math.Atan2(best.Y,Math.Sqrt(best.X*best.X+best.Z*best.Z));
    }
    static double PosedScale(Frame[] frames,int width,int height){
        // Use a rotation-independent envelope so orbiting a posed character does
        // not change the apparent limb length. Keep the original minimum frame.
        double halfWidth=12,halfHeight=18;
        for(int i=0;i<frames.Length;i++){
            var h=boxes[i].Half;var frame=frames[i];
            for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2){
                var p=frame.Center+frame.Dir(new V(x*h.X,y*h.Y,z*h.Z));
                double radial=p.X*p.X+p.Z*p.Z;
                halfWidth=Math.Max(halfWidth,Math.Sqrt(radial)+.75);
                halfHeight=Math.Max(halfHeight,Math.Sqrt(radial+(p.Y-16)*(p.Y-16))+.75);
            }
        }
        return Math.Min(width/(2*halfWidth),height/(2*halfHeight));
    }
    internal static byte[] Render(byte[] tex,int width,int height,double yaw,double pitch,double zoom=1,short[] hits=null,PreviewPose pose=null){
        return RenderProfile(tex,width,height,yaw,pitch,zoom,hits,pose,null);
    }
    internal static byte[] RenderProfile(byte[] tex,int width,int height,double yaw,double pitch,double zoom,short[] hits,PreviewPose pose,string bodyProfile){
        var output=new byte[width*height*4];
        RenderInto(tex,width,height,yaw,pitch,zoom,hits,pose,bodyProfile,output,new double[width*height]);
        return output;
    }
    // The live preview owns its buffers. Export and library callers still receive
    // independent RGBA arrays, never a reference to a future frame.
    internal static void RenderInto(byte[] tex,int width,int height,double yaw,double pitch,double zoom,
        short[] hits, PreviewPose pose, string bodyProfile, byte[] output, double[] depth){
        int size=SkinAtlas.SizeOf(tex),scale=size/64;
        Array.Clear(output,0,output.Length);
        if(hits!=null)Array.Clear(hits,0,hits.Length);
        for(int i=0;i<depth.Length;i++)depth[i]=Double.NegativeInfinity;
        var frames=pose==null||pose.IsNeutral?null:PosedFrames(pose);
        double cy=Math.Cos(yaw),sy=Math.Sin(yaw),cp=Math.Cos(pitch),sp=Math.Sin(pitch);
        double s=zoom*(frames==null?Math.Min(width/24.0,height/36.0):PosedScale(frames,width,height));
        Func<V,V> project=delegate(V p){double z=p.X*sy+p.Z*cy;return new V(s*(p.X*cy-p.Z*sy),s*(-p.Y*cp+z*sp),p.Y*sp+z*cp);};
        for(int index=0;index<faces.Count;index++){
            var f=faces[index];V normal=f.Normal,origin=f.Origin,rightAxis=f.Right,downAxis=f.Down;
            if(Blockmate.Shared.ClothingProfile.IsFemale(bodyProfile)&&(index==6||index==8||index==9)){
                RenderTorsoFace(f,project,width,height,tex,size,depth,output,hits);
                continue;
            }
            if(frames!=null){
                var frame=frames[index/6];normal=frame.Dir(normal);origin=frame.Point(origin);
                rightAxis=frame.Dir(rightAxis);downAxis=frame.Dir(downAxis);
            }
            if(project(normal).Z<0.00001)continue;
            V a=project(origin+new V(0,-16,0))+new V(width/2.0,height/2.0,0),b=project(rightAxis),c=project(downAxis);
            double det=b.X*c.Y-b.Y*c.X;if(Math.Abs(det)<1e-9)continue;
            double bx=b.X*f.W,by=b.Y*f.W,cx=c.X*f.H,ccy=c.Y*f.H;
            int left=Math.Max(0,(int)Math.Floor(a.X+Math.Min(0,bx)+Math.Min(0,cx))),top=Math.Max(0,(int)Math.Floor(a.Y+Math.Min(0,by)+Math.Min(0,ccy)));
            int right=Math.Min(width,(int)Math.Ceiling(a.X+Math.Max(0,bx)+Math.Max(0,cx))),bottom=Math.Min(height,(int)Math.Ceiling(a.Y+Math.Max(0,by)+Math.Max(0,ccy)));
            for(int y=top;y<bottom;y++)for(int x=left;x<right;x++){
                double rx=x+.5-a.X, ry=y+.5-a.Y, u=(rx*c.Y-ry*c.X)/det,v=(b.X*ry-b.Y*rx)/det;
                if(u<0||v<0||u>=f.W||v>=f.H)continue;
                // When arms or legs meet the torso their front planes can coincide.
                // Break numerical ties in the model's stable part order.
                int at=y*width+x;double z=a.Z+b.Z*u+c.Z*v;if(z<=depth[at]+(frames==null?0:1e-8))continue;
                int uv=((f.Vv*scale+(int)(v*scale))*size+f.U*scale+(int)(u*scale))*4;
                if(tex[uv+3]==0)continue;
                depth[at]=z;
                if(hits!=null)hits[at]=(short)(uv/4+1);
                CopyPixel(tex, uv, output, at*4);
            }
        }
    }
    // The back, top and base stay flat. On the three affected faces use the
    // same UV-diagonal triangles as the pet; colour and picking share depth/UVs.
    static void CopyPixel(byte[] src,int source,byte[] dst,int dest){
        dst[dest]=src[source];
        dst[dest+1]=src[source+1];
        dst[dest+2]=src[source+2];
        dst[dest+3]=src[source+3];
    }
    static void RenderTorsoFace(Face face,Func<V,V> project,int width,int height,byte[] tex,int size,double[] depth,byte[] output,short[] hits){
        var projected=new V[face.W+1,face.H+1];
        for(int v=0;v<=face.H;v++)for(int u=0;u<=face.W;u++){
            V p=face.Origin+face.Right*u+face.Down*v;
            p.Z+=Blockmate.Shared.ClothingProfile.Depth((int)(p.X+4),(int)(24-p.Y),p.Z);
            projected[u,v]=project(p+new V(0,-16,0))+new V(width/2.0,height/2.0,0);
        }
        for(int v=0;v<face.H;v++)for(int u=0;u<face.W;u++){
            var a=projected[u,v];var c=projected[u+1,v+1];
            RasterTorsoTriangle(a,projected[u+1,v],c,true,face,u,v,width,height,tex,size,depth,output,hits);
            RasterTorsoTriangle(a,c,projected[u,v+1],false,face,u,v,width,height,tex,size,depth,output,hits);
        }
    }
    static void RasterTorsoTriangle(V a,V b,V c,bool upper,Face f,int u,int v,int width,int height,byte[] tex,int size,double[] depth,byte[] output,short[] hits){
        double bx=b.X-a.X,by=b.Y-a.Y,cx=c.X-a.X,cy=c.Y-a.Y;
        double det=bx*cy-by*cx;if(det<=1e-9)return;
        int left=Math.Max(0,(int)Math.Floor(Math.Min(a.X,Math.Min(b.X,c.X))));
        int right=Math.Min(width,(int)Math.Ceiling(Math.Max(a.X,Math.Max(b.X,c.X))));
        int top=Math.Max(0,(int)Math.Floor(Math.Min(a.Y,Math.Min(b.Y,c.Y))));
        int bottom=Math.Min(height,(int)Math.Ceiling(Math.Max(a.Y,Math.Max(b.Y,c.Y))));
        int scale=size/64;
        for(int y=top;y<bottom;y++)for(int x=left;x<right;x++){
            double rx=x+.5-a.X,ry=y+.5-a.Y,t=(rx*cy-ry*cx)/det,k=(bx*ry-by*rx)/det;
            if(t < -1e-9||k < -1e-9||t+k>1+1e-9)continue;
            int at=y*width+x;double z=a.Z+(b.Z-a.Z)*t+(c.Z-a.Z)*k;
            if(z<=depth[at]+1e-8)continue;
            double du=upper?t+k:t,dv=upper?k:t+k;
            int tu=Math.Min(f.W*scale-1,(int)((u+Math.Max(0,du))*scale+1e-9));
            int tv=Math.Min(f.H*scale-1,(int)((v+Math.Max(0,dv))*scale+1e-9));
            int pixel=(f.Vv*scale+tv)*size+f.U*scale+tu;
            if(tex[pixel*4+3]==0)continue;
            depth[at]=z;if(hits!=null)hits[at]=(short)(pixel+1);
            CopyPixel(tex, pixel*4, output, at*4);
        }
    }
}
