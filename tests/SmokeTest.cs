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
using Drawing = System.Drawing;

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
                    else if (args[0] == "--friends") await CheckFriends(args[1], args[2], args[3], args[4], args[5]);
                    else if (args[0] == "--updates") await CheckUpdates(args[1], args[2], args[3], args[4]);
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
            var hostPet = Application.Current.Windows.OfType<PetWindow>().Single(pet => pet.IsVisible);
            guest.Show();
            var guestPet = Application.Current.Windows.OfType<PetWindow>().Single(pet => pet != hostPet);
            await Until(() => Application.Current.Windows.OfType<PetWindow>().Count() == 2, "Two standalone desktop pets");
            await CheckDesktopHitTesting();
            await CheckPetPlacement();
            await SetNickname(guest, "小莓");
            await Until(() => Find<TextBlock>(host, "PresenceText").Text == "等待好友", "Host opens and automatically creates a room");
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
            await Until(() => Find<TextBlock>(host, "RoomNote").Text.Contains("好友 · 小莓") &&
                Find<TextBlock>(guest, "RoomNote").Text.Contains("好友 · 小橘"), "Players see each other's nicknames");
            Capture(host, args[2]);

            foreach (var gesture in new[] { "Wave", "Pet", "Feed" })
            {
                var action = gesture.ToLowerInvariant();
                Click(host, gesture);
                await Until(() => Find<Image>(host, "PreviewFriend").Source == Art.Sprite("melody", action) &&
                    Find<Image>(guest, "PreviewSelf").Source == Art.Sprite("melody", action), gesture + " synchronizes on both clients");
                await Task.Delay(500);
            }

            host.Close();
            var hostShortcut = await GetShortcut(hostPet);
            if (hostShortcut.Content != null) throw new Exception("An unread-free cloud should have no text label.");
            hostShortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var hostChat = Application.Current.Windows.OfType<ChatWindow>().Single();
            if (host.IsVisible || !Find<TextBox>(hostChat, "Draft").IsEnabled)
                throw new Exception("The desktop shortcut should open the active room without reopening the main panel.");
            guest.Close();
            if (guest.IsVisible) throw new Exception("Closing the guest panel should hide it.");

            Send(hostChat, HostMessage);
            await Until(() => OnlySenderSays("klee", HostMessage),
                "Both clients show the message over Klee only, even with the receiver's panel closed");
            await Until(() => ((Button)Find<Button>(guest, "ChatButton")).Content.ToString().Contains("1 条未读"),
                "Incoming chat updates the unread count");
            var guestShortcut = await GetShortcut(guestPet);
            if (!guestShortcut.Content.ToString().Contains("1")) throw new Exception("The desktop shortcut should show unread messages.");
            await Task.Delay(1700);
            Send(hostChat, FollowUpMessage);
            await Until(() => OnlySenderSays("klee", FollowUpMessage), "The next message replaces the sender's bubble");
            await Task.Delay(1600);
            if (!OnlySenderSays("klee", FollowUpMessage)) throw new Exception("Replacing a message should restart the bubble timer.");

            guestShortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var guestChat = Application.Current.Windows.OfType<ChatWindow>().Single(window => window != hostChat);
            if (guest.IsVisible) throw new Exception("Opening chat from the desktop should keep the main panel closed.");
            await Until(() => HasMessage(hostChat, HostMessage, true) && HasMessage(guestChat, HostMessage, false),
                "Both chat windows receive the Chinese text and emoji");
            if (!OnlySenderSays("klee", FollowUpMessage)) throw new Exception("Klee's bubble should still be open before the reply.");
            Send(guestChat, GuestMessage);
            await Until(() => OnlySenderSays("melody", GuestMessage),
                "Both clients move the bubble to Melody and clear Klee's bubble when Melody replies");
            await Until(() => HasMessage(hostChat, GuestMessage, false) && HasMessage(guestChat, GuestMessage, true),
                "Guest can reply in the same room");
            await Until(() => Application.Current.Windows.OfType<PetWindow>().All(pet => !ChatBubble(pet).IsOpen),
                "The bubbles disappear on their own after the latest message");
            await SetNickname(host, "橘子汽水");
            await Until(() => Find<TextBlock>(guest, "RoomNote").Text.Contains("好友 · 橘子汽水") &&
                Find<TextBlock>(guestChat, "Status").Text == "橘子汽水在线", "A nickname change is visible in an active room and chat");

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
            if (hostChat.Current.Messages.Count != 4 || guestChat.Current.Messages.Count != 4)
                throw new Exception("Reloading missed messages should not duplicate any chat.");
            AssertNicknameHistory(guestChat);
            Capture(hostChat, args[5]);
            if (Application.Current.Windows.OfType<PetWindow>().Count() != 4)
                throw new Exception("Reconnecting duplicated cat windows.");

            guest.Show();
            Click(guest, "SettingsButton");
            Click(guest, "Klee");
            await Until(() => Find<Image>(guest, "PreviewSelf").Source == Art.Sprite("klee") &&
                Find<Image>(host, "PreviewFriend").Source == Art.Sprite("klee") &&
                ((Image)((Grid)guestPet.Content).Children[0]).Source == Art.Sprite("klee") &&
                Find<Button>(guest, "Melody").IsEnabled,
                "A player changes appearance in the room and the other client sees it");
            Click(guest, "Niuniu");
            await Until(() => Find<Image>(guest, "PreviewSelf").Source == Art.Sprite("niuniu") &&
                Find<Image>(host, "PreviewFriend").Source == Art.Sprite("niuniu") &&
                ((Image)((Grid)guestPet.Content).Children[0]).Source == Art.Sprite("niuniu") &&
                Find<Button>(guest, "Melody").IsEnabled,
                "Both clients see Niuniu when a player switches to her in the room");
            Click(guest, "Melody");
            await Until(() => Find<Image>(guest, "PreviewSelf").Source == Art.Sprite("melody") &&
                Find<Image>(host, "PreviewFriend").Source == Art.Sprite("melody"),
                "The player can switch back without changing the other player's appearance");
            Click(guest, "SettingsButton");
            Click(guest, "PetsButton");
            if (Application.Current.Windows.OfType<PetWindow>().Count(window => window.IsVisible) != 2)
                throw new Exception("Hide did not hide both of the guest's cats.");
            if (Shortcut(guestPet).IsOpen) throw new Exception("The shortcut should hide with the pets.");
            Click(guest, "PetsButton");
            await GetShortcut(guestPet);
            Click(guest, "Leave");
            await Until(() => Application.Current.Windows.OfType<PetWindow>().Count() == 2 &&
                Find<TextBlock>(host, "PresenceText").Text == "等待好友", "Leaving removes the other cat from both desktops");
            Click(host, "Leave");
            await Until(() => Find<Grid>(hostChat, "Composer").Visibility == Visibility.Collapsed &&
                HasMessage(hostChat, GuestMessage, false), "Leaving keeps the history visible");
        }

        private const string HostMessage = "我把可莉拖到桌角了 ✨";
        private const string FollowUpMessage = "这是第二条消息 ✨";
        private const string GuestMessage = "看到了！美乐蒂也来啦。";
        private const string OfflineMessage = "我先去倒杯水，等你回来。";

        private static PanelWindow NewClient(string address, string historyDirectory)
        {
            return new PanelWindow(new Preferences { Address = address, Color = "klee", SaveToDisk = false },
                new ChatHistory(historyDirectory));
        }

        private static async Task CheckUpdates(string address, string changedManifest, string changedInstaller, string expectedVersion)
        {
            var client = new AppUpdates(new Uri(address));
            var current = new Version(0, 0, 0, 0);
            var release = await client.Check(current, System.Threading.CancellationToken.None);
            if (release == null || release.version != expectedVersion)
                throw new Exception("An older client should be offered the signed release.");
            if (await client.Check(new Version(expectedVersion + ".0"), System.Threading.CancellationToken.None) != null)
                throw new Exception("The current version must not be offered again.");
            byte[] installer = await client.Download(release, System.Threading.CancellationToken.None);
            if (installer.Length != release.size || installer[0] != 'M' || installer[1] != 'Z')
                throw new Exception("The signed update should download a Windows installer.");
            await MustRejectUpdate(async () =>
            {
                await new AppUpdates(new Uri(changedManifest)).Check(current, System.Threading.CancellationToken.None);
            }, "The client rejects changed release metadata");
            await MustRejectUpdate(async () =>
            {
                await new AppUpdates(new Uri(changedInstaller)).Download(release, System.Threading.CancellationToken.None);
            }, "The client rejects an installer that differs from the signed release");
        }

        private static async Task MustRejectUpdate(Func<Task> action, string label)
        {
            try { await action(); }
            catch (InvalidDataException) { Console.WriteLine(label); return; }
            throw new Exception("Failed: " + label);
        }

        private static async Task CheckFriends(string localAddress, string publicAddress, string hostHistory, string guestHistory,
            string doorPreview)
        {
            var host = new PanelWindow(new Preferences { Address = localAddress, Nickname = "小橘", SaveToDisk = false },
                new ChatHistory(hostHistory), friendHostAddress: Relay.ReadAddress(publicAddress));
            var guest = new PanelWindow(new Preferences { Address = "http://127.0.0.1:1", Nickname = "小莓",
                Color = "niuniu", SaveToDisk = false }, new ChatHistory(guestHistory));
            host.Show();
            guest.Show();
            await Until(() => host.GetFriendCard() != null && Application.Current.Windows.OfType<FriendsWindow>().Any(),
                "The host has a shareable friend card");
            var hostFriends = Application.Current.Windows.OfType<FriendsWindow>().Single();
            Click(guest, "FriendsButton");
            var guestFriends = Application.Current.Windows.OfType<FriendsWindow>().Single(window => window != hostFriends);
            Named<TextBox>(guestFriends, "FriendCardInput").Text = host.GetFriendCard();
            ClickNamed(guestFriends, "AddFriend");
            await Until(() => IsButtonReady(hostFriends, "AcceptFriend"), "The friend card sends a request to the host");
            ClickNamed(hostFriends, "AcceptFriend");
            await Until(() => IsButtonReady(guestFriends, "Knock"), "The guest can knock after the friendship is accepted");
            host.Close();
            hostFriends.Close();
            ClickNamed(guestFriends, "Knock");
            await Until(() => Application.Current.Windows.OfType<KnockDoorWindow>().Any(window => window.IsVisible &&
                IsButtonReady(window, "OpenDoor")), "The desktop door appears even when the recipient's panels are closed");
            var door = Application.Current.Windows.OfType<KnockDoorWindow>().Single();
            if (host.IsVisible || hostFriends.IsVisible || door.IsActive ||
                Named<Image>(door, "PeekingPet").Source != Art.Sprite("niuniu") ||
                !Named<TextBlock>(door, "VisitorLabel").Text.Contains("小莓"))
                throw new Exception("The door should show the caller's chosen pet and name without activating the window.");
            Capture(door, doorPreview);
            if (BothOnline(host, guest) || host.GetInvite() != null || guest.GetInvite() != null)
                throw new Exception("A pending knock must not join either client.");
            ClickNamed(door, "OpenDoor");
            await Until(() => BothOnline(host, guest) && !door.IsVisible && Find<TextBlock>(host, "RoomCode").Text == "好友房间",
                "Opening the desktop door dismisses it and joins both clients");
            if (host.GetInvite() != null || guest.GetInvite() != null)
                throw new Exception("A room created by a knock should never have an invitation.");
            Click(guest, "ChatButton");
            var guestChat = Application.Current.Windows.OfType<ChatWindow>().Single();
            Send(guestChat, GuestMessage);
            await Until(() => Find<Button>(host, "ChatButton").Content.ToString().Contains("1 条未读"),
                "Both players can chat in the private friend room");
            host.Show();
            Click(host, "Leave");
            await Until(() => Find<TextBlock>(host, "PresenceText").Text == "单人陪伴", "The host can leave the friend room");
            await Task.Delay(2700);
            if (BothOnline(host, guest) || host.GetInvite() != null)
                throw new Exception("Leaving a friend room should not rejoin it automatically.");
        }

        private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement
        {
            var match = root as T;
            if (match != null && match.Name == name) return match;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                var result = Named<T>(child, name);
                if (result != null) return result;
            }
            return null;
        }

        private static bool IsButtonReady(Window window, string name)
        {
            var button = Named<Button>(window, name);
            return button != null && button.IsEnabled;
        }

        private static void ClickNamed(Window window, string name)
        {
            var button = Named<Button>(window, name);
            if (button == null || !button.IsEnabled) throw new Exception(name + " should be available.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
                HasMessage(guestChat, FollowUpMessage, false) &&
                hostChat.Current.Messages.Count == 4 && guestChat.Current.Messages.Count == 4,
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

        private static PetChatBubble ChatBubble(PetWindow pet)
        {
            return ((Grid)pet.Content).Children.OfType<PetChatBubble>().Single();
        }

        private static PetChatShortcut Shortcut(PetWindow pet)
        {
            return ((Grid)pet.Content).Children.OfType<PetChatShortcut>().Single();
        }

        private static async Task<Button> GetShortcut(PetWindow pet)
        {
            var popup = Shortcut(pet);
            var button = (Button)popup.Child;
            await Until(() => popup.IsOpen && PresentationSource.FromVisual(button) != null && button.ActualWidth > 0,
                "The desktop chat button is visible");
            return button;
        }

        private static async Task CheckPetPlacement()
        {
            var local = new PetWindow("klee", "Placement: local", () => { }, () => { }, () => { });
            var friend = new PetWindow("melody", "Placement: friend", () => { }, () => { }, () => { });
            var placement = new PetPlacement(local, () => { });
            placement.SetCompanion(friend);
            local.Show();
            friend.Show();
            await GetShortcut(local);
            var work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            var origin = new Drawing.Point(work.Left + work.Width / 4, work.Top + work.Height / 3);
            local.MoveTo(origin);
            int width = local.DesktopBounds.Width;
            friend.MoveTo(new Drawing.Point(origin.X + width + 40, origin.Y + 20));
            var farAway = friend.DesktopBounds.Location;
            placement.MovePet(local, new Drawing.Point(origin.X - 14, origin.Y), false);
            placement.FinishDrag(local, true);
            if (friend.DesktopBounds.Location != farAway) throw new Exception("Moving a separated pet must leave its companion in place.");

            placement.MovePet(friend, new Drawing.Point(local.DesktopBounds.X + width - 12, origin.Y + 12), false);
            placement.FinishDrag(friend, true);
            if (friend.DesktopBounds.Y != local.DesktopBounds.Y || friend.DesktopBounds.X >= local.DesktopBounds.Right)
                throw new Exception("A nearby drop should align both pets side by side.");
            var original = local.DesktopBounds.Location;
            var target = friend.DesktopBounds.Location + new Drawing.Size(35, 30);
            placement.MovePet(friend, target, false);
            if (local.DesktopBounds.Location != original + new Drawing.Size(35, 30))
                throw new Exception("Dragging the companion should move the pair by the same distance.");

            var button = await GetShortcut(local);
            var pair = Drawing.Rectangle.Union(local.DesktopBounds, friend.DesktopBounds);
            Point click = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            if (Math.Abs(click.X - (pair.Left + pair.Width / 2.0)) > 3 || click.Y <= pair.Bottom ||
                WindowFromPoint(new NativePoint(click)) != ((HwndSource)PresentationSource.FromVisual(button)).Handle)
                throw new Exception("The shared chat button should be centered below both pets and receive clicks.");

            var friendBefore = friend.DesktopBounds;
            var localBefore = local.DesktopBounds;
            ClickSize(local, "放大");
            ClickSize(friend, "缩小");
            await Until(() => local.DesktopBounds.Width > localBefore.Width &&
                friend.DesktopBounds.Width < friendBefore.Width, "Each pet can be resized separately from its right-click menu");
            if (local.DesktopBounds.Bottom != friend.DesktopBounds.Bottom)
                throw new Exception("Different-sized pets should keep their feet aligned when paired.");
            ClickSize(friend, "恢复默认大小");
            await Until(() => friend.DesktopBounds.Width == friendBefore.Width, "Reset restores the selected pet's default size");
            var resizedPair = Drawing.Rectangle.Union(local.DesktopBounds, friend.DesktopBounds);
            await Until(() => {
                var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                return Math.Abs(center.X - (resizedPair.Left + resizedPair.Width / 2.0)) <= 3 &&
                    center.Y > resizedPair.Bottom;
            }, "The chat cloud stays centered below the resized pair");

            original = local.DesktopBounds.Location;
            placement.Separate(friend);
            if (friend.DesktopBounds.IntersectsWith(local.DesktopBounds)) throw new Exception("Splitting should move the selected pet clear.");
            placement.MovePet(friend, friend.DesktopBounds.Location + new Drawing.Size(10, 0), false);
            if (local.DesktopBounds.Location != original) throw new Exception("Splitting should restore independent movement.");
            friend.Close();
            local.Close();
            Console.WriteLine("Pets move independently, snap together, drag as a pair, and can be split again");
        }

        private static void ClickSize(PetWindow pet, string title)
        {
            var menu = ((Grid)pet.Content).ContextMenu.Items.OfType<MenuItem>()
                .Single(item => item.Header.ToString().StartsWith("大小"));
            var action = menu.Items.OfType<MenuItem>().Single(item => item.Header.ToString() == title);
            if (!action.IsEnabled) throw new Exception("Resize action is disabled: " + title);
            action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        private static bool OnlySenderSays(string color, string text)
        {
            var pets = Application.Current.Windows.OfType<PetWindow>().ToArray();
            if (pets.Length != 4) return false;
            var open = pets.Where(pet => ChatBubble(pet).IsOpen).ToArray();
            var sprites = new[] { "idle", "blink", "wave", "pet", "feed" }.Select(action => Art.Sprite(color, action));
            return open.Length == 2 && open.Select(pet => pet.Title).Distinct().Count() == 2 && open.All(pet =>
            {
                var bubble = ChatBubble(pet);
                var sprite = (Image)((Grid)pet.Content).Children[0];
                return sprites.Any(image => image == sprite.Source) && PresentationSource.FromVisual(bubble.Child) != null &&
                    ((TextBlock)((Border)bubble.Child).Child).Text == text;
            });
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
            desktopCat.ShowChatBubble("桌面气泡测试");
            var popup = ChatBubble(desktopCat);
            await Until(() => PresentationSource.FromVisual(popup.Child) != null,
                "The message bubble opens in its own desktop window");
            var bubbleOrigin = popup.Child.PointToScreen(new Point());
            if (bubbleOrigin.Y >= desktopCat.PointToScreen(new Point()).Y ||
                WindowFromPoint(new NativePoint(popup.Child.PointToScreen(new Point(15, 15)))) ==
                    ((HwndSource)PresentationSource.FromVisual(popup.Child)).Handle)
                throw new Exception("The bubble should appear above the pet and allow clicks through.");
            desktopCat.Left += 80;
            await Until(() => popup.Child.PointToScreen(new Point()).X >= bubbleOrigin.X + 70,
                "The bubble follows the pet when it moves");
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
