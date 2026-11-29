using System.Runtime.InteropServices;

namespace DesktopPet.Windows;

// Native popup menus retain their checkmarks, mnemonics, screen-reader names and system theme.
// Windows borrows these alpha bitmaps until the popup closes.
internal sealed class MenuGlyphs : IDisposable
{
    private readonly List<nint> _bitmaps = new();
    private static readonly Dictionary<int, double[][]> Strokes = new()
    {
        [22] = [[2, 5, 5, 5], [9, 5, 14, 5], [5, 3, 9, 3, 9, 7, 5, 7, 5, 3], [2, 11, 8, 11], [12, 11, 14, 11], [8, 9, 12, 9, 12, 13, 8, 13, 8, 9]],
        [35] = [[5, 2, 2, 2, 2, 14, 5, 14], [5, 8, 14, 8], [10, 4, 14, 8, 10, 12]],
        [36] = [[2, 3, 14, 3, 14, 11, 2, 11, 2, 3], [8, 11, 8, 14], [5, 14, 11, 14]],
        [4] = [[1, 8, 4, 5, 8, 3.5, 12, 5, 15, 8, 12, 11, 8, 12.5, 4, 11, 1, 8], [6.3, 8, 7, 6.5, 9, 6.5, 9.7, 8, 9, 9.5, 7, 9.5, 6.3, 8]],
        [9] = [[7, 2, 3, 2, 3, 14, 7, 14], [6, 8, 14, 8], [10.5, 4.5, 14, 8, 10.5, 11.5]],
        [12] = [[2, 8, 14, 8], [7, 3, 2, 8, 7, 13]],
        [10] = [[2, 8, 14, 8], [9, 3, 14, 8, 9, 13]],
        [11] = [[5, 3, 5, 13], [11, 3, 11, 13]]
    };

    internal MenuGlyphs(nint menu, int screenX, int screenY)
    {
        var contrast = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
        if (SystemParametersInfoW(0x42, contrast.Size, ref contrast, 0) && (contrast.Flags & 1) != 0) return;
        uint dpi = GetDpiForWindow(WindowFromPoint(new NativePoint(screenX, screenY)));
        int size = Math.Clamp((int)Math.Round(16 * (dpi == 0 ? 96 : dpi) / 96d), 16, 64);
        int count = GetMenuItemCount(menu);
        for (int index = 0; index < count; index++)
        {
            int id = GetMenuItemID(menu, index);
            if (!Strokes.TryGetValue(id, out var paths)) continue;
            bool disabled = (GetMenuState(menu, (uint)index, 0x400) & 3) != 0;
            nint bitmap = Bitmap(paths, size, GetSysColor(disabled ? 17 : 7));
            if (bitmap == 0) continue;
            var item = new ItemInfo { Size = (uint)Marshal.SizeOf<ItemInfo>(), Mask = 0x80, Bitmap = bitmap };
            if (SetMenuItemInfoW(menu, (uint)index, true, ref item)) _bitmaps.Add(bitmap);
            else DeleteObject(bitmap);
        }
    }

    private static nint Bitmap(double[][] paths, int size, uint color)
    {
        var segments = new List<(double x, double y, double dx, double dy)>();
        foreach (var path in paths)
        for (int i = 2; i < path.Length; i += 2)
            segments.Add((path[i-2], path[i-1], path[i]-path[i-2], path[i+1]-path[i-1]));
        var pixels = new int[size*size];
        int red = (int)(color & 255), green = (int)(color >> 8 & 255), blue = (int)(color >> 16 & 255);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double px = (x+.5)*16/size, py = (y+.5)*16/size, distance = 16;
            foreach (var line in segments)
            {
                double t = Math.Clamp(((px-line.x)*line.dx+(py-line.y)*line.dy)/(line.dx*line.dx+line.dy*line.dy), 0, 1);
                double rx = px-line.x-t*line.dx, ry = py-line.y-t*line.dy;
                distance = Math.Min(distance, Math.Sqrt(rx*rx+ry*ry));
            }
            int alpha = (int)(255*Math.Clamp(.5+(.7-distance)*size/16, 0, 1));
            pixels[y*size+x] = alpha<<24 | (red*alpha/255)<<16 | (green*alpha/255)<<8 | blue*alpha/255;
        }
        var header = new BitmapHeader { Size=40, Width=size, Height=-size, Planes=1, Bits=32 };
        nint handle = CreateDIBSection(0, ref header, 0, out var data, 0, 0);
        if (handle!=0) Marshal.Copy(pixels, 0, data, pixels.Length);
        return handle;
    }
    public void Dispose(){foreach(var bitmap in _bitmaps) DeleteObject(bitmap);}
    [StructLayout(LayoutKind.Sequential)] private readonly record struct NativePoint(int X, int Y);
    [StructLayout(LayoutKind.Sequential)] private struct HighContrast { public uint Size, Flags; public nint Scheme; }
    [StructLayout(LayoutKind.Sequential)] private struct ItemInfo {
        public uint Size, Mask, Type, State, Id; public nint Submenu, Checked, Unchecked, Data, Text; public uint TextLength; public nint Bitmap;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader {
        public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int Xppm, Yppm; public uint Colors, Important;
    }
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action,uint param,ref HighContrast result,uint flags);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetSysColor(int index);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] private static extern int GetMenuItemID(nint menu,int index);
    [DllImport("user32.dll")] private static extern uint GetMenuState(nint menu,uint item,uint flags);
    [DllImport("user32.dll")] private static extern bool SetMenuItemInfoW(nint menu,uint item,bool byPosition,ref ItemInfo info);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc,ref BitmapHeader info,uint mode,out nint bits,nint file,uint offset);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
}
