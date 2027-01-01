using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace VoiceDive
{
    internal class Preferences
    {
        public string Recognizer = "";
        public string Voice = "";
        public bool Speak = false;
        public bool Dictation = true;
        public bool Cloud = false;
        public bool Vision = false;
        public string VisionModel = "openai/gpt-4o-mini";
        public string Model = "qwen/qwen3.8-flash";
        public string ProtectedKey = "";
        public int Rate = 0;

        internal Preferences Copy() { return (Preferences)MemberwiseClone(); }
        internal void SetKey(string key)
        {
            ProtectedKey = String.IsNullOrWhiteSpace(key) ? "" : Convert.ToBase64String(
                ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
        }
        internal string Key()
        {
            if (String.IsNullOrEmpty(ProtectedKey)) return "";
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKey), null, DataProtectionScope.CurrentUser));
        }
    }

    internal static class Store
    {
        internal static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceDive");
        internal static string FileName(string name) { return Path.Combine(Root, name); }
        internal static string Read(string file, string initial)
        {
            var path = FileName(file);
            if (!File.Exists(path)) return initial;
            if (new FileInfo(path).Length > 128 * 1024) throw new InvalidDataException("設定或記憶檔案過大。");
            return File.ReadAllText(path, new UTF8Encoding(false,true));
        }
        internal static void Write(string file, string value)
        {
            Directory.CreateDirectory(Root);
            string path = FileName(file), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            if (Encoding.UTF8.GetByteCount(value) > 128 * 1024) throw new InvalidDataException("內容過長。");
            try
            {
                File.WriteAllText(temp, value, new UTF8Encoding(false,true));
                if (File.ReadAllText(temp) != value) throw new IOException("無法驗證儲存內容。");
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        internal static Preferences Load()
        {
            var settings = new JavaScriptSerializer().Deserialize<Preferences>(Read("settings.json","{}"));
            if (settings == null || settings.Model == null || settings.Rate < -5 || settings.Rate > 5)
                throw new InvalidDataException("設定格式錯誤。");
            return settings;
        }
        internal static void Save(Preferences settings, bool removeKey=false)
        {
            var js = new JavaScriptSerializer();
            var data = js.Serialize(settings);
            js.Deserialize<Preferences>(data);
            Write("settings.json",data);
            // Do not keep an obsolete key when the user removes it.
            if (removeKey && String.IsNullOrEmpty(settings.ProtectedKey) && File.Exists(FileName("settings.json.bak")))
                File.Delete(FileName("settings.json.bak"));
        }

        internal const string Blank = "# VoiceDive · 本機常用詞\r\n\r\n每行用「- 辨識結果 = 正確寫法」。只套用在聽寫內容。\r\n\r\n";
        internal static string Words { get { return Read("memory.md",Blank); } }
        internal static bool Sensitive(string value)
        {
            return Regex.IsMatch(value, @"密碼|密码|口令|\bpin\b|卡號|卡号|驗證碼|验证码|金鑰|密鑰|密钥|私鑰|私钥|信用卡|银行卡|password|passcode|secret|token|api[\s_-]*key|sk-[A-Za-z0-9_-]{8,}|(?:\d[ -]?){13,19}",RegexOptions.IgnoreCase);
        }
        static KeyValuePair<string,string>? Pair(string line)
        {
            var m = Regex.Match(line, @"^\s*[-*]\s+([^=＝]{1,32})[=＝]([^=＝]{1,80})$");
            if (!m.Success) return null;
            var k = m.Groups[1].Value.Trim(); var v = m.Groups[2].Value.Trim();
            if (k.Length == 0 || v.Length == 0 || Sensitive(line) || line.Any(Char.IsControl)) return null;
            return new KeyValuePair<string,string>(k,v);
        }
        internal static void SaveWords(string text)
        {
            if (Sensitive(text)) throw new InvalidDataException("常用詞不可包含密碼、金鑰或卡號。");
            if (text.Length > 16000) throw new InvalidDataException("常用詞最多 16,000 字。");
            foreach (var line in text.Split(new[]{"\r\n","\n"},StringSplitOptions.None))
                if (Regex.IsMatch(line,@"^\s*[-*]\s+") && Pair(line) == null)
                    throw new InvalidDataException("格式請用「- 聽到的詞 = 正確寫法」，兩邊各限 32、80 字。");
            Write("memory.md",text);
        }
        internal static string ChangeWord(Command c)
        {
            string arg = c.Argument.TrimEnd('。');
            var m = Regex.Match(arg,@"^(?:我說|我说)?(.+?)(?:就是|等於|等于|=|＝|\s+means\s+)(.+)$", RegexOptions.IgnoreCase);
            bool add = c.Type == Kind.Remember;
            if (add && !m.Success) return "請用「記住，我說歐卡就是 Orca」";
            string key = add ? m.Groups[1].Value.Trim() : arg.Trim();
            var lines = Words.Split(new[]{"\r\n","\n"},StringSplitOptions.None).ToList();
            int n = lines.RemoveAll(line => { var p = Pair(line); return p.HasValue && String.Equals(p.Value.Key,key,StringComparison.OrdinalIgnoreCase); });
            if (!add && n == 0) return "找不到這個常用詞";
            if (add) lines.Add("- " + key + " = " + m.Groups[2].Value.Trim());
            SaveWords(String.Join("\r\n",lines).TrimEnd() + "\r\n");
            return add ? "已記住常用詞" : "已移除常用詞";
        }
        internal static string Correct(string input)
        {
            var pairs = Words.Split(new[]{"\r\n","\n"},StringSplitOptions.None).Select(Pair)
                .Where(p => p.HasValue).Select(p => p.Value).OrderByDescending(p => p.Key.Length).ToArray();
            if (pairs.Length == 0) return input;
            // A single pass prevents replacement loops and command injection via aliases.
            var sb = new StringBuilder();
            for (int i=0; i<input.Length;)
            {
                var pair = pairs.FirstOrDefault(p => String.Compare(input,i,p.Key,0,p.Key.Length,StringComparison.OrdinalIgnoreCase)==0);
                if (pair.Key == null) sb.Append(input[i++]);
                else { sb.Append(pair.Value); i += pair.Key.Length; }
                if (sb.Length > 2000) throw new InvalidDataException("替換後的文字過長。");
            }
            return sb.ToString();
        }
    }
}
