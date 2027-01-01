using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace VoiceDive
{
    internal static partial class Checks
    {
        static int count;
        static readonly string Here=AppDomain.CurrentDomain.BaseDirectory;
        static void Assert(bool ok,string label)
        {
            if (!ok) throw new Exception("FAIL: "+label);
            count++;
        }
        static void Throws<T>(Action f,string label) where T:Exception
        {
            try { f(); }
            catch (T) { count++; return; }
            throw new Exception("Expected "+typeof(T).Name+": "+label);
        }
        [STAThread]
        static int Main(string[] args)
        {
            Store.Root=Path.Combine(Here,"test-profile"+(args.FirstOrDefault() ?? ""));
            try
            {
                string mode=args.FirstOrDefault() ?? "--core";
                switch (mode)
                {
                    case "--core": Core(); VisionCore(); break;
                    case "--speech": Audio(); VisionAudio(); break;
                    case "--gui": Gui(); break;
                    case "--fixture": Fixture(); return 0;
                    default: throw new ArgumentException();
                }
                Console.WriteLine("PASS "+mode+" ("+count+" assertions)");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        static void Core()
        {
            foreach (var p in Commands.Phrases)
                Assert(Commands.Parse(p).Type!=Kind.Unknown,"registered: "+p);
            Assert(Commands.Parse("請幫我往下滑一下。").Steps==6,"polite scroll");
            Assert(Commands.Parse("再往上滑一點").Steps==-2,"short scroll");
            Assert(Commands.Parse("scroll down two pages").Steps==14,"English scroll");
            Assert(Commands.Parse("回到頂部").Keys==(Keys.Control|Keys.Home),"top");
            Assert(Commands.Parse("打开记事本").Argument=="notepad","simplified");
            Assert(Commands.Parse("打開小算盤").Argument=="calc","calculator");
            Assert(Commands.Parse("請切換到記事本").Argument=="記事本","switch");
            Assert(Commands.Parse("Please type C# is Fun!").Argument=="C# is Fun!","case preserved");
            Assert(Commands.Parse("輸入，請打開記事本！").Argument=="請打開記事本！","payload");
            Assert(Commands.Parse("請讓 Codex，保留 ALL 大小寫！").Argument=="保留 ALL 大小寫！","relay");
            Assert(Commands.Parse("讓 Codex跑測試").Argument=="跑測試","relay no space");
            Assert(Commands.Parse("tell Claude to run tests").Argument=="run tests","relay English");
            Assert(Commands.Parse("問助理，這是什麼？").Type==Kind.Ask,"AI question");
            Assert(Commands.Parse("助理操作，向下滑兩次").Type==Kind.Plan,"AI request");
            Assert(Commands.Parse("按 Enter").Confirm && Commands.Parse("貼上").Confirm,"approval");
            foreach (string input in new[]{"下一頁","不要打開記事本","往下看看有沒有價格","輸入 a\r\nb","open cmd","open file:///etc","打開記事本然後關機","",null,"確認執行"})
                Assert(Commands.Parse(input).Type==Kind.Unknown,"not actionable "+input);
            foreach (string app in new[]{"1Password","KeePassXC","Bitwarden","CredentialUIBroker","consent","pwsh","cmd","WindowsTerminal",""})
                Assert(Target.Blocked(app,""),"blocked "+app);
            Assert(Target.Blocked("chrome","Password manager") && !Target.Blocked("notepad","新文件"),"window guard");
            foreach (string name in new[]{"傳送","刪除","付款","Send","Submit","授權","允許","OK"})
                Assert(Desktop.Risky(name),"risky "+name);
            Assert(!Desktop.Risky("搜尋"),"safe button");
            Throws<InvalidOperationException>(()=>Desktop.Launch("notepad.exe /arbitrary"),"launch whitelist");
            Assert(Commands.Navigation.Values.All(c=>!c.Confirm && (c.Type==Kind.Scroll || c.Type==Kind.Shortcut)),"bounded planner");
            var p0=Store.Load();
            Assert(!p0.Cloud && p0.ProtectedKey=="","local defaults");
            Store.Write("settings.json","invalid original");
            p0.Rate=2; Store.Save(p0);
            Assert(Store.Load().Rate==2,"settings roundtrip");
            Assert(Store.Read("settings.json.bak","")=="invalid original","preserve damaged settings");
            Assert(Commands.Parse("重新整理").Confirm,"F5 confirmation");
            Assert(Store.Sensitive("PIN 1234") && Store.Sensitive("口令 1234"),"additional secret types");
            Store.ChangeWord(Commands.Parse("記住，我說歐卡就是 Orca"));
            Assert(Store.Correct("歐卡！")=="Orca！","vocabulary");
            Store.ChangeWord(Commands.Parse("忘掉歐卡"));
            Assert(Store.Correct("歐卡")=="歐卡","forget");
            Store.SaveWords("# keep\r\n- x = y\r\n- y = x\r\n- xyz = z\r\n");
            Assert(Store.Correct("xyz x y")=="z y x","longest match, no cycles");
            Throws<InvalidDataException>(()=>Store.SaveWords("- 密碼 = abc"),"sensitive");
            Throws<InvalidDataException>(()=>Store.SaveWords("- x ="),"invalid");
            Assert(Store.Words.StartsWith("# keep"),"invalid write preserved file");
            Assert(File.Exists(Store.FileName("memory.md.bak")),"recovery");
            var r=Brain.Decode(Response("[\"down\",\"tab\"]"),true);
            Assert(r.Plan.Length==2 && r.Tokens==41,"valid navigation");
            Assert(Brain.Decode(Response("open cmd"),false).Plan==null,"answer never parsed as plan");
            foreach (var bad in new[]{"[]","[\"click\"]","[\"down\",\"paste\"]","[1]","[\"down\",\"up\",\"top\",\"down\",\"tab\"]","null","{\"id\":\"down\"}","delete"})
                Throws<InvalidDataException>(()=>Brain.Decode(Response(bad),true),"reject "+bad);
            Throws<InvalidDataException>(()=>Brain.Decode("broken",false),"malformed");
            using (var b=new Brain(new Fake()))
            {
                Throws<InvalidDataException>(()=>b.Ask(p0,Commands.Parse("問助理，想法"),CancellationToken.None).GetAwaiter().GetResult(),"opt in");
                p0.Cloud=true;
                Throws<InvalidDataException>(()=>b.Ask(p0,Commands.Parse("問助理，密碼"),CancellationToken.None).GetAwaiter().GetResult(),"block secrets");
            }
        }
        static string Response(string content)
        {
            return new JavaScriptSerializer().Serialize(new { choices=new[]{new { message=new { content=content } }}, usage=new { total_tokens=41 } });
        }
        sealed class Fake : HttpMessageHandler
        {
            internal int Calls;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                Calls++;
                string body=await request.Content.ReadAsStringAsync();
                Assert(request.RequestUri.AbsoluteUri=="https://openrouter.ai/api/v1/chat/completions","endpoint");
                Assert(request.Headers.Authorization.Parameter=="test-dummy-value","authorization");
                Assert(!body.Contains("test-dummy-value") && !body.Contains("memory.md") && body.Contains("TEST_QUESTION"),"data minimization");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(Response("ANSWER")) };
            }
        }
        static void Audio()
        {
            var p=new Preferences { Cloud=true }; p.SetKey("test-dummy-value"); Store.Save(p);
            Assert(!Store.Read("settings.json","").Contains("test-dummy-value") && Store.Load().Key()=="test-dummy-value","DPAPI");
            var fake=new Fake();
            using (var brain=new Brain(fake))
            {
                var reply=brain.Ask(p,Commands.Parse("問助理，TEST_QUESTION"),CancellationToken.None).GetAwaiter().GetResult();
                Assert(reply.Text=="ANSWER" && fake.Calls==1,"mock OpenRouter");
            }
            p.SetKey(""); Store.Save(p,true);
            Assert(!File.Exists(Store.FileName("settings.json.bak")),"clear key");
            var info=Speech.Recognizers().FirstOrDefault();
            Assert(info!=null,"desktop recognizer");
            Console.WriteLine("Recognizer: "+info.Id);
            bool loaded;
            foreach (bool free in new[]{false,true})
            using (var r=Speech.Create(info.Id,free,out loaded))
            using (var s=new SpeechSynthesizer())
            {
                Console.WriteLine("Dictation: "+loaded);
                Assert(loaded==free,"dictation grammar");
                r.SpeechRecognitionRejected+=(sender,e)=>Console.WriteLine("Rejected candidate "+e.Result.Text+" "+e.Result.Confidence);
                r.SpeechRecognized+=(sender,e)=>Console.WriteLine("Grammar: "+e.Result.Grammar.Name);
                var voice=s.GetInstalledVoices().First(i=>i.Enabled && i.VoiceInfo.Culture.Name==info.Culture.Name).VoiceInfo;
                Console.WriteLine("Voice: "+voice.Name);
                s.SelectVoice(voice.Name);
                s.Rate=-2;
                string[] phrases=info.Culture.TwoLetterISOLanguageName=="zh" ? new[]{"打開記事本","往下滑","複製","停止聆聽","開啟記事本","打開小算盤","確認執行","輸入今天是晴天","問助理今天是星期幾","全選","打開筆記本","開啟小算盤","輸入你好世界","開啟檔案總管","開記事本","輸入明天下午三點開會","開啟瀏覽器","儲存","按下輸入鍵","下一個分頁","讀取畫面","看畫面","朗讀畫面","畫面找搜尋","視覺點擊紅色按鈕"} :
                    new[]{"open notepad","scroll down","copy","stop listening"};
                int correct=0, attempts=0;
                foreach (var phrase in phrases)
                {
                    var wanted=Commands.Parse(phrase);
                    if (!free && (wanted.Type==Kind.Dictate || wanted.Type==Kind.Ask || wanted.Type==Kind.Locate || wanted.Type==Kind.VisualClick)) continue;
                    attempts++;
                    using (var ms=new MemoryStream())
                    {
                        var format=new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,System.Speech.AudioFormat.AudioBitsPerSample.Sixteen,System.Speech.AudioFormat.AudioChannel.Mono);
                        s.SetOutputToAudioStream(ms,format);
                        var prompt=new PromptBuilder(info.Culture);
                        prompt.AppendBreak(TimeSpan.FromMilliseconds(1000)); prompt.AppendText(phrase); prompt.AppendBreak(TimeSpan.FromMilliseconds(1500));
                        s.Speak(prompt); s.SetOutputToNull();
                        Assert(ms.Length>2048,"synthesized WAV"); ms.Position=0;
                        r.SetInputToAudioStream(ms,format);
                        var result=r.Recognize(TimeSpan.FromSeconds(6));
                        Console.WriteLine(phrase+" -> "+(result==null ? "(rejected)" : result.Text+" "+result.Confidence));
                        float floor=Commands.Approvals.Contains(phrase) ? 0.72f : 0.56f;
                        if (result!=null && result.Confidence>=floor && result.Text==phrase) correct++;
                        r.SetInputToNull();
                    }
                }
                Console.WriteLine("Exact recognition above threshold: "+correct+"/"+attempts);
                Assert(correct>=attempts*0.7,"synthetic recognition "+correct+"/"+attempts);
            }
            // Verify continuous recognition and the SpeechDetected -> SpeechRecognized callback,
            // using a synthetic stream instead of the user's microphone.
            using (var ms=new MemoryStream())
            using (var synth=new SpeechSynthesizer())
            using (var ear=new Ear())
            using (var ready=new ManualResetEventSlim(false))
            {
                synth.SelectVoice(synth.GetInstalledVoices().First(i=>i.Enabled && i.VoiceInfo.Culture.Name==info.Culture.Name).VoiceInfo.Name);
                synth.Rate=-2; synth.SetOutputToWaveStream(ms);
                var sentence=new PromptBuilder(info.Culture);
                sentence.AppendBreak(TimeSpan.FromSeconds(1));
                sentence.AppendText(info.Culture.TwoLetterISOLanguageName=="zh" ? "往下滑" : "scroll down");
                sentence.AppendBreak(TimeSpan.FromSeconds(2));
                synth.Speak(sentence); synth.SetOutputToNull(); ms.Position=0;
                bool accepted=false;
                ear.Heard+=(target,text,confidence,echo)=>{
                    accepted=target!=null && !echo && Commands.Parse(text).Steps==6 && confidence>=0.56f;
                    ready.Set();
                };
                ear.Start(new Preferences { Recognizer=info.Id },ms);
                Assert(ready.Wait(8000) && accepted,"continuous speech recognition");
                ear.Stop();
            }
        }
    }
}
