using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VoiceDive
{
    internal sealed class Reply
    {
        internal string Text;
        internal Command[] Plan;
        internal int Tokens;
    }

    internal sealed partial class Brain : IDisposable
    {
        readonly HttpClient client;
        internal Brain(HttpMessageHandler handler = null)
        {
            client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            client.Timeout = TimeSpan.FromSeconds(30);
            client.MaxResponseContentBufferSize = 256 * 1024;
        }
        internal static bool ValidModel(string model)
        {
            return model != null && Regex.IsMatch(model,@"\A[a-zA-Z0-9._-]+/[a-zA-Z0-9._:-]{1,120}\z");
        }
        internal async Task<Reply> Ask(Preferences settings, Command command, CancellationToken token)
        {
            if (!settings.Cloud || (command.Type != Kind.Ask && command.Type != Kind.Plan))
                throw new InvalidDataException("請先到設定啟用 OpenRouter。");
            if (!ValidModel(settings.Model)) throw new InvalidDataException("請檢查模型 ID。");
            if (Store.Sensitive(command.Argument)) throw new InvalidDataException("疑似包含敏感資料，未送出。");
            var key = settings.Key();
            if (String.IsNullOrWhiteSpace(key)) throw new InvalidDataException("請先在設定儲存 OpenRouter 金鑰。");
            bool plan = command.Type == Kind.Plan;
            string system = plan
                ? "Return only a JSON array of one to four navigation IDs chosen from: " +
                    String.Join(", ",Commands.Navigation.Keys) +
                    ". Use [] when the request is ambiguous, a question, negated, requires other actions, or depends on unseen screen contents. Never supply arguments."
                : "You are VoiceDive for Windows. Answer concisely in Traditional Chinese (Taiwan) unless asked otherwise. You cannot see the screen or perform actions. Never claim to have done so.";
            var data = new { model = settings.Model, messages = new[] {
                new { role="system", content=system }, new { role="user", content=command.Argument }
            }, max_tokens = plan ? 160 : 700, temperature = 0.1 };
            return await Send(key,data,plan,token).ConfigureAwait(false);
        }
        async Task<Reply> Send(string key,object data,bool plan,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var req = new HttpRequestMessage(HttpMethod.Post, "https://openrouter.ai/api/v1/chat/completions"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer",key);
                req.Content = new StringContent(new JavaScriptSerializer { MaxJsonLength=4*1024*1024 }.Serialize(data),Encoding.UTF8,"application/json");
                using (var res = await client.SendAsync(req,token).ConfigureAwait(false))
                {
                    if (!res.IsSuccessStatusCode)
                        throw new InvalidDataException("OpenRouter 回應 " + (int)res.StatusCode + "，請檢查金鑰、額度或模型。");
                    var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    return Decode(body,plan);
                }
            }
        }
        internal static Reply Decode(string body, bool plan)
        {
            try
            {
                var js = new JavaScriptSerializer { RecursionLimit=16, MaxJsonLength=256*1024 };
                var root = (Dictionary<string,object>)js.DeserializeObject(body);
                var choice = (Dictionary<string,object>)((object[])root["choices"])[0];
                string text = ((string)((Dictionary<string,object>)choice["message"])["content"]).Trim();
                if (String.IsNullOrEmpty(text) || text.Length > 8000) throw new FormatException();
                var reply = new Reply { Text=text };
                object usage, tokens;
                if (root.TryGetValue("usage",out usage) && usage is Dictionary<string,object> &&
                    ((Dictionary<string,object>)usage).TryGetValue("total_tokens",out tokens) && tokens is int)
                    reply.Tokens = Math.Max(0,(int)tokens);
                if (plan)
                {
                    var ids = (object[])js.DeserializeObject(text);
                    if (ids.Length < 1 || ids.Length > 4 || ids.Any(i => !(i is string) || !Commands.Navigation.ContainsKey((string)i)))
                        throw new FormatException();
                    reply.Plan = ids.Select(i => Commands.Navigation[(string)i]).ToArray();
                    reply.Text = String.Join(" → ",reply.Plan.Select(c => c.Label));
                }
                return reply;
            }
            catch (Exception)
            {
                throw new InvalidDataException(plan ? "沒有可安全執行的導覽步驟。" : "無法解析模型回覆。");
            }
        }
        public void Dispose() { client.Dispose(); }
    }
}
