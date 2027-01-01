using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace VoiceDive
{
    internal static partial class Native
    {
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Box box);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Point p);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);

        // Only the short-lived capture thread changes awareness, never WinForms' layout thread.
        internal sealed class PixelScope : IDisposable
        {
            readonly IntPtr previous;
            internal PixelScope()
            {
                previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
                if (previous==IntPtr.Zero) throw new InvalidOperationException("無法確認顯示比例，已停止畫面辨識。");
            }
            public void Dispose() { SetThreadDpiAwarenessContext(previous); }
        }
        internal static Rectangle Client(IntPtr hwnd)
        {
            Box rect;
            var p=Point.Empty;
            uint affinity;
            if (IsIconic(hwnd) || !GetClientRect(hwnd,out rect) || !ClientToScreen(hwnd,ref p) ||
                (GetWindowDisplayAffinity(hwnd,out affinity) && affinity!=0))
                throw new InvalidOperationException("此視窗已最小化或禁止擷取。");
            int w=rect.Right-rect.Left,h=rect.Bottom-rect.Top;
            if (w<48 || h<36 || w>8192 || h>8192 || (long)w*h>20000000)
                throw new InvalidOperationException("視窗尺寸超出支援範圍，請調整後再試。");
            var region=new Rectangle(p.X,p.Y,w,h);
            if (!VirtualDesktop().Contains(region))
                throw new InvalidOperationException("請將目標視窗完整移入螢幕。");
            return region;
        }
        static Rectangle VirtualDesktop()
        {
            return new Rectangle(GetSystemMetrics(76),GetSystemMetrics(77),GetSystemMetrics(78),GetSystemMetrics(79));
        }
        internal static Bitmap WindowPixels(Target target,Rectangle area,CancellationToken token)
        {
            target.Check(true); token.ThrowIfCancellationRequested();
            if (Client(target.Window)!=area) throw new InvalidOperationException("視窗已移動。");
            var image=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            try
            {
                bool ok;
                using (var g=Graphics.FromImage(image))
                {
                    var dc=g.GetHdc();
                    // PW_CLIENTONLY | PW_RENDERFULLCONTENT. Never fall back to grabbing the desktop.
                    try { ok=PrintWindow(target.Window,dc,3); }
                    finally { g.ReleaseHdc(dc); }
                }
                token.ThrowIfCancellationRequested(); target.Check(true);
                if (!ok || Client(target.Window)!=area || Blank(image))
                    throw new InvalidOperationException("視窗未提供有效影像，請確認內容已載入且允許擷取。");
                return image;
            }
            catch { image.Dispose(); throw; }
        }
        internal static bool Blank(Bitmap image)
        {
            Color first=image.GetPixel(0,0);
            for (int y=0;y<image.Height;y+=Math.Max(1,image.Height/96))
                for (int x=0;x<image.Width;x+=Math.Max(1,image.Width/128))
                {
                    Color c=image.GetPixel(x,y);
                    if (Math.Abs(c.R-first.R)+Math.Abs(c.G-first.G)+Math.Abs(c.B-first.B)>24) return false;
                }
            return true;
        }
        internal static bool OwnsPoint(Target target,Point screen)
        {
            IntPtr hit=WindowFromPoint(screen);
            int pid; GetWindowThreadProcessId(hit,out pid);
            return pid==target.Pid && (hit==target.Window || GetAncestor(hit,2)==target.Window);
        }
        internal static int NormalizePixel(int position,int origin,int extent)
        {
            if (extent<2 || position<origin || position-origin>=extent)
                throw new InvalidDataException("點擊位置不在桌面範圍。");
            return (int)Math.Floor(((position-origin)+0.5)*65536.0/extent);
        }
        internal static void ClickPixel(Target target,Point screen,CancellationToken token)
        {
            var desktop=VirtualDesktop();
            var events=new Input[3];
            events[0].Data.Mouse.X=NormalizePixel(screen.X,desktop.X,desktop.Width);
            events[0].Data.Mouse.Y=NormalizePixel(screen.Y,desktop.Y,desktop.Height);
            events[0].Data.Mouse.Flags=0xC001; // ABSOLUTE | VIRTUALDESK | MOVE
            events[1].Data.Mouse.Flags=2;
            events[2].Data.Mouse.Flags=4;
            if (!OwnsPoint(target,screen)) throw new InvalidOperationException("目標被遮住，已取消。");
            target.Check(true); token.ThrowIfCancellationRequested();
            int size=Marshal.SizeOf(typeof(Input));
            uint sent=SendInput(3,events,size);
            if (sent==2) SendInput(1,new[]{events[2]},size);
            if (sent!=3) throw new InvalidOperationException("Windows 未完成滑鼠點擊。");
        }
    }
}
