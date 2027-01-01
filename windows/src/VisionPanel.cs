using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoiceDive
{
    internal sealed partial class MainWindow
    {
        TextBox visionModel;
        CheckBox visionEnabled;
        Label visionStatus, visionHelp;

        void BuildVision()
        {
            var page=pages[4];
            var guide=UI.Card(page,18,222);
            UI.Text(guide,"前景視窗辨識",18,11,247,36,21,true);
            visionStatus=UI.Text(guide,"",278,12,375,34,14,true,UI.Blue);
            visionStatus.TextAlign=ContentAlignment.MiddleRight;
            UI.Text(guide,"先選口令，在控制台按「執行」，再於 3 秒內切到要辨識的視窗。",19,51,634,28,15,false,UI.Gray);
            string[] labels={"本機讀字","定位目標","視覺點擊","詢問畫面","逐步操作"};
            string[] examples={"讀取畫面","畫面找，搜尋","視覺點擊，右上角的放大鏡","看畫面，請摘要這個視窗的重點","畫面操作，向下滑一頁並找出下一頁按鈕"};
            for (int i=0;i<examples.Length;i++)
            {
                var sample=examples[i];
                UI.Button(guide,labels[i],19+i*128,91,120,40,delegate {
                    SelectPage(0); entry.Text=sample; entry.Focus(); entry.SelectionStart=sample.Length;
                },i==0);
            }
            UI.Text(guide,"「讀取畫面」僅使用本機 OCR 和介面元件。定位與點擊會先找同名目標。\r\n「看畫面」只回答問題。「畫面操作」一次提議一步，每次上傳與操作都要確認。",19,143,635,65,14,false,UI.Gray);
            var options=UI.Card(page,254,222);
            visionEnabled=UI.Check(options,"啟用 OpenRouter AI 視覺",19,13,322);
            UI.Button(options,"設定金鑰",511,12,141,34,()=>SelectPage(3));
            UI.Text(options,"視覺模型 ID",19,58,120,30);
            visionModel=UI.Field(options,"視覺模型 ID",148,60,504,30); visionModel.MaxLength=135;
            UI.Text(options,"確認後會送出預覽影像、文字與元件位置、問題及本次已做步驟，可能計費。\r\n請避開機密資料。截圖不存檔，按 Esc 即可取消。",19,94,638,59,14,false,UI.Gray);
            visionHelp=UI.Text(options,"",19,159,475,50,14,false,UI.Gray);
            UI.Button(options,"儲存畫面設定",503,164,149,40,SaveVision,true);
        }
        void UpdateVisionStatus()
        {
            visionStatus.Text=prefs.Vision && prefs.Cloud ? "AI 視覺已啟用  ·  逐張確認" : "本機辨識  ·  不上傳畫面";
            visionHelp.Text=prefs.Cloud ? "請使用支援圖片輸入的模型。" : "需使用 AI 時，請先到「設定」啟用 OpenRouter。";
        }
        void SaveVision()
        {
            if (active!=null) { visionHelp.Text="請先按 Esc 結束目前操作。"; return; }
            if (loadFailed) { visionHelp.Text="請先到「設定」修復原有設定。"; return; }
            var p=prefs.Copy();
            p.Vision=visionEnabled.Checked; p.VisionModel=visionModel.Text.Trim();
            if (p.Vision && (!p.Cloud || String.IsNullOrWhiteSpace(p.ProtectedKey)))
            { visionHelp.Text="請先到「設定」啟用 OpenRouter 並儲存金鑰。"; return; }
            if (p.Vision && !Brain.ValidModel(p.VisionModel))
            { visionHelp.Text="請填寫供應商與模型 ID，例如 openai/gpt-4o-mini。"; return; }
            try
            {
                Store.Save(p); prefs=p;
                UpdateVisionStatus(); visionHelp.Text="已儲存畫面設定。";
            }
            catch { visionHelp.Text="寫入失敗，原設定已保留。"; }
        }

        void ShowLocation(ScreenFrame frame,VisionStep step)
        {
            Point pt=step.Point.Value;
            string info="已標示「"+step.Text+"」，未點擊。";
            using (var image=frame.Preview(pt))
                hud.Present("畫面定位  ·  黃圈為目標",info,false,image);
            hideAfter=DateTime.UtcNow.AddSeconds(7);
            output.Text=info; status.Text=info;
            if (prefs.Speak) { try { mouth.Say(info,prefs); } catch { } }
        }

        async Task RunVision(Command c,Target target,CancellationToken token)
        {
            var history=new List<string>();
            var completed=new HashSet<string>();
            bool task=c.Type==Kind.VisualTask;
            bool locate=c.Type==Kind.Locate || c.Type==Kind.VisualClick;
            if (locate && ScreenSafety.Secret(c.Argument)) throw new InvalidDataException("請勿用敏感資訊搜尋畫面。");
            if (c.Type==Kind.VisualClick && ScreenSafety.Unsafe(c.Argument)) throw new InvalidDataException("這個目標需要手動操作。");
            byte[] lastImage=null;
            var lastSize=Size.Empty;
            try
            {
                // A new authenticated frame is mandatory for each step. No continuous screen recording.
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    hud.Hide();
                    status.Text="正在辨識前景視窗…";
                    await target.PinFocus(token);
                    using (var frame=await WindowLens.Capture(target,token))
                    {
                        token.ThrowIfCancellationRequested();
                        if (lastImage!=null && frame.Unchanged(lastImage,lastSize))
                            throw new InvalidOperationException("上一步沒有可見變化，已停止重試。");
                        if (c.Type==Kind.ReadScreen)
                        {
                            string text=frame.Transcript();
                            string method=frame.OcrLanguage=="" ? "本機介面元件 · OCR 不可用" : "本機 OCR · "+frame.OcrLanguage;
                            Report(text,method+" · 完整文字請見控制台",(prefs.Speak || c.Argument=="aloud") && frame.Items.Count>0);
                            status.Text=method+"  ·  "+frame.Items.Count+" 項";
                            return;
                        }

                        var match=locate ? frame.Exact(c.Argument) : null;
                        VisionStep step;
                        if (match!=null) step=VisionStep.At(match);
                        else
                        {
                            if (locate && !(prefs.Cloud && prefs.Vision))
                                throw new InvalidOperationException("找不到唯一的同名目標。可在「畫面」啟用 AI 視覺來定位圖示。");
                            Brain.RequireVision(prefs,c);
                            string prompt=(frame.OcrLanguage=="" ? "未啟用 OCR，無法檢查圖內敏感文字。\r\n" : "")+
                                (c.Type==Kind.ScreenQuestion ? "傳送此圖與問題到 OpenRouter？" : "傳送此圖、OCR 文字及元件位置到 OpenRouter？")+"  ·  "+prefs.VisionModel+
                                "\r\n"+c.Label+"「"+c.Argument+"」"+(history.Count==0 ? "" : "  ·  包含已做的 "+history.Count+" 步");
                            using (var preview=frame.Preview())
                                target=await Confirm(target,prompt,token,preview);
                            await WindowLens.Validate(target,frame,null,token);
                            token.ThrowIfCancellationRequested();
                            Report("正在分析已確認的畫面  ·  Esc 取消","AI 視覺");
                            step=await brain.See(prefs,c,frame,history,token,frame.OcrLanguage=="");
                            token.ThrowIfCancellationRequested();
                            tokens+=step.Tokens; usage.Text="本次工作階段 "+tokens+" tokens";
                            hud.Hide();
                            target.Check(true);
                        }
                        if (step.Action=="answer" || step.Action=="done" || step.Action=="not_found")
                        {
                            if (step.Action=="answer") answer=step.Text;
                            Report(step.Text,step.Action=="answer" ? "畫面問答" : "AI 視覺",prefs.Speak);
                            return;
                        }
                        if (c.Type==Kind.Locate)
                        {
                            await WindowLens.Validate(target,frame,step.Point,token);
                            ShowLocation(frame,step); return;
                        }
                        if (!task && !step.Point.HasValue) throw new InvalidOperationException("找不到明確目標。");
                        if (step.Point.HasValue && ScreenSafety.Unsafe(step.Text))
                            throw new InvalidOperationException("此目標需要手動操作。");
                        string action=step.Point.HasValue ? "點擊「"+step.Text+"」" : step.Text;
                        string identity=step.Action+"|"+step.Text+"|"+step.Point;
                        if (step.Action!="navigate" && !completed.Add(identity))
                            throw new InvalidOperationException("此步驟已執行，已阻止重複操作。");
                        string summary=(task ? "第 "+(history.Count+1)+" 步  ·  " : "")+action+"？"+
                            (step.Point.HasValue ? "  請核對黃圈位置。" : "");
                        using (var preview=frame.Preview(step.Point))
                            target=await Confirm(target,summary,token,preview);
                        await Task.Delay(100,token);
                        if (step.Point.HasValue)
                            await WindowLens.Click(target,frame,step.Point.Value,step.Item,step.Text,token);
                        else
                        {
                            await WindowLens.Validate(target,frame,null,token);
                            await Desktop.Execute(step.Command,target,token);
                        }
                        token.ThrowIfCancellationRequested();
                        if (!task) { Report("已操作 · "+action,"視覺點擊",prefs.Speak); return; }
                        history.Add(action);
                        if (lastImage!=null) Array.Clear(lastImage,0,lastImage.Length);
                        if (history.Count>=6) { Report("已達六步上限，請核對畫面。"); return; }
                        lastImage=(byte[])frame.Pixels.Clone(); lastSize=frame.ImageSize;
                        uint stamp=Native.LastInput();
                        await Task.Delay(650,token);
                        var next=new Target();
                        if (next.Window!=target.Window || next.Pid!=target.Pid || next.InputTime!=stamp)
                            throw new InvalidOperationException("已切換視窗或偵測到手動操作，停止後續辨識。");
                        target=next;
                    }
                }
            }
            finally { if (lastImage!=null) Array.Clear(lastImage,0,lastImage.Length); }
        }
    }
}
