using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("VoiceDive for Windows")]
[assembly: AssemblyProduct("VoiceDive")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyCopyright("Copyright 2026 Kin Gao · Windows port, PolyForm Noncommercial 1.0.0")]

namespace VoiceDive
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var mutex=new Mutex(true,@"Local\VoiceDive.Windows.Session",out first))
            {
                if (!first) { MessageBox.Show("VoiceDive 已開啟，請在工作列通知區按兩下圖示。","VoiceDive"); return; }
                Application.Run(new MainWindow());
            }
        }
    }

    internal sealed partial class MainWindow
    {
        readonly Ear ear=new Ear();
        readonly Mouth mouth=new Mouth();
        readonly Brain brain;
        CancellationTokenSource active;
        TaskCompletionSource<bool> confirmation;
        DateTime expires, lastEscape, hideAfter;
        bool toggleBound, confirmBound, escapeHeld, closing, fullSpeech, keyboardApproval;
        Target pendingTarget;
        string toggleKey="Ctrl + Alt + Space";
        Command previous;
        string answer;
        long tokens;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var area=Screen.FromControl(this).WorkingArea;
            if (Height>area.Height || Width>area.Width)
            {
                AutoScrollMinSize=ClientSize;
                Bounds=new Rectangle(area.Left,area.Top,Math.Min(Width,area.Width),Math.Min(Height,area.Height));
            }
            toggleBound=Native.RegisterHotKey(Handle,1,0x4003,(uint)Keys.Space);
            if (!toggleBound)
            {
                toggleKey="Ctrl + Alt + F8";
                toggleBound=Native.RegisterHotKey(Handle,1,0x4003,(uint)Keys.F8);
            }
            tray.Visible=true; clock.Start();
            UpdateListening();
            if (startupError!="") Report(startupError);
            else if (engines.Length==0) Report("未偵測到桌面語音套件，可先使用文字口令。");
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg==0x0312)
            {
                if (m.WParam.ToInt32()==1) BeginInvoke((Action)Toggle);
                if (m.WParam.ToInt32()==2 && confirmation!=null && !confirmation.Task.IsCompleted)
                {
                    keyboardApproval=true;
                    confirmation.TrySetResult(true);
                }
                return;
            }
            base.WndProc(ref m);
        }
        void RestoreWindow()
        {
            Show(); WindowState=FormWindowState.Normal; Activate();
        }
        void Tick(object sender,EventArgs e)
        {
            if (ear.Running) { wave.Phase+=0.37; wave.Invalidate(); }
            var now=DateTime.UtcNow;
            if (confirmation!=null && !confirmation.Task.IsCompleted)
            {
                bool moved=pendingTarget.Window!=Native.GetForegroundWindow();
                bool otherInput=pendingTarget.InputTime!=Native.LastInput() &&
                    !Native.Down(Keys.ControlKey) && !Native.Down(Keys.Menu);
                if (now>=expires || moved || otherInput) confirmation.TrySetResult(false);
            }
            if (confirmation==null && hud.Visible && now>=hideAfter) hud.Hide();
            bool esc=Native.Down(Keys.Escape);
            if (esc && !escapeHeld && (ear.Running || active!=null || mouth.Speaking))
            {
                if ((now-lastEscape).TotalMilliseconds<650) Stop();
                else { CancelWork(); Report("已取消 · 再按一次 Esc 停止聆聽"); }
                lastEscape=now;
            }
            escapeHeld=esc;
        }
        void Toggle()
        {
            if (closing) return;
            if (ear.Running || active!=null) { Stop(); return; }
            if (pages[3].Visible) { key.Clear(); SelectPage(0); }
            if (engines.Length==0) { Report("請先安裝 Windows 桌面語音辨識套件。"); return; }
            try
            {
                fullSpeech=ear.Start(prefs);
                UpdateListening();
                Report(fullSpeech ? "正在聆聽 · 說「停止聆聽」可關閉" : "正在聆聽 · 僅支援固定口令");
            }
            catch
            {
                UpdateListening();
                Report("無法啟用麥克風。請檢查預設輸入、桌面麥克風權限和語音套件。");
            }
        }
        void UpdateListening()
        {
            bool on=ear.Running;
            state.Text=on ? "聆聽中" : "待命中";
            state.ForeColor=on ? UI.Mint : Color.White;
            hint.Text=(!toggleBound ? "快捷鍵未註冊，請按右側按鈕" : toggleKey+"  切換聆聽")+
                "\r\n"+(on ? (fullSpeech ? "固定口令與自由聽寫" : "固定口令模式") : "麥克風已關閉");
            wave.Listening=on; wave.Invalidate();
            listen.Text=listenItem.Text=on ? "停止聆聽" : "開始聆聽";
            tray.Text="VoiceDive · "+state.Text;
            status.Text=on ? "語音辨識中  ·  連按兩下 Esc 可停止" : "本機語音  ·  "+(engines.Length==0 ? "未安裝語音引擎" : engines[recognizers.SelectedIndex].Culture.Name)+"  ·  最小化後可在通知區開啟";
        }
        void CancelWork()
        {
            if (active!=null) active.Cancel();
            if (confirmation!=null) confirmation.TrySetResult(false);
            mouth.Stop(); hud.Hide();
        }
        void Stop()
        {
            CancelWork();
            try { ear.Stop(); } catch { }
            UpdateListening();
            Report("已停止聆聽");
        }
        void Report(string message,string title="VoiceDive",bool say=false)
        {
            if (closing) return;
            output.Text=message;
            status.Text=message.Replace("\r"," ").Replace("\n"," ");
            if (!ContainsFocus || !Visible)
            {
                hud.Present(title,message);
                hideAfter=DateTime.UtcNow.AddSeconds(message.Length>45 ? 8 : 3);
            }
            if (say)
            {
                try { mouth.Say(message,prefs); }
                catch { status.Text="語音輸出無法使用，請檢查聲音設定。"; }
            }
        }
        void Heard(Target target,string raw,float confidence,bool playback)
        {
            if (closing || !ear.Running) return;
            if (InvokeRequired)
            {
                BeginInvoke((Action)(()=>Heard(target,raw,confidence,playback)));
                return;
            }
            var c=Commands.Parse(raw);
            if (c.Type==Kind.ListenOff) { Stop(); return; }
            if (c.Type==Kind.Cancel) { CancelWork(); Report("已取消"); return; }
            if (playback) return;
            if (confirmation!=null)
            {
                if (confidence>=0.72f && (Commands.Normalize(raw)=="確認執行" || Commands.Normalize(raw)=="confirmaction")) confirmation.TrySetResult(true);
                return;
            }
            if (active!=null) return;
            if (confidence<0.56f) { Report("沒有聽清楚，請再說一次。"); return; }
            if (target==null && (c.NeedsWindow || c.Type==Kind.Plan || c.Type==Kind.Repeat))
            { Report("未取得起始視窗，請再說一次。"); return; }
            Run(c,target,false);
        }
        void RunTyped()
        {
            if (active!=null) { status.Text="上一個操作仍在進行，請按 Esc 取消。"; return; }
            Run(Commands.Parse(entry.Text),null,true);
        }
        async Task<Target> Countdown(CancellationToken token)
        {
            WindowState=FormWindowState.Minimized;
            for (int i=3;i>0;i--)
            {
                Report("請切換到目標視窗  ·  "+i+" 秒後操作  ·  Esc 取消");
                await Task.Delay(1000,token);
            }
            var target=new Target(); target.Check(true); return target;
        }
        async Task<Target> Confirm(Target target,string description,CancellationToken token,Bitmap image=null)
        {
            await target.PinFocus(token);
            token.ThrowIfCancellationRequested();
            pendingTarget=target; keyboardApproval=false;
            confirmation=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            expires=DateTime.UtcNow.AddSeconds(image==null ? 12 : 25);
            try
            {
                confirmBound=Native.RegisterHotKey(Handle,2,0x4003,(uint)Keys.Enter);
                string chord="Ctrl + Alt + Enter";
                if (!confirmBound)
                {
                    chord="Ctrl + Alt + F9";
                    confirmBound=Native.RegisterHotKey(Handle,2,0x4003,(uint)Keys.F9);
                }
                if (!confirmBound)
                {
                    chord="Ctrl + Shift + F9";
                    confirmBound=Native.RegisterHotKey(Handle,2,0x4006,(uint)Keys.F9);
                }
                if (!confirmBound && !ear.Running) throw new InvalidOperationException("無法註冊確認快捷鍵，已取消。Windows 錯誤 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                string how=(confirmBound ? chord : "")+
                    (ear.Running ? (confirmBound ? " 或" : "")+"說「確認執行」" : "")+" · Esc 取消";
                hud.Present(target.App+"  ·  "+how,description,true,image);
                output.Text=description+"\r\n"+how;
                if (!await confirmation.Task) throw new OperationCanceledException();
                // Wait for release of the explicit approval chord without changing focus.
                for (int i=0;i<25 && (Native.Busy() || Native.Down(Keys.Enter));i++) await Task.Delay(40,token);
                token.ThrowIfCancellationRequested();
                return target.AfterApproval(keyboardApproval);
            }
            finally
            {
                confirmation=null; pendingTarget=null;
                if (confirmBound && IsHandleCreated) Native.UnregisterHotKey(Handle,2);
                confirmBound=false; hud.Hide();
            }
        }
        async void Run(Command c,Target target,bool manual)
        {
            if (active!=null || closing) return;
            var current=new CancellationTokenSource();
            active=current;
            var token=current.Token;
            try
            {
                if (c.Type==Kind.Repeat)
                {
                    if (previous==null) { Report("尚無可重複的導覽口令。"); return; }
                    c=previous;
                }
                if (c.Type==Kind.Unknown) { Report(c.Label); return; }
                if (c.Type==Kind.ListenOff) { Stop(); return; }
                if (c.Type==Kind.Cancel) { CancelWork(); Report("已取消"); return; }
                if (c.Type==Kind.Help) { RestoreWindow(); SelectPage(1); return; }
                if (c.Type==Kind.Voice)
                {
                    var updated=prefs.Copy(); updated.Speak=c.Argument=="on";
                    if (!loadFailed) Store.Save(updated);
                    prefs=updated; speak.Checked=prefs.Speak;
                    Report(c.Label,"VoiceDive",prefs.Speak); return;
                }
                if (c.Type==Kind.Remember || c.Type==Kind.Forget)
                {
                    if (words.Modified) { Report("請先儲存或重新載入常用詞。"); return; }
                    Report(Store.ChangeWord(c)); LoadWords(); return;
                }
                if (c.Type==Kind.Launch) { Desktop.Launch(c.Argument); Report(c.Label,"VoiceDive",prefs.Speak); return; }
                if (c.Type==Kind.Switch) { Desktop.Switch(c.Argument); Report("已切換視窗","VoiceDive",prefs.Speak); return; }
                if (c.Type==Kind.Answer)
                {
                    if (String.IsNullOrWhiteSpace(answer)) { Report("還沒有 AI 回答。"); return; }
                    c=new Command(Kind.Answer,c.Label,answer.Replace("\r"," ").Replace("\n"," "));
                }
                if (c.Type==Kind.Dictate) c=new Command(c.Type,c.Label,Store.Correct(c.Argument));
                if (c.UsesScreen)
                {
                    if (c.Type==Kind.ScreenQuestion || c.Type==Kind.VisualTask) Brain.RequireVision(prefs,c);
                    if (manual) target=await Countdown(token);
                    await RunVision(c,target,token);
                    return;
                }
                if (c.Type==Kind.Plan || c.Type==Kind.Ask)
                {
                    if (!prefs.Cloud) { Report("雲端已關閉，請先至設定啟用 OpenRouter。"); return; }
                    if (c.Type==Kind.Plan && manual) target=await Countdown(token);
                    if (c.Type==Kind.Plan) target.Check(true);
                    Report("等待 OpenRouter 回覆  ·  Esc 取消");
                    var reply=await brain.Ask(prefs,c,token);
                    token.ThrowIfCancellationRequested();
                    tokens+=reply.Tokens; usage.Text="本次工作階段 "+tokens+" tokens";
                    if (c.Type==Kind.Ask) { answer=reply.Text; Report(answer,"AI 回覆",prefs.Speak); return; }
                    target=await Confirm(target,reply.Text,token);
                    foreach (var step in reply.Plan)
                    {
                        await Desktop.Execute(step,target,token);
                        var stamp=Native.LastInput();
                        await Task.Delay(280,token);
                        var next=new Target();
                        if (target.Window!=next.Window || next.Pid!=target.Pid || stamp!=next.InputTime)
                            throw new InvalidOperationException("手動操作或視窗已切換，已中止導覽。");
                        target=next;
                    }
                    Report("已完成導覽 · "+reply.Text,"VoiceDive",prefs.Speak); return;
                }
                if (!c.NeedsWindow) return;
                if (manual) target=await Countdown(token);
                if (c.Confirm || (!manual && c.Type==Kind.Dictate)) target=await Confirm(target,c.Preview,token);
                string read=await Desktop.Execute(c,target,token);
                token.ThrowIfCancellationRequested();
                if (c.Type==Kind.Scroll || Commands.Navigation.ContainsValue(c)) previous=c;
                if (read!=null) { Report(read,"朗讀選取文字",true); return; }
                Report("已操作 · "+c.Label,"VoiceDive",prefs.Speak);
            }
            catch (OperationCanceledException) { if (!token.IsCancellationRequested) Report("已取消或等待逾時。"); }
            catch (InvalidDataException ex) { Report(ex.Message); }
            catch (InvalidOperationException ex) { Report(ex.Message); }
            catch (System.Net.Http.HttpRequestException) { Report("無法連上 OpenRouter，請檢查網路。"); }
            catch (Exception) { Report(c.UsesScreen ? "無法安全讀取此視窗。請切換到一般應用程式再試。" : "無法完成操作，請確認權限、設定及目標視窗。"); }
            finally { if (active==current) active=null; current.Dispose(); }
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing=true; clock.Stop(); CancelWork();
            if (toggleBound) Native.UnregisterHotKey(Handle,1);
            if (confirmBound) Native.UnregisterHotKey(Handle,2);
            tray.Visible=false; tray.ContextMenuStrip.Dispose(); tray.Dispose();
            ear.Dispose(); mouth.Dispose(); brain.Dispose(); hud.Dispose(); clock.Dispose();
            base.OnFormClosed(e);
        }
    }
}
