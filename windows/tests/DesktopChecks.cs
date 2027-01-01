using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace VoiceDive
{
    // Only compiled into the test runner. Exercise the real, non-activating approval window.
    internal sealed partial class MainWindow
    {
        internal async Task<int> ExerciseVision(Target target,string path,bool icon=false)
        {
            prefs.Vision=true; prefs.Cloud=true; prefs.SetKey("test-dummy-value");
            using (var timeout=new CancellationTokenSource(50000))
            {
                var pending=RunVision(Commands.Parse(icon ? "視覺點擊，紅色圓形" : "畫面操作，點擊 Search 並查看結果"),target,timeout.Token);
                int prompts=0;
                while (!pending.IsCompleted)
                {
                    await Task.Delay(25);
                    if (confirmation==null || confirmation.Task.IsCompleted) continue;
                    if (pendingTarget.Window!=target.Window || Native.GetForegroundWindow()!=target.Window ||
                        !hud.Visible || !hud.Controls.OfType<PictureBox>().Any(i=>i.Visible && i.Image!=null))
                        throw new Exception("Unexpected vision preview target");
                    Console.WriteLine("Preview ready: "+(prompts+1));
                    if (++prompts==2)
                    {
                        using(var bmp=new Bitmap(hud.Width,hud.Height))
                        {
                            hud.DrawToBitmap(bmp,new Rectangle(Point.Empty,hud.Size));
                            bmp.Save(path,System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    var m=Message.Create(Handle,0x0312,new IntPtr(2),IntPtr.Zero);
                    WndProc(ref m);
                }
                await pending;
                if (!icon && output.Text!="已顯示結果") throw new Exception("Expected fresh result");
                return prompts;
            }
        }
        internal async Task<Target> ExerciseApproval(Target target,bool accept)
        {
            Console.WriteLine("Toggle shortcut: "+(toggleBound ? toggleKey : "none"));
            var pending=Confirm(target,"輸入 · "+new string('字',105),CancellationToken.None);
            while (!pending.IsCompleted && confirmation==null) await Task.Delay(25);
            if (!pending.IsCompleted)
            {
                if (!hud.Visible || Native.GetForegroundWindow()!=target.Window)
                    throw new Exception("Approval UI stole focus or failed to display");
                Console.WriteLine("Approval prompt: "+hud.Controls.OfType<Label>().First(l=>l.Text.Contains("Esc")).Text);
                if (accept)
                {
                    var m=Message.Create(Handle,0x0312,new IntPtr(2),IntPtr.Zero);
                    WndProc(ref m);
                }
                else confirmation.TrySetResult(false);
            }
            return await pending;
        }
    }

    internal static partial class Checks
    {
        static void Fixture()
        {
            Application.EnableVisualStyles();
            using (var f=new Form { Text="VoiceDive test surface",ClientSize=new Size(415,230), StartPosition=FormStartPosition.CenterScreen })
            {
                var input=UI.Field(f,"Draft",20,20,375,40);
                var password=UI.Field(f,"Private",20,70,375,40);
                password.UseSystemPasswordChar=true;
                var results=UI.Text(f,"Preview",165,115,230,47,20,true);
                var dot=UI.Add(f,new PictureBox { Visible=false,AccessibleRole=AccessibleRole.Graphic },301,57,51,51);
                dot.Paint+=(s,e)=>e.Graphics.FillEllipse(Brushes.Red,2,2,46,46);
                dot.MouseClick+=(s,e)=>{ if (Math.Pow(e.X-25,2)+Math.Pow(e.Y-25,2)<20*20) f.Text="Icon hit"; };
                UI.Button(f,"Search",20,123,130,42,delegate {
                    if (password.Visible) { password.Visible=false; f.Text="Invoked"; input.Focus(); }
                    else { dot.Visible=true; results.Text="Results ready"; results.BackColor=Color.LightSkyBlue; f.Text="Results"; }
                });
                UI.Text(f,"VoiceDive · isolated input test",20,177,370,40);
                f.Shown+=delegate { f.Activate(); input.Focus(); };
                var timer=new System.Windows.Forms.Timer { Interval=90000 };
                timer.Tick+=delegate { f.Close(); };
                timer.Start(); Application.Run(f); timer.Dispose();
            }
        }
        static void Spin(int milliseconds)
        {
            var sw=Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds<milliseconds) { Application.DoEvents(); Thread.Sleep(10); }
        }
        static Target TestTarget(Process child)
        {
            var target=new Target();
            Assert(!child.HasExited && target.Pid==child.Id && target.Window==child.MainWindowHandle,
                "only own test window; own process="+(target.Pid==child.Id)+", parent="+(target.Pid==Target.Self)+", no foreground="+(target.Window==IntPtr.Zero));
            return target;
        }
        static void Gui()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var idle=Stopwatch.StartNew();
            var limit=Stopwatch.StartNew();
            var last=Native.LastInput();
            int events=0, moves=0;
            var cursor=Cursor.Position;
            while (idle.ElapsedMilliseconds<6500 && limit.ElapsedMilliseconds<240000)
            {
                Spin(50);
                if (Native.LastInput()!=last) { last=Native.LastInput(); idle.Restart(); events++; }
                if (cursor!=Cursor.Position) { moves++; cursor=Cursor.Position; }
            }
            Console.WriteLine("Input changes "+events+", cursor changes "+moves);
            Assert(idle.ElapsedMilliseconds>=6500,"user idle before opening test UI");
            var mock=new VisionHttp { Fixture=true };
            using (var form=new MainWindow(new Brain(mock)))
            {
                form.Show(); Spin(240);
                Assert(form.Visible && form.Text.Contains("VoiceDive"),"main window");
                foreach (var name in new[]{"口令","設定","常用詞","畫面","控制台"})
                {
                    var item=form.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<Button>()).Single(b=>b.Text==name);
                    item.PerformClick(); Spin(75);
                    using (var bmp=new Bitmap(form.ClientSize.Width,form.ClientSize.Height))
                    {
                        var home=form.Controls.OfType<Panel>().Single(p=>p.Visible && p.Height>200);
                        Assert(home.Controls.Count>0,"visible tab "+name);
                        using (var g=Graphics.FromImage(bmp))
                        {
                            g.Clear(form.BackColor);
                            foreach (var p in form.Controls.OfType<Control>().Where(v=>v.Visible))
                            {
                                using (var panel=new Bitmap(p.Width,p.Height))
                                {
                                    p.DrawToBitmap(panel,new Rectangle(Point.Empty,p.Size));
                                    g.DrawImageUnscaled(panel,p.Location);
                                }
                            }
                        }
                        bmp.Save(Path.Combine(Here,name=="控制台" ? "preview.png" : name=="畫面" ? "vision.png" : name+".png"));
                    }
                }
                var entry=form.Controls.OfType<Panel>().Where(p=>p.Visible).SelectMany(p=>p.Controls.OfType<Panel>())
                    .SelectMany(p=>p.Controls.OfType<TextBox>()).Single(b=>b.AccessibleName=="文字口令");
                entry.Text="往下滑";
                Assert(entry.Parent.Controls.OfType<Label>().Any(l=>l.Text.Contains("倒數")),"command preview");
                form.WindowState=FormWindowState.Minimized; Spin(120);
                Assert(!form.Visible,"minimize to tray");
                form.Show(); form.WindowState=FormWindowState.Normal; form.Activate(); Spin(120);
            // Never exercise another user's window. Every operation is pinned to the new child PID and HWND.
            using (var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--fixture") {
                UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Here }))
            {
                try
                {
                    for (int i=0;i<50 && child.MainWindowHandle==IntPtr.Zero;i++) { Spin(100); child.Refresh(); }
                    Spin(350); child.Refresh();
                    Console.WriteLine("Fixture activation: "+Native.SetForegroundWindow(child.MainWindowHandle)); Spin(200);
                    Target approved;
                    var control=form;
                    {
                        Console.WriteLine("Testing cancel");
                        // Spin() pumps messages without Application.Run. Explicitly restore the UI context for async continuations.
                        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                        Control.CheckForIllegalCrossThreadCalls=true;
                        var deny=control.ExerciseApproval(TestTarget(child),false);
                        while (!deny.IsCompleted) Spin(25);
                        Throws<OperationCanceledException>(()=>deny.GetAwaiter().GetResult(),"cancelled approval");
                        Console.WriteLine("Testing approval");
                        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                        var approve=control.ExerciseApproval(TestTarget(child),true);
                        while (!approve.IsCompleted) Spin(25);
                        approved=approve.GetAwaiter().GetResult();
                        Assert(approved.Window==child.MainWindowHandle,"approval is pinned to fixture");
                        Console.WriteLine("Approval checks complete");
                    }
                    var run=Task.Run(async delegate
                    {
                        // An intervening foreground change must cause the test to fail safely.
                        var dest=TestTarget(child);
                        Console.WriteLine("Input stable before inspection: "+(dest.InputTime==Native.LastInput()));
                        var el=dest.Inspect();
                        Console.WriteLine("UIA: "+el.Current.ControlType.ProgrammaticName);
                        Assert(el.Current.Name=="Draft","fixture field");
                        try
                        {
                            using(var ignored=await WindowLens.Capture(TestTarget(child),CancellationToken.None))
                                throw new Exception("Password elsewhere in window must prevent capture");
                        }
                        catch (InvalidOperationException ex)
                        {
                            Assert(ex.Message.Contains("密碼"),"non-focused password blocks capture");
                        }
                        const string expected="測試 VoiceDive 123!";
                        Console.WriteLine("Typing");
                        await Desktop.Execute(Commands.Parse("輸入，"+expected),approved,CancellationToken.None);
                        await Task.Delay(200);
                        var value=(ValuePattern)el.GetCurrentPattern(ValuePattern.Pattern);
                        Assert(value.Current.Value==expected,"Unicode text");
                        Console.WriteLine("Selecting");
                        await Desktop.Execute(Commands.Parse("全選"),TestTarget(child),CancellationToken.None);
                        await Task.Delay(150);
                        var selected=TestTarget(child);
                        var read=await Desktop.Execute(Commands.Parse("朗讀選取文字"),selected,CancellationToken.None);
                        Assert(read==expected,"read selected text locally");
                        try
                        {
                            await Desktop.Execute(Commands.Parse("輸入，不可覆寫"),selected,CancellationToken.None);
                            throw new Exception("Selection should be protected");
                        }
                        catch (InvalidOperationException) { count++; }
                        Assert(value.Current.Value==expected,"selection retained");
                        Console.WriteLine("Tab");
                        var beforeTab=TestTarget(child);
                        await Desktop.Execute(Commands.Parse("下一個輸入框"),beforeTab,CancellationToken.None);
                        await Task.Delay(180);
                        var secret=TestTarget(child);
                        Assert(AutomationElement.FocusedElement.Current.IsPassword,"fixture private field");
                        Throws<InvalidOperationException>(()=>secret.Inspect(),"deny password");
                        Throws<InvalidOperationException>(()=>beforeTab.Check(false),"stale focus");
                        el.SetFocus(); await Task.Delay(150);
                        var ct=new CancellationTokenSource(); ct.Cancel();
                        try { await Desktop.Execute(Commands.Parse("複製"),TestTarget(child),ct.Token); throw new Exception("Expected cancel"); }
                        catch (OperationCanceledException) { count++; }
                        Console.WriteLine("Invoking");
                        await Desktop.Execute(Commands.Parse("點擊 Search"),TestTarget(child),CancellationToken.None);
                        await Task.Delay(150);
                        Assert(Native.Title(child.MainWindowHandle)=="Invoked","button InvokePattern");
                        await Task.Delay(500);
                    });
                    while (!run.IsCompleted) Spin(25);
                    run.GetAwaiter().GetResult();
                    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                    Console.WriteLine("Vision fixture: active-window OCR, preview, click and observe");
                    var vision=form.ExerciseVision(TestTarget(child),Path.Combine(Here,"preview-approval.png"));
                    while (!vision.IsCompleted) Spin(25);
                    Assert(vision.GetAwaiter().GetResult()==3 && mock.Calls==2,"two image approvals and one action approval");
                    Assert(Native.Title(child.MainWindowHandle)=="Results","vision button invoked exactly once");
                    Console.WriteLine("Vision fixture: locate an unlabelled colored icon in the JPEG");
                    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                    var originalPointer=Cursor.Position;
                    var pointTest=form.ExerciseVision(TestTarget(child),Path.Combine(Here,"icon.png"),true);
                    while (!pointTest.IsCompleted) Spin(25);
                    Assert(pointTest.GetAwaiter().GetResult()==2 && mock.Calls==3,"image and coordinate approvals");
                    Spin(140);
                    Assert(Native.Title(child.MainWindowHandle)=="Icon hit","physical position matched unlabelled target");
                    if (Native.GetForegroundWindow()==child.MainWindowHandle && Native.OwnsPoint(TestTarget(child),Cursor.Position))
                        Cursor.Position=originalPointer;
                }
                finally
                {
                    if (!child.HasExited) { child.CloseMainWindow(); child.WaitForExit(2000); }
                }
            }
            form.Close(); Spin(100);
            }
        }
    }
}
