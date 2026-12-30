using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pawroom
{
    internal static class SmokeTest
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += async delegate
            {
                try
                {
                    if (args[0] == "--history") await CheckSavedHistory(args[1], args[2]);
                    else await Run(args);
                    Console.WriteLine("Desktop smoke test passed.");
                    app.Shutdown(0);
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    app.Shutdown(1);
                }
            };
            return app.Run();
        }

        private static async Task Run(string[] args)
        {
            var host = new PanelWindow(new Preferences { Address = args[0], Nickname = "小橘", SaveToDisk = false },
                new ChatHistory(args[3]), autoHost: true, hostInviteAddress: Relay.ReadAddress(args[1]));
            var guest = NewClient("http://127.0.0.1:1", args[4]);
            host.Show();
            guest.Show();
            await Until(() => Application.Current.Windows.OfType<PetWindow>().Count() == 2, "Two standalone desktop pets");
            await CheckDesktopHitTesting();
            await SetNickname(guest, "小莓");
            await Until(() => Find<TextBlock>(host, "PresenceText").Text == "等待同桌", "Host opens and automatically creates a room");
            string code = Find<TextBlock>(host, "RoomCode").Text;
            var input = Find<TextBox>(guest, "InviteInput");
            input.Text = "pawroom:" + code + ":file:///somewhere";
            if (Find<Button>(guest, "JoinRoom").IsEnabled) throw new Exception("Invites must use HTTP or HTTPS.");
            input.Text = host.GetInvite();
            if (input.Text != "pawroom:" + code + ":" + Relay.ReadAddress(args[1]).AbsoluteUri)
                throw new Exception("The host invite should use the proxy address.");
            Click(guest, "JoinRoom");
            await Until(() => BothOnline(host, guest), "Pasting one invite joins without entering a server address");
            await Until(() => Application.Current.Windows.OfType<PetWindow>().Count() == 4, "Both panels own both desktop pets");
            if (Find<Image>(host, "PreviewFriend").Source != Art.Sprite("melody") ||
                Find<Image>(guest, "PreviewSelf").Source != Art.Sprite("melody"))
                throw new Exception("Both clients should agree on the guest's character.");
            await Until(() => Find<TextBlock>(host, "RoomNote").Text.Contains("同桌 · 小莓") &&
                Find<TextBlock>(guest, "RoomNote").Text.Contains("同桌 · 小橘"), "Players see each other's nicknames");
            Capture(host, args[2]);

            foreach (var gesture in new[] { "Wave", "Pet", "Feed" })
            {
                var action = gesture.ToLowerInvariant();
                Click(host, gesture);
                await Until(() => Find<Image>(host, "PreviewFriend").Source == Art.Sprite("melody", action) &&
                    Find<Image>(guest, "PreviewSelf").Source == Art.Sprite("melody", action), gesture + " synchronizes on both clients");
                await Task.Delay(500);
            }

            Click(host, "ChatButton");
            var hostChat = Application.Current.Windows.OfType<ChatWindow>().Single();
            Send(hostChat, HostMessage);
            await Until(() => ((Button)Find<Button>(guest, "ChatButton")).Content.ToString().Contains("1 条未读"),
                "Incoming chat updates the unread count");
            Click(guest, "ChatButton");
            var guestChat = Application.Current.Windows.OfType<ChatWindow>().Single(window => window != hostChat);
            await Until(() => HasMessage(hostChat, HostMessage, true) && HasMessage(guestChat, HostMessage, false),
                "Both chat windows receive the Chinese text and emoji");
            await SetNickname(host, "橘子汽水");
            await Until(() => Find<TextBlock>(guest, "RoomNote").Text.Contains("同桌 · 橘子汽水") &&
                Find<TextBlock>(guestChat, "Status").Text == "橘子汽水在线", "A nickname change is visible in an active room and chat");
            Send(guestChat, GuestMessage);
            await Until(() => HasMessage(hostChat, GuestMessage, false) && HasMessage(guestChat, GuestMessage, true),
                "Guest can reply in the same room");

            using (var http = new HttpClient())
            {
                await http.GetStringAsync(args[1] + "/test-offline");
                await Until(() => Find<TextBlock>(guest, "PresenceText").Text == "正在重连", "Guest detects an interrupted connection");
                Send(hostChat, OfflineMessage);
                await Until(() => HasMessage(hostChat, OfflineMessage, true), "Host can send during guest's interruption");
                if (HasMessage(guestChat, OfflineMessage, false)) throw new Exception("Guest received a message while disconnected.");
                await http.GetStringAsync(args[1] + "/test-online");
                await Until(() => BothOnline(host, guest), "Guest resumes the same room");
                await Until(() => HasMessage(guestChat, OfflineMessage, false), "Guest receives missed chat after reconnect");
            }
            if (hostChat.Current.Messages.Count != 3 || guestChat.Current.Messages.Count != 3)
                throw new Exception("Reloading missed messages should not duplicate any chat.");
            AssertNicknameHistory(guestChat);
            Capture(hostChat, args[5]);
            if (Application.Current.Windows.OfType<PetWindow>().Count() != 4)
                throw new Exception("Reconnecting duplicated cat windows.");

            Click(guest, "PetsButton");
            if (Application.Current.Windows.OfType<PetWindow>().Count(window => window.IsVisible) != 2)
                throw new Exception("Hide did not hide both of the guest's cats.");
            Click(guest, "PetsButton");
            Click(guest, "Leave");
            await Until(() => Application.Current.Windows.OfType<PetWindow>().Count() == 2 &&
                Find<TextBlock>(host, "PresenceText").Text == "等待同桌", "Leaving removes the other cat from both desktops");
            Click(host, "Leave");
            await Until(() => Find<Grid>(hostChat, "Composer").Visibility == Visibility.Collapsed &&
                HasMessage(hostChat, GuestMessage, false), "Leaving keeps the history visible");
        }

        private const string HostMessage = "我把可莉拖到桌角了 ✨";
        private const string GuestMessage = "看到了！美乐蒂也来啦。";
        private const string OfflineMessage = "我先去倒杯水，等你回来。";

        private static PanelWindow NewClient(string address, string historyDirectory)
        {
            return new PanelWindow(new Preferences { Address = address, Color = "klee", SaveToDisk = false },
                new ChatHistory(historyDirectory));
        }

        private static async Task CheckSavedHistory(string hostDirectory, string guestDirectory)
        {
            var host = NewClient("http://127.0.0.1:1", hostDirectory);
            var guest = NewClient("http://127.0.0.1:1", guestDirectory);
            host.Show();
            guest.Show();
            Click(host, "ChatButton");
            var hostChat = Application.Current.Windows.OfType<ChatWindow>().Single();
            Click(guest, "ChatButton");
            var guestChat = Application.Current.Windows.OfType<ChatWindow>().Single(window => window != hostChat);
            await Until(() => HasMessage(hostChat, OfflineMessage, true) && HasMessage(guestChat, OfflineMessage, false) &&
                HasMessage(hostChat, HostMessage, true) && HasMessage(guestChat, GuestMessage, true) &&
                hostChat.Current.Messages.Count == 3 && guestChat.Current.Messages.Count == 3,
                "A fresh process displays the two saved chat histories without contacting a relay");
            AssertNicknameHistory(guestChat);
        }

        private static void AssertNicknameHistory(ChatWindow chat)
        {
            var beforeRename = chat.Current.Messages.Single(message => message.Text == HostMessage);
            var afterRename = chat.Current.Messages.Single(message => message.Text == OfflineMessage);
            if (beforeRename.Message.nickname != "小橘" || afterRename.Message.nickname != "橘子汽水")
                throw new Exception("Each chat message should retain the nickname used when it was sent.");
        }

        private static async Task SetNickname(PanelWindow panel, string nickname)
        {
            if (Find<Border>(panel, "Settings").Visibility != Visibility.Visible) Click(panel, "SettingsButton");
            Find<TextBox>(panel, "NicknameInput").Text = nickname;
            Click(panel, "SaveNickname");
            await Until(() => Find<TextBlock>(panel, "NicknameStatus").Text == "昵称已保存。", "Player nickname saved");
            Click(panel, "SettingsButton");
        }

        private static bool HasMessage(ChatWindow window, string text, bool mine)
        {
            return window.Current != null && window.Current.Messages.Any(message => message.Text == text && message.Mine == mine);
        }

        private static void Send(ChatWindow window, string text)
        {
            Find<TextBox>(window, "Draft").Text = text;
            Click(window, "Send");
        }

        private static async Task CheckDesktopHitTesting()
        {
            var background = new Window
            {
                Left = 60, Top = 60, Width = 210, Height = 210, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, Background = Brushes.PeachPuff
            };
            var desktopCat = new PetWindow("klee", "Hit test pet", () => { }, () => { }, () => { })
            {
                Left = 80, Top = 80
            };
            background.Show();
            desktopCat.Show();
            await Task.Delay(300);
            var catHandle = new WindowInteropHelper(desktopCat).Handle;
            var transparent = desktopCat.PointToScreen(new Point(6, 6));
            var opaque = desktopCat.PointToScreen(new Point(67, 63));
            if (WindowFromPoint(new NativePoint(opaque)) != catHandle)
                throw new Exception("The solid pixels should receive the click.");
            if (WindowFromPoint(new NativePoint(transparent)) != new WindowInteropHelper(background).Handle)
                throw new Exception("The transparent area should let clicks through.");
            Console.WriteLine("Solid and transparent desktop pixels receive clicks correctly");
            var image = (Image)((Grid)desktopCat.Content).Children[0];
            await Until(() => image.Source == Art.Sprite("klee", "blink"), "The desktop pet changes frames while idle");
            desktopCat.Close();
            background.Close();
        }

        private static void Capture(Window panel, string output)
        {
            panel.UpdateLayout();
            var content = (FrameworkElement)panel.Content;
            int width = (int)Math.Ceiling(content.ActualWidth);
            int height = (int)Math.Ceiling(content.ActualHeight);
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(output)) encoder.Save(file);
        }

        private static bool BothOnline(PanelWindow first, PanelWindow second)
        {
            return Find<TextBlock>(first, "PresenceText").Text == "双人在线" &&
                Find<TextBlock>(second, "PresenceText").Text == "双人在线";
        }

        private static T Find<T>(Window panel, string name) where T : FrameworkElement
        {
            return (T)((Grid)panel.Content).FindName(name);
        }

        private static void Click(Window panel, string name)
        {
            var button = Find<Button>(panel, name);
            if (!button.IsEnabled) throw new Exception(name + " should be enabled.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static async Task Until(Func<bool> condition, string label)
        {
            DateTime waitUntil = DateTime.UtcNow.AddSeconds(8);
            while (!condition())
            {
                if (DateTime.UtcNow >= waitUntil) throw new Exception("Failed: " + label);
                await Task.Delay(25);
            }
            Console.WriteLine(label);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X, Y;
            public NativePoint(Point point) { X = (int)point.X; Y = (int)point.Y; }
        }

        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    }
}
