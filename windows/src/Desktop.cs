using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace VoiceDive
{
    // Snapshot the destination before recognition/planning. Never redirect a delayed action.
    internal sealed class Target
    {
        internal readonly IntPtr Window, Focus;
        internal readonly int Pid;
        internal readonly string App;
        internal readonly uint InputTime;
        int[] pinnedFocus;
        internal static readonly int Self = Process.GetCurrentProcess().Id;
        internal Target()
        {
            Window = Native.GetForegroundWindow();
            int pid;
            Focus = Native.Focus(Native.GetWindowThreadProcessId(Window,out pid));
            Pid = pid; InputTime = Native.LastInput();
            App = Name(pid);
        }
        internal static string Name(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return p.ProcessName; }
            catch { return ""; }
        }
        internal static bool Blocked(string app, string title)
        {
            return String.IsNullOrEmpty(app) || Regex.IsMatch(app,
                @"^(?:1password.*|bitwarden.*|keepass.*|dashlane.*|lastpass.*|enpass.*|protonpass.*|credentialuibroker|consent|logonui|lockapp|winlogon|securityhealthsystray|cmd|powershell.*|pwsh|conhost|windowsterminal.*|wezterm.*|alacritty|mintty|putty|wt|wsl|bash|ubuntu.*|regedit|taskmgr|mmc|runas)$", RegexOptions.IgnoreCase)
                || Regex.IsMatch(title,@"1password|bitwarden|keepass|dashlane|lastpass|密碼|密码|password|windows security|windows 安全性|使用者帳戶控制|user account control|認證管理員|credential manager",RegexOptions.IgnoreCase);
        }
        internal void Check(bool unchangedInput)
        {
            int pid;
            var thread = Native.GetWindowThreadProcessId(Window,out pid);
            if (Window == IntPtr.Zero || Window != Native.GetForegroundWindow() || pid != Pid ||
                Focus == IntPtr.Zero || Focus != Native.Focus(thread) || !Native.IsWindowVisible(Window))
                throw new InvalidOperationException("視窗或焦點已變更，已取消。");
            if (unchangedInput && InputTime != Native.LastInput())
                throw new InvalidOperationException("偵測到手動輸入，已取消。");
            if (Native.Busy()) throw new InvalidOperationException("請放開按鍵與滑鼠再試。");
            if (Pid == Self || Blocked(App,Native.Title(Window)) || Native.ClassName(Window) == "#32770")
                throw new InvalidOperationException("請切換到一般應用程式，避開密碼、系統對話框及終端機。");
        }
        internal AutomationElement Inspect()
        {
            Check(true);
            var el = AutomationElement.FocusedElement;
            if (el==null || !el.Current.IsEnabled) throw new InvalidOperationException("無法取得有效焦點。");
            var type=el.Current.ControlType;
            // Win32 buttons may omit IsPassword. Only non-editable controls with a known role
            // can use this fallback. An unknown Edit/Document password state is always blocked.
            bool nonText=type==ControlType.Button || type==ControlType.CheckBox || type==ControlType.RadioButton ||
                type==ControlType.TabItem || type==ControlType.Hyperlink || type==ControlType.ListItem ||
                type==ControlType.MenuItem || type==ControlType.TreeItem || type==ControlType.Image ||
                type==ControlType.Text || type==ControlType.Pane || type==ControlType.Window;
            var secure=el.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true);
            if (Object.Equals(secure,true) || (!Object.Equals(secure,false) &&
                (!nonText || secure!=AutomationElement.NotSupported)))
                throw new InvalidOperationException("密碼欄或無法驗證的輸入區，已取消。");
            if (!el.Current.HasKeyboardFocus && !(nonText && new IntPtr(el.Current.NativeWindowHandle)==Focus))
                throw new InvalidOperationException("介面元件尚未取得焦點，請再試一次。");
            if (el.Current.ProcessId != Pid)
                throw new InvalidOperationException("焦點不屬於目前視窗。");
            if (pinnedFocus!=null && !pinnedFocus.SequenceEqual(el.GetRuntimeId()))
                throw new InvalidOperationException("輸入區已變更，已取消。");
            return el;
        }
        internal async Task PinFocus(CancellationToken token)
        {
            var inspect=Task.Run(()=>Inspect().GetRuntimeId(),token);
            if (await Task.WhenAny(inspect,Task.Delay(3000,token))!=inspect)
            {
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("無法驗證目標欄位，已取消。");
            }
            pinnedFocus=await inspect;
            Check(true);
        }
        internal Target AfterApproval(bool keyboard)
        {
            var refreshed=new Target();
            Check(!keyboard);
            if (refreshed.Pid!=Pid || refreshed.Focus!=Focus || refreshed.Window!=Window || pinnedFocus==null)
                throw new InvalidOperationException("目標已變更，已取消。");
            refreshed.pinnedFocus=pinnedFocus;
            return refreshed;
        }
    }

    internal static class Desktop
    {
        internal static void Launch(string id)
        {
            var sys = Environment.SystemDirectory;
            string path;
            switch(id)
            {
                case "notepad": path = Path.Combine(sys,"notepad.exe"); break;
                case "calc": path = Path.Combine(sys,"calc.exe"); break;
                case "paint": path = Path.Combine(sys,"mspaint.exe"); break;
                case "explorer": path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"); break;
                case "settings": Process.Start(new ProcessStartInfo("ms-settings:") { UseShellExecute=true }); return;
                case "browser":
                    path = new[]{ Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
                        .Select(folder => Path.Combine(Environment.GetFolderPath(folder),@"Microsoft\Edge\Application\msedge.exe"))
                        .FirstOrDefault(File.Exists);
                    break;
                default: throw new InvalidOperationException("沒有支援這個程式。");
            }
            if (!File.Exists(path)) throw new InvalidOperationException("找不到程式，請確認已安裝。");
            using (Process.Start(new ProcessStartInfo(path) { UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(path) })) {}
        }
        internal static void Switch(string name)
        {
            var wanted = name.TrimEnd('。','.').Trim().ToLowerInvariant();
            string original=wanted;
            switch (wanted)
            {
                case "記事本": case "记事本": wanted="notepad"; break;
                case "小算盤": case "計算機": wanted="calculator"; break;
                case "檔案總管": wanted="explorer"; break;
                case "微信": wanted="wechat"; break;
                case "瀏覽器": case "edge": wanted="msedge"; break;
            }
            IntPtr match = IntPtr.Zero;
            int count=0;
            Native.EnumWindows((hwnd,arg) =>
            {
                if (!Native.IsWindowVisible(hwnd)) return true;
                int pid; Native.GetWindowThreadProcessId(hwnd,out pid);
                if (pid == Target.Self) return true;
                string title = Native.Title(hwnd);
                if (String.IsNullOrEmpty(title)) return true;
                string app = Target.Name(pid);
                if (!Target.Blocked(app,title) && (String.Equals(app,wanted,StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(title,wanted,StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(title,original,StringComparison.OrdinalIgnoreCase) ||
                    (wanted=="wechat" && String.Equals(app,"Weixin",StringComparison.OrdinalIgnoreCase))))
                { match=hwnd; count++; }
                return count < 2;
            },IntPtr.Zero);
            if (count != 1) throw new InvalidOperationException(count == 0 ? "找不到已開啟的視窗。" : "有多個相符視窗，請指定完整標題。");
            if (Native.IsIconic(match)) Native.ShowWindowAsync(match,9);
            if (!Native.SetForegroundWindow(match)) throw new InvalidOperationException("Windows 不允許切換焦點。");
        }
        internal static bool Risky(string label)
        {
            return Regex.IsMatch(label,@"拨打|撥打|通話|通话|確認|确认|授权|购买|转账|放棄|關閉|关闭|允許|允许|重啟|重启|交易|購物|下單|下单|寄出|傳送|發送|发送|送出|提交|發佈|發布|发布|刪除|删除|移除|清空|清除|覆蓋|格式化|登入|登出|授權|允許|同意|確定|確認|接受|購買|付款|支付|轉帳|轉賬|訂閱|關機|重設|執行|安裝|(?<![a-z])(?:send|submit|publish|delete|remove|erase|pay|buy|purchase|transfer|order|subscribe|accept|approve|allow|confirm|execute|install|sign in|sign out|reset|shutdown|discard|call|restart|close|unsubscribe|uninstall|logout|login|shutdown|checkout)(?![a-z])|^ok$|^yes$",RegexOptions.IgnoreCase);
        }
        static InvokePattern Button(Target target,string name)
        {
            name = name.TrimEnd('。');
            if (name.Length == 0 || Risky(name)) throw new InvalidOperationException("這個按鈕需要手動操作。");
            var root = AutomationElement.FromHandle(target.Window);
            var condition = new AndCondition(
                new PropertyCondition(AutomationElement.NameProperty,name),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                new PropertyCondition(AutomationElement.IsEnabledProperty,true),
                new PropertyCondition(AutomationElement.IsOffscreenProperty,false));
            var matches = root.FindAll(TreeScope.Descendants,condition);
            object pattern;
            if (matches.Count != 1 || matches[0].Current.ProcessId != target.Pid ||
                matches[0].Current.IsPassword || !matches[0].TryGetCurrentPattern(InvokePattern.Pattern,out pattern))
                throw new InvalidOperationException("找不到唯一且可用的同名按鈕。");
            return (InvokePattern)pattern;
        }
        static void Editable(AutomationElement el)
        {
            var type = el.Current.ControlType;
            if (type != ControlType.Edit && type != ControlType.Document)
                throw new InvalidOperationException("請先將游標放在文字輸入區。");
            object value, text;
            bool hasValue = el.TryGetCurrentPattern(ValuePattern.Pattern,out value);
            bool hasText = el.TryGetCurrentPattern(TextPattern.Pattern,out text);
            if (hasValue && ((ValuePattern)value).Current.IsReadOnly)
                throw new InvalidOperationException("這裡是唯讀欄位。");
            if (hasText)
            {
                var selection = ((TextPattern)text).GetSelection();
                if (selection.Length != 1 || selection[0].GetText(1).Length > 0)
                    throw new InvalidOperationException("請取消選取，避免蓋掉原文。");
                var readOnly = selection[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute);
                if (Object.Equals(readOnly,true) || (!hasValue && !Object.Equals(readOnly,false)))
                    throw new InvalidOperationException("無法確認這裡能輸入文字。");
            }
            else if (!hasValue || !String.IsNullOrEmpty(((ValuePattern)value).Current.Value))
                throw new InvalidOperationException("請選用可驗證的空白文字欄位。");
        }

        internal static async Task<string> Execute(Command c, Target target, CancellationToken cancel)
        {
            // UI Automation providers can hang. A late result is never permission to send input.
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                timeout.CancelAfter(4000);
                var token = timeout.Token;
                var work = Task.Run(() => Run(c,target,token),token);
                if (await Task.WhenAny(work,Task.Delay(Timeout.Infinite,token)) != work)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("應用程式回應逾時，已取消。");
                }
                timeout.Cancel();
                return await work;
            }
        }
        static string Run(Command c, Target target, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var el = target.Inspect();
            InvokePattern button = null;
            string text = c.Argument;
            if (c.Type == Kind.Click) button = Button(target,text);
            if (c.Type == Kind.ReadSelection)
            {
                object pattern;
                if (!el.TryGetCurrentPattern(TextPattern.Pattern,out pattern))
                    throw new InvalidOperationException("此應用程式未提供選取內容。");
                var list = ((TextPattern)pattern).GetSelection();
                string read = list.Length == 1 ? list[0].GetText(600) : "";
                if (String.IsNullOrWhiteSpace(read) || Store.Sensitive(read))
                    throw new InvalidOperationException("沒有可朗讀的選取文字。");
                target.Check(true); token.ThrowIfCancellationRequested();
                return read;
            }
            bool writing = c.Type == Kind.Dictate || c.Type == Kind.Relay || c.Type == Kind.Answer;
            if (writing || (c.Type == Kind.Shortcut && c.Keys == (Keys.Control | Keys.V)))
            {
                if (writing && (String.IsNullOrWhiteSpace(text) || text.Length > 2000 || text.Any(Char.IsControl)))
                    throw new InvalidOperationException("僅支援最多 2,000 字的單行文字。");
                if (c.Type == Kind.Relay && !c.Label.EndsWith("→ " + target.App,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("請先切到指定助理的桌面程式輸入框。");
                Editable(el);
            }
            if (!Automation.Compare(el,AutomationElement.FocusedElement))
                throw new InvalidOperationException("輸入焦點已變更。");
            target.Check(true);
            token.ThrowIfCancellationRequested();
            switch (c.Type)
            {
                case Kind.Click: button.Invoke(); break;
                case Kind.Shortcut: Native.Shortcut(c.Keys); break;
                case Kind.Dictate: case Kind.Relay: case Kind.Answer: Native.TypeText(text); break;
                case Kind.Scroll: Native.Scroll(target.Window,target.Focus,c.Steps); break;
                case Kind.Minimize: Native.ShowWindowAsync(target.Window,6); break;
                case Kind.Maximize: Native.ShowWindowAsync(target.Window,Native.IsZoomed(target.Window) ? 9 : 3); break;
                default: throw new InvalidOperationException("不支援此操作。");
            }
            return null;
        }
    }
}
