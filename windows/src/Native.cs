using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace VoiceDive
{
    internal static partial class Native
    {
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window,int id);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr window,int command);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window,out int process);
        [DllImport("user32.dll")] internal static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window,out Box rect);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder text,int max);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder text,int max);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref InputInfo info);
        [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint count, Input[] inputs,int size);
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,IntPtr wparam,IntPtr lparam,uint flags,uint ms,out UIntPtr result);
        internal delegate bool EnumProc(IntPtr hwnd,IntPtr arg);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumProc proc,IntPtr arg);
        [StructLayout(LayoutKind.Sequential)] internal struct Box { internal int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct GuiInfo
        {
            internal int Size,Flags;
            internal IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;
            internal Box CaretRect;
        }
        [StructLayout(LayoutKind.Sequential)] struct InputInfo { internal uint Size,Time; }
        [StructLayout(LayoutKind.Sequential)] struct Input { internal uint Type; internal Union Data; }
        [StructLayout(LayoutKind.Explicit)] struct Union
        {
            [FieldOffset(0)] internal Keyboard Keyboard;
            [FieldOffset(0)] internal Mouse Mouse;
        }
        [StructLayout(LayoutKind.Sequential)] struct Keyboard
        {
            internal ushort Key,Code;
            internal uint Flags,Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)] struct Mouse
        {
            internal int X,Y;
            internal uint Data,Flags,Time;
            internal UIntPtr Extra;
        }

        internal static string Title(IntPtr hwnd)
        {
            var t = new StringBuilder(512); GetWindowText(hwnd,t,t.Capacity); return t.ToString();
        }
        internal static string ClassName(IntPtr hwnd)
        {
            var t = new StringBuilder(128); GetClassName(hwnd,t,t.Capacity); return t.ToString();
        }
        internal static IntPtr Focus(uint thread)
        {
            var info = new GuiInfo { Size=Marshal.SizeOf(typeof(GuiInfo)) };
            return thread != 0 && GetGUIThreadInfo(thread,ref info) ? info.Focus : IntPtr.Zero;
        }
        internal static uint LastInput()
        {
            var info = new InputInfo { Size=8 };
            return GetLastInputInfo(ref info) ? info.Time : 0;
        }
        internal static bool Down(Keys key) { return (GetAsyncKeyState((int)key) & 0x8000) != 0; }
        internal static bool Busy()
        {
            return Down(Keys.ControlKey) || Down(Keys.Menu) || Down(Keys.ShiftKey) || Down(Keys.LWin) || Down(Keys.RWin) ||
                Down(Keys.LButton) || Down(Keys.RButton) || Down(Keys.Escape);
        }
        static Input Stroke(Keys key, bool up, ushort code = 0)
        {
            var s = new Input { Type=1 };
            s.Data.Keyboard.Key = (ushort)key;
            s.Data.Keyboard.Code = code;
            bool ext = key == Keys.Left || key == Keys.Right || key == Keys.PageDown || key == Keys.PageUp ||
                key == Keys.Home || key == Keys.End || key == Keys.VolumeMute || key == Keys.VolumeDown || key == Keys.VolumeUp;
            s.Data.Keyboard.Flags = (up ? 2u : 0u) | (key == Keys.None ? 4u : ext ? 1u : 0u);
            return s;
        }
        static void Send(Input[] events)
        {
            uint sent = SendInput((uint)events.Length,events,Marshal.SizeOf(typeof(Input)));
            if (sent == events.Length) return;
            // A partially accepted chord must never leave Ctrl, Alt or Shift held down.
            if (sent != 0)
            {
                for (int i=(int)sent-1;i>=0;i--)
                {
                    var k = events[i].Data.Keyboard;
                    if ((k.Flags & 2) == 0)
                        SendInput(1,new[]{Stroke((Keys)k.Key,true,k.Code)},Marshal.SizeOf(typeof(Input)));
                }
            }
            throw new InvalidOperationException("Windows 拒絕模擬輸入，請使用一般權限視窗。");
        }
        internal static void Shortcut(Keys combo)
        {
            var keys = new System.Collections.Generic.List<Keys>();
            if ((combo & Keys.Control) != 0) keys.Add(Keys.ControlKey);
            if ((combo & Keys.Shift) != 0) keys.Add(Keys.ShiftKey);
            if ((combo & Keys.Alt) != 0) keys.Add(Keys.Menu);
            keys.Add(combo & Keys.KeyCode);
            var inputs = new Input[2*keys.Count];
            for (int i=0; i<keys.Count; i++)
            {
                inputs[i] = Stroke(keys[i],false);
                inputs[inputs.Length-1-i] = Stroke(keys[i],true);
            }
            Send(inputs);
        }
        internal static void TypeText(string text)
        {
            // Send UTF-16 in one batch without changing the user's clipboard or keyboard layout.
            var events = new Input[text.Length*2];
            for (int i=0; i<text.Length; i++)
            {
                events[2*i] = Stroke(Keys.None,false,text[i]);
                events[2*i+1] = Stroke(Keys.None,true,text[i]);
            }
            Send(events);
        }
        internal static void Scroll(IntPtr window,IntPtr focus,int steps)
        {
            Box b;
            if (!GetWindowRect(window,out b)) throw new InvalidOperationException("視窗無法捲動。");
            var p = Cursor.Position;
            var child = WindowFromPoint(p);
            if (child != window && !IsChild(window,child))
            {
                p = new Point((b.Left+b.Right)/2,(b.Top+b.Bottom)/2);
                child = WindowFromPoint(p);
                if (child != window && !IsChild(window,child)) child = focus;
            }
            var pos = new IntPtr((p.X & 65535) | (p.Y << 16));
            UIntPtr result;
            if (GetForegroundWindow()!=window || (child!=window && !IsChild(window,child)) ||
                SendMessageTimeout(child,0x020A,new IntPtr((-120*steps)<<16),pos,2,500,out result)==IntPtr.Zero)
                throw new InvalidOperationException("視窗沒有回應捲動要求。");
        }
    }
}
