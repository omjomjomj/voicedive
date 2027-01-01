using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace VoiceDive
{
    internal static class ScreenSafety
    {
        internal static bool Secret(string text)
        {
            string compact=Regex.Replace(text ?? "",@"[\s\p{Cf}]+","");
            return Store.Sensitive(text ?? "") || Store.Sensitive(compact) ||
                Regex.IsMatch(compact,@"一次性密碼|動態碼|復原碼|助記詞|安全碼|銀行卡|驗證代碼|認證碼|付款資訊|卡片號碼|clientsecret|bearer[a-z0-9._\-]{12,}|-----BEGIN|recoverycode|passphrase|privatekey|[●•]{4,}",RegexOptions.IgnoreCase);
        }
        internal static bool Unsafe(string text)
        {
            string name=ScreenFrame.Clean(text);
            string compact=ScreenFrame.MatchKey(name);
            return Secret(name) || Desktop.Risky(name) || Desktop.Risky(compact) || compact=="是" || compact=="好" ||
                Regex.IsMatch(name+"\n"+compact,@"(?<![a-z])(?:close|cancel subscription|logout|unlock|dismiss|remove|reset|reboot|update now|download|share|upload|connect wallet|execute|run|delete)(?![a-z])|發佈|核准|下載|上傳|分享|儲存變更|關閉|清空|登錄|購物|移至垃圾桶|投票|加入購物車|確定|交易|送信|匯款|啟用權限|授予|執行|傳送|刪除|送出|結帳",RegexOptions.IgnoreCase);
        }
        internal static void CheckWindow(Target target,ScreenFrame frame)
        {
            target.Inspect();
            if (target.Window!=frame.Window || target.Pid!=frame.Pid ||
                Native.Client(target.Window)!=frame.Area || Native.Title(target.Window)!=frame.Title)
                throw new InvalidOperationException("視窗、標題或位置已改變，請重新辨識。");
            if (Secret(frame.Title) || Regex.IsMatch(target.App,@"^(?:mstsc|msrdc|rustdesk|anydesk|teamviewer|credentialui|securesystem|remoteDesktop)$",RegexOptions.IgnoreCase))
                throw new InvalidOperationException("此視窗不適用於畫面辨識。");
            var root=AutomationElement.FromHandle(target.Window);
            if (root==null || root.Current.ProcessId!=target.Pid || root.Current.IsPassword ||
                root.FindFirst(TreeScope.Descendants,new AndCondition(
                    new PropertyCondition(AutomationElement.IsPasswordProperty,true),
                    new PropertyCondition(AutomationElement.IsOffscreenProperty,false)))!=null)
                throw new InvalidOperationException("視窗含密碼欄或無法驗證，未擷取畫面。");
        }
    }

    internal static class WindowLens
    {
        static readonly SemaphoreSlim Workers=new SemaphoreSlim(2,2);
        // A stalled native provider cannot queue unbounded captures. Never return a late result.
        internal static async Task<T> OnWorker<T>(Func<CancellationToken,T> job,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (!Workers.Wait(0)) throw new InvalidOperationException("前一個視窗未回應，請稍後再試。");
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                timeout.CancelAfter(8000);
                var token=timeout.Token;
                var work=Task.Run(()=>{
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        using(var dpi=new Native.PixelScope()) return job(token);
                    }
                    finally { Workers.Release(); }
                });
                if (await Task.WhenAny(work,Task.Delay(Timeout.Infinite,token))!=work)
                {
                    ObserveLate(work);
                    cancel.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("視窗回應逾時，請核對畫面。已啟動的操作可能仍會完成。");
                }
                timeout.Cancel();
                return await work;
            }
        }
        static async void ObserveLate<T>(Task<T> work)
        {
            try { object result=await work.ConfigureAwait(false); if (result is IDisposable) ((IDisposable)result).Dispose(); }
            catch { /* The caller already received a cancellation or timeout. */ }
        }
        internal static Task<ScreenFrame> Capture(Target target,CancellationToken cancel)
        {
            return OnWorker(token=>{
                target.Check(true);
                var frame=new ScreenFrame(Native.Client(target.Window),target.Window,target.Pid,Native.Title(target.Window));
                try
                {
                    ScreenSafety.CheckWindow(target,frame);
                    Collect(frame,token);
                    ScreenSafety.CheckWindow(target,frame);
                    using (var image=Native.WindowPixels(target,frame.Area,token))
                    {
                        frame.Encode(image);
                        try { LocalOcr.Read(frame,image,token); }
                        catch (InvalidDataException) { throw; }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception) { frame.OcrLanguage=""; }
                    }
                    frame.Sort();
                    ScreenSafety.CheckWindow(target,frame);
                    token.ThrowIfCancellationRequested();
                    return frame;
                }
                catch { frame.Dispose(); throw; }
            },cancel);
        }

        static string Role(ControlType type)
        {
            if (type==ControlType.Button || type==ControlType.Hyperlink || type==ControlType.CheckBox ||
                type==ControlType.RadioButton || type==ControlType.TabItem || type==ControlType.MenuItem ||
                type==ControlType.ListItem || type==ControlType.TreeItem || type==ControlType.ComboBox ||
                type==ControlType.Edit || type==ControlType.Image || type==ControlType.Text || type==ControlType.SplitButton)
                return type.ProgrammaticName.Replace("ControlType.","");
            return null;
        }
        static void Collect(ScreenFrame frame,CancellationToken cancel)
        {
            var root=AutomationElement.FromHandle(frame.Window);
            var cache=new CacheRequest();
            foreach(var p in new[]{AutomationElement.NameProperty,AutomationElement.ControlTypeProperty,
                AutomationElement.BoundingRectangleProperty,AutomationElement.IsEnabledProperty,
                AutomationElement.IsPasswordProperty,AutomationElement.ProcessIdProperty,AutomationElement.RuntimeIdProperty,
                TogglePattern.ToggleStateProperty,SelectionItemPattern.IsSelectedProperty}) cache.Add(p);
            cache.TreeScope=TreeScope.Element;
            AutomationElementCollection list;
            using(cache.Activate())
                list=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.IsOffscreenProperty,false));
            if (list.Count>6000) throw new InvalidOperationException("視窗元件過多，請縮小內容範圍。");
            foreach(AutomationElement element in list)
            {
                cancel.ThrowIfCancellationRequested();
                var item=element.Cached;
                if (item.IsPassword) throw new InvalidOperationException("畫面含密碼欄，已停止。");
                if (item.ProcessId!=frame.Pid || !item.IsEnabled) continue;
                var role=Role(item.ControlType);
                if (role==null) continue;
                var box=item.BoundingRectangle;
                if (box.IsEmpty || box.Width<2 || box.Height<2) continue;
                var r=Rectangle.Round(new RectangleF((float)box.X-frame.Area.Left,(float)box.Y-frame.Area.Top,(float)box.Width,(float)box.Height));
                if (!new Rectangle(Point.Empty,frame.Area.Size).Contains(r)) continue;
                string label=ScreenFrame.Clean(item.Name);
                if (ScreenSafety.Secret(label)) throw new InvalidDataException("視窗包含敏感欄位，已停止辨識。");
                if (label.Length==0 || frame.Items.Count>=1200) continue;
                var toggle=element.GetCachedPropertyValue(TogglePattern.ToggleStateProperty,true);
                var selected=element.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty,true);
                string state=toggle is ToggleState ? toggle.ToString() : (Object.Equals(selected,true) ? "selected" : "");
                frame.Add(new ScreenItem { Name=label,Role=role,Bounds=r,State=state,
                    RuntimeId=element.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty,true) as int[] });
            }
        }
        internal static Task<bool> Validate(Target target,ScreenFrame frame,Point? click,CancellationToken cancel)
        {
            return OnWorker(token=>{
                EnsureFresh(target,frame,click,token);
                return true;
            },cancel);
        }
        static void EnsureFresh(Target target,ScreenFrame frame,Point? mark,CancellationToken cancel)
        {
            ScreenSafety.CheckWindow(target,frame);
            using(var current=Native.WindowPixels(target,frame.Area,cancel))
                if (!frame.Matches(current,mark)) throw new InvalidOperationException("畫面內容已變更，請重新辨識。");
            target.Check(true); cancel.ThrowIfCancellationRequested();
        }
        // UIA hit testing often lands on a Text/Image child of an actionable button.
        // Check the live ancestry rather than trusting a label supplied by the model.
        static AutomationElement Resolve(Target target,Point screen,ScreenItem candidate)
        {
            var node=AutomationElement.FromPoint(new System.Windows.Point(screen.X,screen.Y));
            AutomationElement verified=null;
            bool needsId=candidate!=null && candidate.RuntimeId!=null;
            var root=AutomationElement.FromHandle(target.Window);
            for(int depth=0;node!=null && depth<36;depth++)
            {
                var info=node.Current;
                if (info.ProcessId!=target.Pid || info.IsPassword || !info.IsEnabled || info.IsOffscreen)
                    throw new InvalidOperationException("此位置無法安全操作。");
                if (Automation.Compare(root,node))
                {
                    if (verified!=null) return verified;
                    // A custom-drawn canvas may expose the window itself as its sole accessible element.
                    if (!needsId && depth==0 && (info.ControlType==ControlType.Window || info.ControlType==ControlType.Pane) &&
                        info.BoundingRectangle.Contains(screen.X,screen.Y) && !ScreenSafety.Unsafe(info.Name))
                        return node;
                    break;
                }
                var role=Role(info.ControlType);
                if (ScreenSafety.Unsafe(info.Name))
                    throw new InvalidOperationException("此元件需要手動操作。");
                if (needsId && node.GetRuntimeId().SequenceEqual(candidate.RuntimeId))
                {
                    if (ScreenFrame.Clean(info.Name)!=candidate.Name || role!=candidate.Role)
                        throw new InvalidOperationException("目標內容已變更。");
                    verified=node;
                }
                if (!needsId && verified==null && info.BoundingRectangle.Contains(screen.X,screen.Y))
                    verified=node;
                node=TreeWalker.RawViewWalker.GetParent(node);
            }
            throw new InvalidOperationException("目標已變更或無法確認所屬視窗。");
        }
        internal static Task<bool> Click(Target target,ScreenFrame frame,Point point,ScreenItem item,string label,CancellationToken cancel)
        {
            return OnWorker(token=>{
                if (String.IsNullOrWhiteSpace(label) || ScreenSafety.Unsafe(label)) throw new InvalidOperationException("此目標需要手動操作。");
                var screen=frame.Absolute(point);
                EnsureFresh(target,frame,point,token);
                if (!Native.OwnsPoint(target,screen)) throw new InvalidOperationException("目標已被其他視窗遮住。");
                var el=Resolve(target,screen,item);
                if (frame.Items.Any(i=>i.Bounds.Contains(point) && ScreenSafety.Unsafe(i.Name)))
                    throw new InvalidOperationException("此位置包含需手動操作的項目。");
                object invoke;
                bool safeInvoke=item!=null && item.RuntimeId!=null && (item.Role=="Button" || item.Role=="Hyperlink");
                if (safeInvoke && el.TryGetCurrentPattern(InvokePattern.Pattern,out invoke))
                {
                    target.Check(true); token.ThrowIfCancellationRequested();
                    if (!Native.OwnsPoint(target,screen)) throw new InvalidOperationException("目標被遮住。");
                    token.ThrowIfCancellationRequested();
                    ((InvokePattern)invoke).Invoke();
                }
                else Native.ClickPixel(target,screen,token);
                return true;
            },cancel);
        }
    }
}
