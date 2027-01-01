using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace VoiceDive
{
    internal enum Kind { Unknown, ListenOff, Cancel, Repeat, Voice, Help, Launch, Switch, Scroll,
        Shortcut, Minimize, Maximize, Dictate, Click, Ask, Plan, Remember, Forget, Answer, Relay, ReadSelection,
        ReadScreen, ScreenQuestion, Locate, VisualClick, VisualTask }

    internal sealed class Command
    {
        internal readonly Kind Type;
        internal readonly string Label, Argument;
        internal readonly Keys Keys;
        internal readonly int Steps;
        internal Command(Kind type, string label, string argument = "", Keys keys = Keys.None, int steps = 0)
        {
            Type = type; Label = label; Argument = argument; Keys = keys; Steps = steps;
        }
        internal bool UsesScreen
        {
            get { return Type==Kind.ReadScreen || Type==Kind.ScreenQuestion || Type==Kind.Locate ||
                Type==Kind.VisualClick || Type==Kind.VisualTask; }
        }
        internal bool NeedsWindow
        {
            get { return UsesScreen || Type == Kind.Scroll || Type == Kind.Shortcut || Type == Kind.Dictate ||
                Type == Kind.Click || Type == Kind.Minimize || Type == Kind.Maximize || Type == Kind.Relay ||
                Type == Kind.ReadSelection || Type == Kind.Answer; }
        }
        internal bool Confirm
        {
            get { return Type == Kind.Click || Type == Kind.Relay || Type == Kind.Answer ||
                (Type == Kind.Shortcut && (Keys == Keys.Enter || Keys == Keys.F5 || Keys == (Keys.Control | Keys.V) ||
                    Keys == (Keys.Control | Keys.S) || Keys == (Keys.Control | Keys.Z) || Keys == (Keys.Control | Keys.Y))); }
        }
        internal string Preview
        {
            get { return Label + (Argument.Length == 0 || Type == Kind.Launch || Type == Kind.Voice || Type == Kind.ReadScreen ? "" : " · " + Argument); }
        }
    }

    internal static class Commands
    {
        static readonly Dictionary<string, Command> Table = new Dictionary<string, Command>();
        internal static readonly string[] Approvals = {"確認執行","confirm action"};
        internal static readonly List<string> Phrases = new List<string>();
        // Only these non-writing commands can be proposed by a model.
        internal static readonly Dictionary<string, Command> Navigation = new Dictionary<string, Command>();
        static void Add(Command c, string names, string id = null)
        {
            foreach (var name in names.Split('|')) { Table[Normalize(name)] = c; Phrases.Add(name); }
            if (id != null) Navigation.Add(id, c);
        }
        static void Key(Keys k, string names, string id = null)
        {
            Add(new Command(Kind.Shortcut, names.Split('|')[0], keys:k), names, id);
        }
        static void App(string id, string names)
        {
            var c = new Command(Kind.Launch, "開啟" + names.Split('|')[0], id);
            foreach (var name in names.Split('|'))
                Add(c, "開"+name+"|開啟"+name+"|打開"+name+"|打开"+name+"|啟動"+name+"|启动"+name+"|open "+name+"|launch "+name);
        }
        static Commands()
        {
            Add(new Command(Kind.ListenOff,"停止聆聽"), "停|停止|停下|暫停|暂停|結束聆聽|停止聆聽|退下|結束會話|结束会话|別聽了|靜音|stop|stop listening|goodbye|pause");
            Add(new Command(Kind.Cancel,"取消"), "取消|算了|不要|cancel|never mind");
            Add(new Command(Kind.Repeat,"再來一次"), "再來一次|再来一次|重複一次|再來|again|do it again");
            Add(new Command(Kind.Voice,"已開啟語音回覆","on"), "開啟語音回覆|打開語音回覆|語音回覆|语音回复|turn on spoken replies");
            Add(new Command(Kind.Voice,"已關閉語音回覆","off"), "關閉語音回覆|關掉語音回覆|关闭语音回复|turn off spoken replies");
            Add(new Command(Kind.Help,"顯示口令"), "顯示口令|口令清單|使用說明|help|show commands");
            Add(new Command(Kind.Answer,"輸入上一個回答"), "輸入上一個回答|輸入上個回答|type last answer");
            Add(new Command(Kind.ReadScreen,"讀取畫面"),"讀取畫面|辨識畫面|讀取螢幕|读取屏幕|read screen|read the screen");
            Add(new Command(Kind.ReadScreen,"朗讀畫面","aloud"),"朗讀畫面|讀出畫面|朗读屏幕|read screen aloud");
            Add(new Command(Kind.ScreenQuestion,"說明畫面","請描述目前視窗的內容和主要操作選項。"),"看畫面|看看畫面|螢幕上有什麼|描述畫面|看屏幕|describe screen|describe the screen");
            Add(new Command(Kind.ReadSelection,"朗讀選取文字"), "朗讀選取文字|朗讀選取內容|讀出選取文字|read selection");
            App("notepad","記事本|记事本|筆記本|notepad");
            App("calc","小算盤|計算機|计算器|calculator");
            App("explorer","檔案總管|文件資源管理器|资源管理器|file explorer|explorer");
            App("paint","小畫家|画图|paint");
            App("settings","設定|設置|设置|settings");
            App("browser","瀏覽器|浏览器|browser");
            Add(new Command(Kind.Minimize,"最小化"), "最小化|縮小視窗|最小化視窗|minimize");
            Add(new Command(Kind.Maximize,"最大化或還原"), "最大化|最大化視窗|放大視窗|還原視窗|maximize");
            Add(new Command(Kind.Scroll,"往下滑",steps:6),"往下滑|往下翻|往下|向下滾動|scroll down","down");
            Add(new Command(Kind.Scroll,"往上滑",steps:-6),"往上滑|往上翻|往上|向上滾動|scroll up","up");
            Add(new Command(Kind.Scroll,"往下滑一點",steps:2),"往下滑一點|往下滑一点|scroll down a bit");
            Add(new Command(Kind.Scroll,"往上滑一點",steps:-2),"往上滑一點|往上滑一点|scroll up a bit");
            Key(Keys.Control | Keys.Home,"回到頂部|回到顶部|滑到最上面|滑到頂|到頂|scroll to top","top");
            Key(Keys.Control | Keys.End,"滑到底部|翻到底部|滑到最下面|滑到底|到底|scroll to bottom","bottom");
            Key(Keys.PageDown,"下一屏|下一畫面|往下翻一頁|page down","page_down");
            Key(Keys.PageUp,"上一屏|上一畫面|往上翻一頁|page up","page_up");
            Key(Keys.Control | Keys.Tab,"下一個分頁|下一個標籤頁|下一个标签页|next tab","next_tab");
            Key(Keys.Control | Keys.Shift | Keys.Tab,"上一個分頁|上一個標籤頁|上一个标签页|previous tab","previous_tab");
            Key(Keys.Control | Keys.T,"開新分頁|新增分頁|新分頁|新建标签页|new tab|open a new tab");
            Key(Keys.Control | Keys.N,"開新視窗|新增視窗|新建窗口|new window");
            Key(Keys.Control | Keys.C,"複製|拷貝|复制|copy");
            Key(Keys.Control | Keys.V,"貼上|粘貼|粘贴|paste");
            Key(Keys.Control | Keys.A,"全選|全选|select all");
            Key(Keys.Control | Keys.Z,"復原|撤銷|撤销|undo");
            Key(Keys.Control | Keys.Y,"重做|redo");
            Key(Keys.Control | Keys.S,"儲存|保存|save");
            Key(Keys.Control | Keys.F,"搜尋|尋找|查找|頁內搜尋|find","find");
            Key(Keys.F5,"重新整理|刷新|重新載入|refresh|reload");
            Key(Keys.Alt | Keys.Left,"上一頁網頁|回上一頁|返回上一頁|后退|go back");
            Key(Keys.Alt | Keys.Right,"前進|前进|go forward");
            Key(Keys.Control | Keys.Oemplus,"放大|放大頁面|zoom in","zoom_in");
            Key(Keys.Control | Keys.OemMinus,"縮小|缩小|縮小頁面|zoom out","zoom_out");
            Key(Keys.F11,"全螢幕|全屏|退出全螢幕|full screen");
            Key(Keys.Enter,"按下 Enter|按 Enter|按下輸入鍵|按回車|回车|press enter");
            Key(Keys.Tab,"下一個輸入框|下一个输入框|按 Tab|press tab|next field","tab");
            Key(Keys.Escape,"按 Esc|關閉彈出視窗|press escape");
            Key(Keys.VolumeUp,"大聲一點|音量大一點|調高音量|音量加大|volume up");
            Key(Keys.VolumeDown,"小聲一點|音量小一點|調低音量|音量減小|volume down");
            Key(Keys.VolumeMute,"切換靜音|切換系統靜音|toggle mute");
        }

        internal static string Normalize(string s)
        {
            var t = Regex.Replace(s.ToLowerInvariant(), @"[\s，。！？、,.!?;；：:~～…""“”'‘’]+", "");
            t = Regex.Replace(t, @"^(?:請你|请你|請|请|麻煩你?|麻烦你?|幫我|帮我|給我|给我|please|canyou|couldyou)+", "");
            return Regex.Replace(t, @"(?:一下子|一下|吧|呀|please)$", "");
        }

        internal static Command Parse(string raw)
        {
            string s = (raw ?? "").Trim();
            if (s.Length == 0 || s.Length > 2000 || s.Any(Char.IsControl)) return Unknown();
            var t = Normalize(s);
            Command c;
            if (Table.TryGetValue(t, out c)) return c;
            var m = Regex.Match(t, @"^(?:再|繼續|继续|網頁|网页|頁面|頁面再|滑鼠|螢幕|畫面)?(?:往|向|朝)?(下|上)(?:滑動|滑动|滾動|滚动|滑|翻|滾|滚|拉|划)(一點點|一点点|一點|一点|半頁|半页|兩頁|两页|三頁|三页)?$");
            if (!m.Success) m = Regex.Match(t, @"^(?:scroll|scrollthepage)(down|up)(abit|alittle|halfapage|twopages|threepages)?$");
            if (m.Success)
            {
                var n = m.Groups[2].Value;
                int steps = n == "" ? 6 : Regex.IsMatch(n,"半|half") ? 4 : Regex.IsMatch(n,"兩|两|two") ? 14 : Regex.IsMatch(n,"三|three") ? 21 : 2;
                bool down = m.Groups[1].Value == "下" || m.Groups[1].Value == "down";
                return new Command(Kind.Scroll, (down ? "向下" : "向上") + "捲動 " + steps + " 格", steps:down ? steps : -steps);
            }
            // Preserve case, spaces and punctuation in the payload, even when it looks like a command.
            s = Regex.Replace(s, @"^(?:(?:請你?|请你?|幫我|帮我|麻煩你?)\s*|please\s+)+", "", RegexOptions.IgnoreCase);
            m = Regex.Match(s, @"^(?:讓|让|跟|告訴|告诉|ask\s+|tell\s+)\s*(Codex|ChatGPT|Claude|Cursor|Gemini|Copilot)(?:(?:說|说|[，,：:\s])+|(?=[\u3400-\u9fff]))\s*(?:to\s+)?(.+)$", RegexOptions.IgnoreCase);
            if (m.Success) return new Command(Kind.Relay, "草稿 → " + m.Groups[1].Value, m.Groups[2].Value);
            foreach (var p in Prefixes)
            {
                m = Regex.Match(s, "^(?:" + p.Item1 + @")\s*[，,：:]?\s*(.+)$", RegexOptions.IgnoreCase);
                if (m.Success && m.Groups[1].Value.Trim().Length > 0)
                    return new Command(p.Item2, p.Item3, m.Groups[1].Value.Trim());
            }
            return Unknown();
        }
        static readonly Tuple<string,Kind,string>[] Prefixes = {
            Tuple.Create(@"看畫面|看看畫面|看螢幕|畫面問答|看屏幕|看画面|ask screen\s+|look at screen\s+", Kind.ScreenQuestion,"畫面問答"),
            Tuple.Create(@"畫面找|在畫面上找|在螢幕上找|視覺定位|在屏幕上找|find on screen\s+", Kind.Locate,"畫面定位"),
            Tuple.Create(@"視覺點擊|畫面點擊|视觉点击|click on screen\s+", Kind.VisualClick,"視覺點擊"),
            Tuple.Create(@"畫面操作|視覺操作|画面操作|视觉操作|screen task\s+", Kind.VisualTask,"畫面操作"),
            Tuple.Create(@"輸入文字|输入文字|輸入|输入|打字|聽寫|type\s+|dictate\s+", Kind.Dictate,"輸入"),
            Tuple.Create(@"切換到|切换到|切到|switch to\s+", Kind.Switch,"切換到"),
            Tuple.Create(@"點一下|點擊|点击|按一下|click\s+", Kind.Click,"點擊"),
            Tuple.Create(@"記住|记住|remember\s+", Kind.Remember,"記住"),
            Tuple.Create(@"忘掉|忘記|忘记|forget\s+", Kind.Forget,"忘掉"),
            Tuple.Create(@"問\s*A\s*I|问\s*A\s*I|請問助理|問助理|ask ai\s+", Kind.Ask,"詢問 AI"),
            Tuple.Create(@"A\s*I\s*操作|助理操作|ai navigate\s+", Kind.Plan,"AI 導覽")
        };
        static Command Unknown() { return new Command(Kind.Unknown, "沒有符合的口令，請查看「口令」"); }
    }
}
