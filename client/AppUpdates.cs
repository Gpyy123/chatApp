using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Pawroom
{
    internal sealed class UpdateRelease
    {
        public string version { get; set; }
        public int size { get; set; }
        public string sha256 { get; set; }
        public string signature { get; set; }
    }

    internal sealed class AppUpdates
    {
        private const int MaxInstaller = 20 * 1024 * 1024;
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        private readonly Uri endpoint;
        private readonly string publicKey;

        public static readonly Version RunningVersion = typeof(AppUpdates).Assembly.GetName().Version;
        public static readonly string InstalledPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Pawroom\Program\Pawroom.exe");

        public AppUpdates(Uri endpoint)
        {
            this.endpoint = FriendsClient.ReadServiceAddress(endpoint.AbsoluteUri);
            using (var embedded = typeof(AppUpdates).Assembly.GetManifestResourceStream("update-public-key.xml"))
            {
                if (embedded != null)
                    using (var reader = new StreamReader(embedded)) publicKey = reader.ReadToEnd();
            }
        }

        public async Task<UpdateRelease> Check(Version current, CancellationToken stop)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var raw = await Read("updates/latest", 8192, timeout.Token).ConfigureAwait(false);
                var release = new JavaScriptSerializer { MaxJsonLength = 8192 }
                    .Deserialize<UpdateRelease>(Encoding.UTF8.GetString(raw));
                Version available = VerifyRelease(release);
                var installed = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
                return available > installed ? release : null;
            }
        }

        public async Task<byte[]> Download(UpdateRelease release, CancellationToken stop)
        {
            VerifyRelease(release);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(2));
                var bytes = await Read("updates/Pawroom-Setup-" + release.version + ".exe",
                    release.size, timeout.Token).ConfigureAwait(false);
                using (var sha = SHA256.Create())
                {
                    string actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                    if (bytes.Length != release.size || actual != release.sha256)
                        throw new InvalidDataException("The installer does not match the signed release.");
                }
                return bytes;
            }
        }

        private Version VerifyRelease(UpdateRelease release)
        {
            Version parsed;
            if (release == null || release.version == null ||
                !Regex.IsMatch(release.version, @"\A(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})\z") ||
                !Version.TryParse(release.version, out parsed) ||
                parsed.Major >= 65535 || parsed.Minor >= 65535 || parsed.Build >= 65535 ||
                release.size < 1024 || release.size > MaxInstaller || release.sha256 == null ||
                !Regex.IsMatch(release.sha256, @"\A[a-f0-9]{64}\z") ||
                String.IsNullOrEmpty(release.signature) || String.IsNullOrEmpty(publicKey))
                throw new InvalidDataException("Invalid update manifest.");

            byte[] signature;
            try { signature = Convert.FromBase64String(release.signature); }
            catch (FormatException error) { throw new InvalidDataException("Invalid update signature.", error); }
            var canonical = Encoding.ASCII.GetBytes("Pawroom/Update/1\n" + release.version + "\n" +
                release.size.ToString(CultureInfo.InvariantCulture) + "\n" + release.sha256 + "\n");
            using (var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false })
            {
                rsa.FromXmlString(publicKey);
                if (!rsa.VerifyData(canonical, CryptoConfig.MapNameToOID("SHA256"), signature))
                    throw new InvalidDataException("Invalid update signature.");
            }
            return parsed;
        }

        private async Task<byte[]> Read(string path, int limit, CancellationToken stop)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, path)))
            using (var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > limit)
                    throw new InvalidDataException("Update response is too large.");
                using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (stop.Register(stream.Dispose))
                using (var collected = new MemoryStream())
                {
                    var block = new byte[8192];
                    int read;
                    while ((read = await stream.ReadAsync(block, 0, block.Length, stop).ConfigureAwait(false)) > 0)
                    {
                        if (collected.Length + read > limit) throw new InvalidDataException("Update response is too large.");
                        collected.Write(block, 0, read);
                    }
                    return collected.ToArray();
                }
            }
        }
    }
}
