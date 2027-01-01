using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Windows.Forms;

namespace VoiceDive
{
    internal sealed partial class MainWindow : Form
    {
        readonly Panel[] pages = new Panel[5];
        readonly Button[] navigation = new Button[5];
        readonly RecognizerInfo[] engines = Speech.Recognizers();
        readonly string[] voices = Speech.Voices();
        readonly Wave wave = new Wave();
        readonly Overlay hud = new Overlay();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Timer clock = new Timer { Interval=65 };
        Label state, hint, status, preview, usage, engineInfo, settingsInfo, wordInfo, cloudState;
        Button listen;
        TextBox entry, output, model, key, words;
        ComboBox recognizers, speakers;
        CheckBox dictate, speak, cloud, clearKey;
        NumericUpDown rate;
        ToolStripMenuItem listenItem;
        Preferences prefs;
        bool loadFailed;
        string startupError="";
        internal MainWindow(Brain service=null)
        {
            brain=service ?? new Brain();
            try { prefs=Store.Load(); }
            catch { prefs=new Preferences(); loadFailed=true; startupError="無法讀取設定，已採用本機模式。原檔未更動。"; }
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            Text="VoiceDive  ·  Windows"; Name="VoiceDive"; Font=UI.Font(15);
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
            BackColor=UI.Light; ClientSize=new Size(720,582);
            AutoScroll=true;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var header=UI.Add(this,new Panel { BackColor=Color.White },0,0,720,66);
            UI.Add(header,new PictureBox { Image=Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom },23,15,36,36);
            UI.Text(header,"VoiceDive",68,10,145,44,24,true);
            var titles=new[]{"控制台","口令","常用詞","設定","畫面"};
            for (int i=0;i<pages.Length;i++)
            {
                int index=i;
                navigation[i]=UI.Button(header,titles[i],226+index*95,13,90,40,()=>SelectPage(index));
                pages[i]=UI.Add(this,new Panel { BackColor=UI.Light,Visible=false },0,66,720,480);
            }
            BuildConsole(); BuildGuide(); BuildWords(); BuildSettings(); BuildVision();
            status=UI.Text(this,"",24,545,675,30,14,false,UI.Gray);
            SelectPage(0);
            ear.Playing=()=>mouth.Speaking;
            ear.Heard+=Heard;
            ear.Level+=level=>wave.Level=level;
            ear.Rejected+=delegate {
                if (active==null && !closing && !mouth.Speaking && ear.Running)
                    Report("沒有聽清楚，請放慢語速，再說一次。");
            };
            ear.Ended+=reason=>{ CancelWork(); UpdateListening(); Report(reason); };
            clock.Tick+=Tick;
            var menu=new ContextMenuStrip();
            menu.Items.Add("顯示 VoiceDive",null,delegate { RestoreWindow(); });
            listenItem=(ToolStripMenuItem)menu.Items.Add("開始聆聽",null,delegate { Toggle(); });
            menu.Items.Add("停止並取消",null,delegate { Stop(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("結束 VoiceDive",null,delegate { Close(); });
            tray.Icon=Icon; tray.Text="VoiceDive"; tray.ContextMenuStrip=menu;
            tray.DoubleClick+=delegate { RestoreWindow(); };
            Resize+=delegate { if (WindowState==FormWindowState.Minimized) Hide(); };
            ShowPreferences(); UpdateListening();
        }
        void BuildConsole()
        {
            var page=pages[0];
            var hero=UI.Card(page,18,146); hero.BackColor=UI.Navy;
            UI.Add(hero,wave,20,24,130,96);
            state=UI.Text(hero,"待命中",170,23,285,48,28,true,Color.White);
            hint=UI.Text(hero,"Ctrl + Alt + Space",171,73,315,46,15,false,Color.FromArgb(184,214,241));
            listen=UI.Button(hero,"開始聆聽",493,33,154,48,Toggle);
            listen.BackColor=UI.Mint; listen.ForeColor=UI.Navy;
            UI.Button(hero,"縮到通知區",493,88,154,32,()=>WindowState=FormWindowState.Minimized).BackColor=UI.Pale;
            var command=UI.Card(page,178,116);
            UI.Text(command,"文字口令",18,10,111,29,16,true);
            UI.Text(command,"輸入後先看預覽，按「執行」才會動作。",126,10,520,29,14,false,UI.Gray);
            entry=UI.Field(command,"文字口令",19,47,488,30); entry.MaxLength=2000;
            entry.TextChanged+=delegate { UpdatePreview(); };
            UI.Button(command,"執行",520,42,132,36,RunTyped,true);
            preview=UI.Text(command,"",19,80,633,29,14,false,UI.Gray);
            var activity=UI.Card(page,308,168);
            UI.Text(activity,"最近結果",18,9,165,30,16,true);
            cloudState=UI.Text(activity,"",205,9,445,30,14,false,UI.Gray);
            cloudState.TextAlign=ContentAlignment.MiddleRight;
            output=UI.Field(activity,"最近結果",19,46,633,102,true);
            output.BorderStyle=BorderStyle.None; output.ReadOnly=true; output.BackColor=Color.White;
            output.Text="先試試「開啟記事本」，再把游標放進記事本，說「輸入今天是晴天」，核對後說「確認執行」。\r\n\r\n按 Esc 取消動作，連按兩下 Esc 停止聆聽。關閉視窗會結束程式。";
            UpdatePreview();
        }
        void UpdatePreview()
        {
            var c=Commands.Parse(entry.Text);
            preview.Text=String.IsNullOrWhiteSpace(entry.Text) ? "例如「打開小算盤」或「往下滑」" :
                ((c.NeedsWindow || c.Type==Kind.Plan) ? "倒數 3 秒切換視窗 · " : "") +
                (c.UsesScreen && c.Type!=Kind.ReadScreen ? "影像上傳前會先預覽 · " : c.Confirm ? "需確認 · " : "") + (Store.Sensitive(entry.Text) ? "疑似敏感內容" : c.Preview);
        }
        void BuildGuide()
        {
            var card=UI.Card(pages[1],18,458);
            UI.Text(card,"常用口令",20,10,180,38,21,true);
            UI.Text(card,"點選範例可帶入控制台預覽。",212,12,430,34,14,false,UI.Gray);
            string[,] rows={
                {"程式","打開記事本","打開小算盤","切到記事本"},
                {"捲動","往下滑","往上滑一點","回到頂部"},
                {"瀏覽","開新分頁","下一個分頁","重新整理"},
                {"編輯","全選","複製","貼上"},
                {"聽寫","輸入，大家好","朗讀選取文字","儲存"},
                {"視窗","最小化","點擊搜尋","按下 Enter"},
                {"語音","開啟語音回覆","再來一次","停止聆聽"},
                {"雲端","問助理，什麼是雲端","助理操作，放大兩次","輸入上一個回答"}
            };
            for (int r=0;r<rows.GetLength(0);r++)
            {
                UI.Text(card,rows[r,0],20,56+43*r,65,36,15,true,UI.Gray);
                for (int col=1;col<=3;col++)
                {
                    string sample=rows[r,col];
                    var b=UI.Button(card,sample,85+(col-1)*190,56+43*r,182,36,delegate {
                        SelectPage(0); entry.Text=sample; entry.Focus(); entry.SelectAll();
                    });
                    b.Font=UI.Font(14,true);
                }
            }
            UI.Text(card,"需要確認時說「確認執行」或按提示的快捷鍵。說「取消」或按 Esc 可中止。",20,407,640,38,14,false,UI.Gray);
        }
        void BuildWords()
        {
            var card=UI.Card(pages[2],18,458);
            UI.Text(card,"本機常用詞",20,10,300,40,21,true);
            UI.Text(card,"只替換聽寫文字，不會改寫口令或上傳字典。例如「- 歐卡 = Orca」。",20,53,630,30,15,false,UI.Gray);
            UI.Text(card,"也能說「記住，我說歐卡就是 Orca」及「忘掉歐卡」。",20,84,630,30,15,false,UI.Gray);
            words=UI.Field(card,"常用詞 Markdown",21,127,630,246,true);
            words.AcceptsReturn=true; words.MaxLength=16000;
            wordInfo=UI.Text(card,"",20,392,360,45,14,false,UI.Gray);
            UI.Button(card,"重新載入",388,393,124,40,LoadWords);
            UI.Button(card,"儲存常用詞",521,393,130,40,delegate {
                try { Store.SaveWords(words.Text); words.Modified=false; wordInfo.Text="已儲存至本機"; }
                catch (InvalidDataException ex) { wordInfo.Text=ex.Message; }
                catch { wordInfo.Text="寫入失敗，請檢查檔案權限。"; }
            },true);
            LoadWords();
        }
        void LoadWords()
        {
            try { words.Text=Store.Words; words.Modified=false; wordInfo.Text="memory.md  ·  僅限本機"; }
            catch { wordInfo.Text="無法讀取 memory.md，請檢查原檔。"; }
        }
        void BuildSettings()
        {
            var card=UI.Card(pages[3],18,458);
            UI.Text(card,"語音與聽寫",20,9,180,35,20,true);
            engineInfo=UI.Text(card,"",214,11,440,33,14,false,UI.Gray);
            UI.Text(card,"辨識語言",20,53,90,30);
            recognizers=UI.Combo(card,"辨識語言",115,54,230);
            foreach (var e in engines) recognizers.Items.Add(e.Culture.NativeName+" · "+e.Culture.Name);
            if (engines.Length==0) recognizers.Items.Add("未安裝辨識引擎");
            dictate=UI.Check(card,"自由聽寫與自訂口令",371,52,270);
            UI.Text(card,"回覆聲音",20,94,90,30);
            speakers=UI.Combo(card,"回覆聲音",115,96,230);
            speakers.Items.AddRange(voices);
            if (voices.Length==0) speakers.Items.Add("未安裝語音");
            speak=UI.Check(card,"語音回覆",371,94,132);
            UI.Text(card,"語速",515,94,53,30);
            rate=UI.Add(card,new NumericUpDown { Minimum=-5,Maximum=5,AccessibleName="語速" },574,96,72,30);
            UI.Add(card,new Panel { BackColor=UI.Light },20,144,631,2);
            UI.Text(card,"OpenRouter",20,153,171,36,20,true);
            cloud=UI.Check(card,"啟用付費雲端功能",209,156,215);
            usage=UI.Text(card,"",428,156,224,32,13,false,UI.Gray);
            UI.Text(card,"文字口令只傳送問題。「畫面」需另外啟用並逐張確認。金鑰以 Windows 帳戶加密。",20,192,635,40,14,false,UI.Gray);
            UI.Text(card,"模型 ID",20,243,90,30);
            model=UI.Field(card,"OpenRouter 模型 ID",114,244,533,30);
            UI.Text(card,"API 金鑰",20,283,90,30);
            key=UI.Field(card,"OpenRouter API 金鑰",114,285,349,30); key.UseSystemPasswordChar=true;
            clearKey=UI.Check(card,"移除既有金鑰",486,283,170);
            settingsInfo=UI.Text(card,"",20,318,630,48,14,false,UI.Gray);
            UI.Button(card,"開啟資料夾",20,389,138,43,delegate {
                try { Directory.CreateDirectory(Store.Root); System.Diagnostics.Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+Store.Root+"\""); }
                catch { settingsInfo.Text="無法開啟資料夾。"; }
            });
            UI.Button(card,"試聽",384,389,114,43,delegate {
                var test=prefs.Copy(); test.Rate=(int)rate.Value;
                test.Voice=voices.Length==0 ? "" : voices[speakers.SelectedIndex];
                try { mouth.Say("你好，我是你的語音助理。",test); }
                catch { settingsInfo.Text="試聽失敗，請檢查音訊輸出。"; }
            });
            UI.Button(card,"儲存設定",507,389,144,43,SaveSettings,true);
        }
        void ShowPreferences()
        {
            recognizers.SelectedIndex=Math.Max(0,Array.FindIndex(engines,i=>i.Id==prefs.Recognizer));
            speakers.SelectedIndex=Math.Max(0,Array.IndexOf(voices,prefs.Voice));
            dictate.Checked=prefs.Dictation; speak.Checked=prefs.Speak; rate.Value=prefs.Rate;
            model.Text=prefs.Model; cloud.Checked=prefs.Cloud;
            visionModel.Text=prefs.VisionModel; visionEnabled.Checked=prefs.Vision;
            UpdateVisionStatus();
            key.Clear(); clearKey.Checked=false;
            engineInfo.Text=engines.Length==0 ? "僅可使用文字口令" : "Windows 桌面語音辨識 · 本機處理";
            settingsInfo.Text=String.IsNullOrEmpty(prefs.ProtectedKey) ? "尚未儲存金鑰。本機操作不需要金鑰。" : "已有加密金鑰。留白可保留原金鑰。";
            cloudState.Text=prefs.Cloud ? "OpenRouter 已啟用  ·  僅指定口令連線" : "本機模式  ·  雲端已關閉";
            usage.Text="本次工作階段 "+tokens+" tokens";
        }
        void SaveSettings()
        {
            try
            {
                var p=prefs.Copy();
                p.Recognizer=engines.Length==0 ? "" : engines[recognizers.SelectedIndex].Id;
                p.Voice=voices.Length==0 ? "" : voices[speakers.SelectedIndex];
                p.Speak=speak.Checked; p.Dictation=dictate.Checked; p.Rate=(int)rate.Value;
                p.Model=model.Text.Trim(); p.Cloud=cloud.Checked;
                if (!p.Cloud || clearKey.Checked) p.Vision=false;
                if (clearKey.Checked) p.SetKey("");
                else if (key.Text.Trim().Length>0) p.SetKey(key.Text);
                if (p.Cloud && (!Brain.ValidModel(p.Model) || String.IsNullOrEmpty(p.Key())))
                { settingsInfo.Text="使用雲端需填妥模型 ID 和金鑰。移除金鑰前請先停用雲端。"; return; }
                if (loadFailed && MessageBox.Show("原設定無法讀取，確定以目前內容取代？","VoiceDive",MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                Stop(); Store.Save(p,clearKey.Checked); prefs=p; loadFailed=false; ShowPreferences();
                settingsInfo.Text="已儲存。請用控制台顯示的快捷鍵或按鈕開始聆聽。";
            }
            catch { settingsInfo.Text="無法儲存，請檢查 Windows 帳戶、金鑰或檔案權限。"; }
        }
        void SelectPage(int index)
        {
            for (int i=0;i<pages.Length;i++)
            {
                pages[i].Visible=i==index;
                navigation[i].BackColor=i==index ? UI.Pale : Color.White;
                navigation[i].ForeColor=i==index ? UI.Blue : UI.Gray;
            }
            if (index==3 && (ear.Running || active!=null)) Stop();
            if (index!=3 && key!=null) key.Clear();
        }
    }
}
