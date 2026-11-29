(() => {
  'use strict';
  const size = 64, length = size * size * 4;
  const parts = [
    ['Head', 0, 28, 0, 8, 8, 8, 0, 0],
    ['Torso', 0, 18, 0, 8, 12, 4, 16, 16],
    ['LeftArm', 6, 18, 0, 4, 12, 4, 32, 48],
    ['RightArm', -6, 18, 0, 4, 12, 4, 40, 16],
    ['LeftLeg', 2, 6, 0, 4, 12, 4, 16, 48],
    ['RightLeg', -2, 6, 0, 4, 12, 4, 0, 16]
  ];
  const faces = parts.flatMap(([part, x, y, z, w, h, d, ox, oy]) => {
    const make = (side, normal, right, up, width, height, u, v, offset) => {
      const origin = [x, y, z].map((value, axis) => value + normal[axis] * offset
        - right[axis] * width / 2 + up[axis] * height / 2);
      return {part, side, normal, origin, right, up, width, height, u, v};
    };
    return [
      make('front', [0,0,1], [1,0,0], [0,1,0], w,h,ox+d,oy+d,d/2),
      make('back', [0,0,-1], [-1,0,0], [0,1,0], w,h,ox+d*2+w,oy+d,d/2),
      make('right', [-1,0,0], [0,0,1], [0,1,0], d,h,ox,oy+d,w/2),
      make('left', [1,0,0], [0,0,-1], [0,1,0], d,h,ox+d+w,oy+d,w/2),
      make('top', [0,1,0], [1,0,0], [0,0,-1], w,d,ox+d,oy,h/2),
      make('bottom', [0,-1,0], [1,0,0], [0,0,1], w,d,ox+d+w,oy,h/2)
    ];
  });
  const base = new Uint8Array(size * size);
  for (const face of faces)
    for (let row = 0; row < face.height; row++)
      base.fill(1, (face.v+row)*size+face.u, (face.v+row)*size+face.u+face.width);
  // Classic wide-arm atlas offsets from each base part to its matching jacket,
  // sleeve, trouser or hat. Keep every source texel in the editable document.
  const layerOffset={Head:[32,0],Torso:[0,16],LeftArm:[16,0],RightArm:[0,16],LeftLeg:[-16,0],RightLeg:[0,16]};
  const partLabel={Head:'头部',Torso:'上身',LeftArm:'左臂',RightArm:'右臂',LeftLeg:'左腿',RightLeg:'右腿'};
  const sideLabel={front:'前',back:'后',right:'右',left:'左',top:'顶',bottom:'底'};
  function region(x,y){
    for(const face of faces){
      for(const outer of [false,true]){
        const [dx,dy]=outer?layerOffset[face.part]:[0,0];
        const u=x-face.u-dx,v=y-face.v-dy;
        if(u>=0 && u<face.width && v>=0 && v<face.height)return partLabel[face.part]+'·'+sideLabel[face.side]+(outer?'外层':'');
      }
    }
    return '留白区';
  }
  function fitted(pixels){
    const output=pixels.slice();
    for(const face of faces){
      const [dx,dy]=layerOffset[face.part];
      for(let y=0;y<face.height;y++)for(let x=0;x<face.width;x++){
        const index=((face.v+y)*size+face.u+x)*4, outer=index+(dy*size+dx)*4;
        const alpha=pixels[outer+3]/255;
        if(alpha===0)continue;
        const underneath=pixels[index+3]/255*(1-alpha), total=alpha+underneath;
        for(let c=0;c<3;c++)output[index+c]=(pixels[outer+c]*alpha+pixels[index+c]*underneath)/total;
        output[index+3]=255*total;
      }
    }
    return output;
  }
  function template() {
    const pixels = new Uint8ClampedArray(length);
    for (const face of faces) {
      for (let row=0; row<face.height; row++) for (let col=0; col<face.width; col++) {
        let color = [100,135,139,255];
        if (face.part === 'Head') {
          color = [219,202,173,255];
          if (face.side === 'top' || (face.side !== 'bottom' && row <= 2)) color = row===2 ? [98,97,106,255] : [85,86,98,255];
          if (face.side === 'front' && row === 4 && (col === 2 || col === 5)) color = [52,58,65,255];
        } else if (face.part === 'Torso' && !['top','bottom'].includes(face.side)) {
          if (row < 2 || (face.side==='front' && col===2 && row<5)) color=[224,169,87,255];
          else if (face.side==='front' && col>=5 && col<=6 && row>=4 && row<=5) color=[65,105,110,255];
          else if (row===10) color=[73,102,105,255];
        } else if (face.part.includes('Arm')) {
          if (face.side==='bottom' || (face.side!=='top' && row >= 9)) color = [219,202,173,255];
          else if (row === 8) color = [216,170,99,255];
        } else if (face.part.includes('Leg')) color = row >= 10 || face.side==='bottom' ? [80,74,70,255] : [81,94,115,255];
        const shade=({front:1,back:.92,left:.86,right:.89,top:1.05,bottom:.78})[face.side];
        const index=((face.v+row)*size+face.u+col)*4;
        pixels.set([color[0]*shade,color[1]*shade,color[2]*shade,255],index);
      }
    }
    return pixels;
  }
  const same = (first, second) => first.every((value, i) => value === second[i]);
  const inside = (x,y) => Number.isInteger(x) && Number.isInteger(y) && x>=0 && x<size && y>=0 && y<size;
  const offset = (x,y) => (y*size+x)*4;
  class Document {
    constructor(pixels, original = pixels) {
      if (pixels.length !== length || original.length !== length) throw Error('像素数据尺寸错误。');
      this.pixels = new Uint8ClampedArray(pixels); this.original = new Uint8ClampedArray(original);
      this.past = []; this.future = []; this.start = null;
    }
    begin() { if (!this.start) this.start = this.pixels.slice(); }
    finish(cancel = false) {
      if (!this.start) return false;
      const old = this.start; this.start = null;
      if (cancel) { this.pixels.set(old); return false; }
      if (same(old,this.pixels)) return false;
      this.past.push(old); if(this.past.length > 64) this.past.shift(); this.future.length=0; return true;
    }
    undo() {
      if (this.start || !this.past.length) return false;
      this.future.push(this.pixels); this.pixels = this.past.pop(); return true;
    }
    redo() {
      if (this.start || !this.future.length) return false;
      this.past.push(this.pixels); this.pixels = this.future.pop(); return true;
    }
    color(x,y) { return inside(x,y) ? this.pixels.slice(offset(x,y),offset(x,y)+4) : null; }
    write(x,y,color) {
      if (!this.start || !inside(x,y)) return;
      const index = offset(x,y);
      this.pixels.set(color ?? (base[index/4] ? this.original.subarray(index,index+4) : [0,0,0,0]), index);
    }
    line(x0,y0,x1,y1,color) {
      if (!inside(x0,y0) || !inside(x1,y1)) return;
      const dx=Math.abs(x1-x0), dy=-Math.abs(y1-y0), sx=x0<x1?1:-1, sy=y0<y1?1:-1;
      let error=dx+dy;
      for (;;) {
        this.write(x0,y0,color); if(x0===x1 && y0===y1) break;
        const twice=2*error; if(twice>=dy){error+=dy; x0+=sx;} if(twice<=dx){error+=dx; y0+=sy;}
      }
    }
    fill(x,y,color) {
      if (!this.start || !inside(x,y)) return;
      const old=this.color(x,y); if (same(old,color)) return;
      const queue=[y*size+x]; this.write(x,y,color);
      while(queue.length) {
        const here=queue.pop(), px=here%size, py=Math.floor(here/size);
        for(const [nx,ny] of [[px-1,py],[px+1,py],[px,py-1],[px,py+1]])
          if(inside(nx,ny) && same(old,this.color(nx,ny))) { this.write(nx,ny,color);queue.push(ny*size+nx); }
      }
    }
  }
  function render(pixels,width,height,yaw,pitch,zoom=1) {
    const output = new Uint8ClampedArray(width*height*4), depth = new Float32Array(width*height).fill(-Infinity);
    const scale=Math.min(width/24,height/36)*zoom, cy=Math.cos(yaw),sy=Math.sin(yaw), cp=Math.cos(pitch),sp=Math.sin(pitch);
    function rotate([x,y,z]) {
      const forward=x*sy+z*cy;
      return [scale*(x*cy-z*sy),scale*(-y*cp+forward*sp),y*sp+forward*cp];
    }
    for (const face of faces) {
      const visibility=rotate(face.normal)[2]; if(visibility<=0.00001) continue;
      const corner=rotate([face.origin[0],face.origin[1]-16,face.origin[2]]);
      corner[0]+=width/2;corner[1]+=height/2;
      const dx=rotate(face.right), dy=rotate(face.up.map(value=>-value));
      const det=dx[0]*dy[1]-dy[0]*dx[1]; if(Math.abs(det)<1e-8)continue;
      const bx=dx[0]*face.width, ex=dy[0]*face.height, by=dx[1]*face.width, ey=dy[1]*face.height;
      const x0=Math.max(0,Math.floor(corner[0]+Math.min(0,bx)+Math.min(0,ex)));
      const y0=Math.max(0,Math.floor(corner[1]+Math.min(0,by)+Math.min(0,ey)));
      const x1=Math.min(width,Math.ceil(corner[0]+Math.max(0,bx)+Math.max(0,ex)));
      const y1=Math.min(height,Math.ceil(corner[1]+Math.max(0,by)+Math.max(0,ey)));
      for(let py=y0;py<y1;py++) for(let px=x0;px<x1;px++) {
        const rx=px+.5-corner[0], ry=py+.5-corner[1];
        const u=(rx*dy[1]-ry*dy[0])/det, v=(dx[0]*ry-dx[1]*rx)/det;
        if(u<0 || v<0 || u>=face.width || v>=face.height)continue;
        const id=py*width+px, z=corner[2]+dx[2]*u+dy[2]*v;if(z<=depth[id])continue;
        const texel=offset(face.u+Math.floor(u),face.v+Math.floor(v));
        depth[id]=z;output[id*4]=pixels[texel];output[id*4+1]=pixels[texel+1];output[id*4+2]=pixels[texel+2];output[id*4+3]=255;
      }
    }
    return output;
  }
  globalThis.SkinModel=Object.freeze({size,length,faces,base,template,Document,render,fitted,region});
})();
