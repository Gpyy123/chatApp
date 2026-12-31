using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pawroom
{
    internal sealed class FriendContact
    {
        public string id { get; set; }
        public string nickname { get; set; }
        public bool online { get; set; }
        public bool available { get; set; }
    }

    internal sealed class FriendRequest
    {
        public string id { get; set; }
        public FriendContact peer { get; set; }
        public bool incoming { get; set; }
        public string status { get; set; }
        public string callerColor { get; set; }
    }

    internal sealed class FriendState
    {
        public string self { get; set; }
        public FriendContact[] friends { get; set; }
        public FriendRequest[] requests { get; set; }
        public FriendRequest[] knocks { get; set; }
        public Entry room { get; set; }
    }

    internal sealed class FriendsClient
    {
        private readonly string key;
        public readonly Relay Relay;
        public readonly Uri PublicAddress;

        public FriendsClient(Preferences preferences, Uri publicAddress, Uri localAddress)
        {
            PublicAddress = publicAddress;
            Relay = new Relay(localAddress ?? publicAddress);
            if (!preferences.FriendKeys.TryGetValue(publicAddress.AbsoluteUri, out key) ||
                key == null || !Regex.IsMatch(key, "^[a-f0-9]{64}$"))
            {
                var random = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(random);
                key = BitConverter.ToString(random).Replace("-", "").ToLowerInvariant();
            }
        }

        public void Remember(Preferences preferences, bool selectService = true)
        {
            preferences.FriendKeys[PublicAddress.AbsoluteUri] = key;
            if (selectService) preferences.FriendAddress = PublicAddress.AbsoluteUri;
            preferences.Save();
        }

        public Task<FriendState> State(string nickname, string color, bool available, CancellationToken stop)
        {
            return Post("state", new { nickname, color, available, niuniu = true }, stop);
        }

        public async Task<FriendState> Post(string operation, object body, CancellationToken stop)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(7));
                var state = await Relay.Request<FriendState>(HttpMethod.Post, "social/" + operation, key, body, timeout.Token);
                if (state == null || state.self == null || !Regex.IsMatch(state.self, "^[A-F0-9]{16}$") ||
                    state.friends == null || state.requests == null || state.knocks == null)
                    throw new RelayError("server_error");
                return state;
            }
        }

        public static Uri ReadServiceAddress(string address)
        {
            var uri = Relay.ReadAddress(address);
            if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback) throw new RelayError("friend_https");
            return uri;
        }

        public static bool ReadCard(string value, out string id, out Uri address)
        {
            id = null;
            address = null;
            var card = Regex.Match(value.Trim(), @"^pawfriend:([A-F0-9]{16}):(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!card.Success) return false;
            try { address = ReadServiceAddress(card.Groups[2].Value); }
            catch (RelayError) { return false; }
            id = card.Groups[1].Value.ToUpperInvariant();
            return true;
        }
    }
}
