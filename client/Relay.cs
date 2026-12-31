using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Pawroom
{
    internal sealed class Member
    {
        public string id { get; set; }
        public string color { get; set; }
        public string nickname { get; set; }
        public bool online { get; set; }
        public bool chat { get; set; }
    }

    internal sealed class Gesture
    {
        public string kind { get; set; }
        public string from { get; set; }
        public string target { get; set; }
        public int revision { get; set; }
    }

    internal class Snapshot
    {
        public int revision { get; set; }
        public Member[] members { get; set; }
        public Gesture[] events { get; set; }
        public ChatMessage[] messages { get; set; }
    }

    internal sealed class Entry : Snapshot
    {
        public string code { get; set; }
        public string token { get; set; }
        public string self { get; set; }
        public bool privateRoom { get; set; }
    }

    internal sealed class RelayError : Exception
    {
        public string Code { get; private set; }
        public RelayError(string code) : base(code)
        {
            Code = code;
        }
    }

    internal sealed class Relay
    {
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        private readonly Uri address;

        static Relay()
        {
            Client.Timeout = TimeSpan.FromSeconds(25);
        }

        public static Uri ReadAddress(string value)
        {
            Uri url;
            if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out url) ||
                (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) ||
                url.Query.Length != 0 || url.Fragment.Length != 0 || url.UserInfo.Length != 0)
                throw new RelayError("invalid_address");
            return new Uri(url.AbsoluteUri.TrimEnd('/') + "/");
        }

        public Relay(Uri address)
        {
            this.address = address;
        }

        public Task<Entry> Enter(string code, string color, string nickname)
        {
            var path = code == null ? "rooms" : "rooms/" + code + "/join";
            return Request<Entry>(HttpMethod.Post, path, null, new { color, nickname, chat = true, niuniu = true }, CancellationToken.None);
        }

        public async Task Rename(Entry entry, string nickname)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                await Request<object>(HttpMethod.Post, RoomPath(entry, "profile"), entry.token,
                    new { nickname = nickname }, timeout.Token).ConfigureAwait(false);
        }

        public async Task ChangeAppearance(Entry entry, string color)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                await Request<object>(HttpMethod.Post, RoomPath(entry, "appearance"), entry.token,
                    new { color }, timeout.Token).ConfigureAwait(false);
        }

        public Task<Snapshot> Sync(Entry entry, int revision, CancellationToken token)
        {
            return Request<Snapshot>(HttpMethod.Get, RoomPath(entry, "sync?since=" + revision), entry.token, null, token);
        }

        public Task<object> Act(Entry entry, string kind, string target)
        {
            return Request<object>(HttpMethod.Post, RoomPath(entry, "action"), entry.token,
                new { kind = kind, target = target }, CancellationToken.None);
        }

        public async Task<ChatMessage> SendMessage(Entry entry, string target, string id, string text)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                return await Request<ChatMessage>(HttpMethod.Post, RoomPath(entry, "message"), entry.token,
                    new { target = target, id = id, text = text }, timeout.Token).ConfigureAwait(false);
        }

        public Task<Snapshot> Leave(Entry entry, int revision, CancellationToken token)
        {
            return Request<Snapshot>(HttpMethod.Post, RoomPath(entry, "leave?since=" + revision), entry.token, null, token);
        }

        private static string RoomPath(Entry entry, string operation)
        {
            return "rooms/" + entry.code + "/" + operation;
        }

        internal async Task<T> Request<T>(HttpMethod method, string path, string session, object body, CancellationToken token)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            using (var request = new HttpRequestMessage(method, new Uri(address, path)))
            {
                if (session != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session);
                if (body != null) request.Content = new StringContent(serializer.Serialize(body), Encoding.UTF8, "application/json");
                using (var response = await Client.SendAsync(request, token).ConfigureAwait(false))
                {
                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        if (response.StatusCode == HttpStatusCode.Gone) throw new RelayError("session_lost");
                        var error = ReadJson<ErrorResponse>(serializer, json);
                        throw new RelayError(error.error ?? "server_error");
                    }
                    return ReadJson<T>(serializer, json);
                }
            }
        }

        private static T ReadJson<T>(JavaScriptSerializer serializer, string json)
        {
            try
            {
                var result = serializer.Deserialize<T>(json);
                if (Object.ReferenceEquals(result, null)) throw new RelayError("server_error");
                return result;
            }
            catch (ArgumentException) { throw new RelayError("server_error"); }
            catch (InvalidOperationException) { throw new RelayError("server_error"); }
        }

        private sealed class ErrorResponse
        {
            public string error { get; set; }
        }
    }

    internal sealed class Preferences
    {
        public string Address { get; set; }
        public string Color { get; set; }
        public string Nickname { get; set; }
        public int LocalPetScale { get; set; }
        public int FriendPetScale { get; set; }
        public string FriendAddress { get; set; }
        public Dictionary<string, string> FriendKeys { get; set; }
        [ScriptIgnore]
        public bool SaveToDisk { get; set; }
        [ScriptIgnore]
        public bool UseTemporaryAddress { get; set; }

        private static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Pawroom", "settings.json");
            }
        }

        public Preferences()
        {
            Address = "http://127.0.0.1:8765";
            Color = "klee";
            LocalPetScale = FriendPetScale = PetWindow.DefaultScale;
            Nickname = "玩家";
            FriendKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            SaveToDisk = true;
        }

        public static Preferences Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var preferences = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FilePath));
                    if (preferences != null)
                    {
                        Relay.ReadAddress(preferences.Address ?? "");
                        if (preferences.Color == "peach") preferences.Color = "melody";
                        else if (Art.Name(preferences.Color) == null) preferences.Color = "klee";
                        preferences.LocalPetScale = PetWindow.NormalizeScale(preferences.LocalPetScale);
                        preferences.FriendPetScale = PetWindow.NormalizeScale(preferences.FriendPetScale);
                        if (!ValidNickname(preferences.Nickname)) preferences.Nickname = "玩家";
                        if (preferences.FriendKeys == null) preferences.FriendKeys = new Dictionary<string, string>();
                        return preferences;
                    }
                }
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is InvalidOperationException || error is RelayError)) throw;
            }
            return new Preferences();
        }

        public static bool ValidNickname(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Length <= 20 &&
                !System.Text.RegularExpressions.Regex.IsMatch(value, @"[\p{Cc}\u202A-\u202E\u2066-\u2069]");
        }

        public void Save()
        {
            if (!SaveToDisk) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string address = UseTemporaryAddress ? Load().Address : Address;
                var profile = new { Address = address, Color, Nickname, FriendAddress, FriendKeys, LocalPetScale, FriendPetScale };
                File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(profile));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
