using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Threading.Tasks;

namespace VoiceDive
{
    internal static class Speech
    {
        internal static RecognizerInfo[] Recognizers()
        {
            try { return SpeechRecognitionEngine.InstalledRecognizers()
                .OrderByDescending(i => i.Culture.Name=="zh-TW").ThenByDescending(i=>i.Culture.Name==CultureInfo.CurrentCulture.Name).ToArray(); }
            catch { return new RecognizerInfo[0]; }
        }
        internal static string[] Voices()
        {
            try
            {
                using (var s = new SpeechSynthesizer())
                    return s.GetInstalledVoices().Where(v=>v.Enabled).Select(v=>v.VoiceInfo)
                        .OrderByDescending(v=>v.Culture.Name=="zh-TW").Select(v=>v.Name).ToArray();
            }
            catch { return new string[0]; }
        }
        internal static SpeechRecognitionEngine Create(string recognizer,bool free,out bool dictation)
        {
            var info = Recognizers().FirstOrDefault(i=>i.Id==recognizer) ?? Recognizers().FirstOrDefault();
            if (info == null) throw new InvalidOperationException("找不到桌面語音辨識引擎，請安裝 Windows 語音套件。");
            var engine = new SpeechRecognitionEngine(info);
            try
            {
                var lang = info.Culture.TwoLetterISOLanguageName;
                var words = Commands.Phrases.Concat(Commands.Approvals).Where(p=>lang=="zh" ? p.Any(ch=>ch>127) : p.All(ch=>ch<128)).Distinct().ToArray();
                // Avoid duplicate pronunciations competing for confidence on the Taiwan engine.
                if (info.Culture.Name=="zh-TW")
                    words = words.Where(p => !p.StartsWith("open ") && !p.StartsWith("launch ") &&
                        !p.Any(ch => "开记计总听输体览滚动页标签显语盖复关贴销选录档设画资浏机这帮个贴见来静栏".IndexOf(ch)>=0)).ToArray();
                var builder = new GrammarBuilder { Culture=info.Culture };
                builder.Append(new Choices(words));
                engine.LoadGrammar(new Grammar(builder){ Name="commands",Weight=1.0f,Priority=10 });
                dictation = false;
                if (free)
                {
                    try
                    {
                        var prefixes = lang=="zh" ? new[] { "輸入","聽寫","打字","點擊","點一下","切到","切換到","記住","忘掉","問助理","助理操作","讓","告訴","看畫面","看螢幕","畫面問答","畫面找","在畫面上找","視覺點擊","畫面操作","視覺操作" }
                            : new[] { "type","dictate","click","switch to","remember","forget","ask AI","AI navigate","tell","ask screen","find on screen","click on screen","screen task" };
                        var payload = new GrammarBuilder { Culture=info.Culture };
                        payload.Append(new Choices(prefixes));
                        payload.AppendDictation();
                        engine.LoadGrammar(new Grammar(payload) { Name="payload",Weight=0.25f });
                        dictation = true;
                    }
                    catch (Exception) { /* Fixed commands still work without a dictation profile. */ }
                }
                engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(480);
                engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(850);
                return engine;
            }
            catch { engine.Dispose(); throw; }
        }
    }

    // Created on the WinForms UI thread. System.Speech posts recognition events to that context.
    internal sealed class Ear : IDisposable
    {
        SpeechRecognitionEngine engine;
        public event Action<Target,string,float,bool> Heard;
        internal Func<bool> Playing;
        bool playback;
        public event Action<string> Ended;
        public event Action<int> Level;
        public event Action Rejected;
        Target start;
        internal bool Running { get { return engine != null; } }
        internal bool Start(Preferences prefs, System.IO.Stream testWave=null)
        {
            Stop();
            bool dictation;
            var e = Speech.Create(prefs.Recognizer,prefs.Dictation,out dictation);
            try
            {
                e.SpeechDetected += (s,a) =>
                {
                    if (engine!=e) return;
                    playback=Playing!=null && Playing();
                    start=new Target();
                };
                e.AudioLevelUpdated += (s,a) => { if (engine==e && Level!=null) Level(a.AudioLevel); };
                e.SpeechRecognitionRejected += (s,a) =>
                {
                    if (engine!=e) return;
                    if (start!=null && !playback && Rejected!=null) Rejected();
                    start=null; playback=false;
                };
                e.SpeechRecognized += (s,a) =>
                {
                    if (engine != e) return;
                    var target = start; start=null;
                    bool echo=playback || (Playing!=null && Playing());
                    playback=false;
                    if (Heard!=null && target!=null) Heard(target,a.Result.Text,a.Result.Confidence,echo);
                };
                e.RecognizeCompleted += (s,a) =>
                {
                    if (engine!=e) return;
                    engine=null; start=null;
                    e.Dispose();
                    if (Ended!=null) Ended(a.Error==null ? "聆聽已結束" : "麥克風已中斷，請檢查輸入裝置。");
                };
                if (testWave==null) e.SetInputToDefaultAudioDevice();
                else e.SetInputToWaveStream(testWave);
                engine=e;
                e.RecognizeAsync(RecognizeMode.Multiple);
                return dictation;
            }
            catch { engine=null; e.Dispose(); throw; }
        }
        internal void Stop()
        {
            var old = engine; engine=null; start=null; playback=false;
            if (old==null) return;
            try { old.RecognizeAsyncCancel(); }
            finally { old.Dispose(); }
        }
        public void Dispose() { Stop(); }
    }

    internal sealed class Mouth : IDisposable
    {
        SpeechSynthesizer synth;
        DateTime silentUntil;
        internal bool Speaking { get { return (synth!=null && synth.State!=SynthesizerState.Ready) || DateTime.UtcNow<silentUntil; } }
        internal void Say(string text,Preferences prefs)
        {
            if (synth==null)
            {
                synth = new SpeechSynthesizer();
                synth.SpeakCompleted += (s,a) => { silentUntil=DateTime.UtcNow.AddMilliseconds(500); };
            }
            synth.SpeakAsyncCancelAll();
            string voice = String.IsNullOrEmpty(prefs.Voice) ? Speech.Voices().FirstOrDefault() : prefs.Voice;
            if (!String.IsNullOrEmpty(voice)) synth.SelectVoice(voice);
            synth.Rate = prefs.Rate;
            silentUntil=DateTime.UtcNow.AddMilliseconds(500);
            synth.SpeakAsync(text.Length>600 ? text.Substring(0,600) : text);
        }
        internal void Stop() { if (synth!=null) synth.SpeakAsyncCancelAll(); }
        public void Dispose() { if (synth!=null) { Stop(); synth.Dispose(); synth=null; } }
    }
}
