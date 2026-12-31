using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Pawroom
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            bool friendTest = args.Length == 2 && args[0] == "--friend-test";
            var options = friendTest ? new Preferences { SaveToDisk = false, Nickname = "测试玩家" } : Preferences.Load();
            bool autoHost = (args.Length == 2 || args.Length == 3) && args[0] == "--host";
            bool friendHost = args.Length == 3 && args[0] == "--friend-host";
            Uri hostInviteAddress = null;
            Uri friendHostAddress = null;
            if (autoHost || friendHost || friendTest || (args.Length == 2 && args[0] == "--server"))
            {
                try
                {
                    options.Address = Relay.ReadAddress(args[1]).AbsoluteUri;
                    options.UseTemporaryAddress = true;
                    if (autoHost && args.Length == 3)
                        hostInviteAddress = Relay.ReadAddress(args[2]);
                    if (friendHost) friendHostAddress = FriendsClient.ReadServiceAddress(args[2]);
                    if (friendTest && Relay.ReadAddress(args[1]).IsLoopback)
                        friendHostAddress = FriendsClient.ReadServiceAddress(args[1]);
                }
                catch (RelayError)
                {
                    MessageBox.Show("请填写有效的联机服务地址。", "陪陪");
                    return;
                }
            }
            try
            {
                application.Run(new PanelWindow(options, autoHost: autoHost,
                    hostInviteAddress: hostInviteAddress, friendHostAddress: friendHostAddress));
            }
            catch (Exception error)
            {
                MessageBox.Show("无法启动陪陪。\n" + error.Message, "陪陪", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    internal sealed partial class PanelWindow : Window
    {
        private readonly Preferences preferences;
        private readonly Uri hostInviteAddress;
        private readonly Grid layout;
        private readonly PetWindow localPet;
        private readonly PetPlacement placement;
        private readonly Forms.NotifyIcon tray;
        private readonly Icon trayIcon;
        private readonly Forms.ToolStripMenuItem trayPets;
        private PetWindow remotePet;
        private Relay relay;
        private Uri roomInviteAddress;
        private Entry entry;
        private Member companion;
        private CancellationTokenSource roomLoop;
        private int revision;
        private bool connecting;
        private bool reconnecting;
        private bool petsVisible = true;
        private bool quitting;
        private bool quitComplete;
        private string roomColor;
        private readonly ChatHistory chatHistory;
        private ChatWindow chatWindow;
        private Conversation conversation;
        private PendingSend pendingSend;
        private bool supportsChat;
        private int unreadMessages;
        private bool savingNickname;
        private bool changingAppearance;

        public PanelWindow(Preferences preferences, ChatHistory chatHistory = null, bool autoHost = false,
            Uri hostInviteAddress = null, Uri friendHostAddress = null)
        {
            this.preferences = preferences;
            this.hostInviteAddress = hostInviteAddress;
            this.chatHistory = chatHistory ?? new ChatHistory();
            Title = "陪陪";
            Width = 430;
            SizeToContent = SizeToContent.Height;
            MaxHeight = Math.Min(670, SystemParameters.WorkArea.Height);
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 246, 238));
            Icon = Art.Sprite("klee");
            using (var stream = GetType().Assembly.GetManifestResourceStream("Panel.xaml"))
                layout = (Grid)XamlReader.Load(stream);
            Content = layout;
            Element<System.Windows.Controls.Image>("BrandCat").Source = Art.Sprite("klee");
            Element<TextBox>("ServerAddress").Text = preferences.Address;
            Element<TextBox>("NicknameInput").Text = preferences.Nickname;
            localPet = new PetWindow(preferences.Color, "我的桌宠", () => GestureAt("pet", false), OpenPanel, TogglePets,
                preferences.LocalPetScale);
            placement = new PetPlacement(localPet, OpenChat);
            placement.ScaleChanged += (pet, scale) =>
            {
                if (pet == localPet) preferences.LocalPetScale = scale;
                else preferences.FriendPetScale = scale;
                preferences.Save();
            };

            using (var stream = GetType().Assembly.GetManifestResourceStream("pawroom.ico"))
            using (var icon = new Icon(stream))
                trayIcon = (Icon)icon.Clone();
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开陪陪", null, delegate { OpenPanel(); });
            menu.Items.Add("好友聊天", null, delegate { OpenChat(); });
            menu.Items.Add("好友", null, delegate { OpenFriends(); });
            trayUpdate = menu.Items.Add("更新", null, async delegate { await InstallUpdate(); });
            trayUpdate.Visible = false;
            trayPets = (Forms.ToolStripMenuItem)menu.Items.Add("隐藏桌宠", null, delegate { TogglePets(); });
            menu.Items.Add("回到桌角", null, delegate { ResetPlacement(); });
            menu.Items.Add("退出陪陪", null, async delegate { await Quit(); });
            tray = new Forms.NotifyIcon { Text = "陪陪", Icon = trayIcon, ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { OpenPanel(); };
            tray.BalloonTipClicked += delegate { if (onTrayNoticeClick != null) onTrayNoticeClick(); };

            Element<Button>("HidePanel").Click += delegate { Hide(); };
            Element<Button>("SettingsButton").Click += delegate
            {
                var settings = Element<Border>("Settings");
                settings.Visibility = settings.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                if (settings.Visibility == Visibility.Visible)
                    Dispatcher.BeginInvoke(new Action(() => settings.BringIntoView()));
            };
            Element<Button>("ResetButton").Click += delegate { ResetPlacement(); };
            Element<Button>("PetsButton").Click += delegate { TogglePets(); };
            Element<Button>("Klee").Click += async delegate { await SetColor("klee"); };
            Element<Button>("Melody").Click += async delegate { await SetColor("melody"); };
            Element<Button>("Niuniu").Click += async delegate { await SetColor("niuniu"); };
            Element<Button>("SaveNickname").Click += async delegate { await SaveNickname(); };
            Element<TextBox>("NicknameInput").KeyDown += async delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == Key.Enter) await SaveNickname();
            };
            Element<Button>("CreateRoom").Click += async delegate { await Enter(false); };
            Element<Button>("JoinRoom").Click += async delegate { await Enter(true); };
            Element<Button>("Leave").Click += async delegate { await Leave(); };
            Element<Button>("CopyCode").Click += delegate { CopyCode(); };
            Element<Button>("ChatButton").Click += delegate { OpenChat(); };
            Element<Button>("FriendsButton").Click += delegate { OpenFriends(); };
            Element<Button>("InstallUpdateButton").Click += async delegate { await InstallUpdate(); };
            Element<Button>("Wave").Click += delegate { GestureAt("wave", companion != null && companion.online && !reconnecting); };
            Element<Button>("Pet").Click += delegate { GestureAt("pet", companion != null && companion.online && !reconnecting); };
            Element<Button>("Feed").Click += delegate { GestureAt("feed", companion != null && companion.online && !reconnecting); };
            Element<TextBox>("InviteInput").TextChanged += delegate { RefreshEntryControls(); };
            Element<TextBox>("InviteInput").KeyDown += async delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Element<Button>("JoinRoom").IsEnabled) await Enter(true);
            };
            Element<TextBox>("ServerAddress").LostKeyboardFocus += delegate { RememberAddress(); };
            Loaded += delegate
            {
                if (!localPet.IsLoaded && petsVisible)
                {
                    localPet.Show();
                    ResetPlacement();
                }
            };
            if (autoHost)
                ContentRendered += async delegate
                {
                    if (entry == null && !connecting) await Enter(false);
                };
            ConfigureFriends(friendHostAddress, autoHost);
            StateChanged += delegate
            {
                if (WindowState == WindowState.Minimized) Hide();
            };
            Closing += OnClosing;
            UpdatePanel();
        }

        private T Element<T>(string name) where T : FrameworkElement
        {
            return (T)layout.FindName(name);
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (quitComplete) return;
            e.Cancel = true;
            Hide();
        }

        private async Task Quit()
        {
            if (quitting) return;
            quitting = true;
            StopFriends();
            Hide();
            await Leave();
            chatHistory.FlushPending();
            tray.Visible = false;
            tray.Dispose();
            trayIcon.Dispose();
            localPet.Close();
            quitComplete = true;
            Application.Current.Shutdown();
        }

        private void OpenPanel()
        {
            if (quitting) return;
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        private async Task SetColor(string color)
        {
            if (connecting || reconnecting || changingAppearance || quitting) return;
            changingAppearance = true;
            UpdatePanel();
            try
            {
                var session = entry;
                if (session != null) await relay.ChangeAppearance(session, color);
                preferences.Color = color;
                preferences.Save();
                if (entry == null) localPet.SetColor(color);
                ShowFeedback("桌宠已换成" + Art.Name(color) + "。");
            }
            catch (Exception error)
            {
                var failure = error as RelayError;
                ShowFeedback(failure != null && failure.Code == "unknown_route" ?
                    "请更新并重启开房服务，再切换形象。" : Explain(error), true);
            }
            finally
            {
                changingAppearance = false;
                UpdatePanel();
            }
        }

        private async Task SaveNickname()
        {
            if (savingNickname || connecting || reconnecting) return;
            var input = Element<TextBox>("NicknameInput");
            var status = Element<TextBlock>("NicknameStatus");
            string nickname = input.Text.Trim();
            if (!Preferences.ValidNickname(nickname))
            {
                status.Text = "请输入 1 到 20 个字符的昵称。";
                return;
            }
            savingNickname = true;
            status.Text = "正在保存昵称…";
            UpdatePanel();
            try
            {
                var session = entry;
                if (session != null) await relay.Rename(session, nickname);
                preferences.Nickname = nickname;
                preferences.Save();
                input.Text = nickname;
                status.Text = "昵称已保存。";
            }
            catch (Exception error)
            {
                status.Text = Explain(error);
            }
            finally
            {
                savingNickname = false;
                UpdatePanel();
            }
        }

        private void TogglePets()
        {
            petsVisible = !petsVisible;
            if (petsVisible)
            {
                localPet.Show();
                bool newPetWindow = remotePet != null && !remotePet.IsLoaded;
                if (remotePet != null) remotePet.Show();
                if (newPetWindow) placement.PlaceCompanion();
            }
            else
            {
                localPet.Hide();
                if (remotePet != null) remotePet.Hide();
            }
            UpdatePanel();
        }

        private void ResetPlacement()
        {
            placement.Reset(Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea);
            if (!petsVisible) ShowFeedback("已设为桌角。点击「显示桌宠」让小猫回来。");
        }

        private static bool ValidCode(string value)
        {
            return Regex.IsMatch(value, "^[A-HJ-NP-Z2-9]{6}$", RegexOptions.CultureInvariant);
        }

        private bool ReadInvite(out string code, out Uri address)
        {
            var text = Element<TextBox>("InviteInput").Text.Trim();
            address = null;
            code = text.ToUpperInvariant();
            if (ValidCode(code)) return true;

            const string prefix = "pawroom:";
            if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                text.Length <= prefix.Length + 7 || text[prefix.Length + 6] != ':') return false;
            code = text.Substring(prefix.Length, 6).ToUpperInvariant();
            if (!ValidCode(code)) return false;
            try { address = Relay.ReadAddress(text.Substring(prefix.Length + 7)); }
            catch (RelayError) { return false; }
            return true;
        }

        private void RefreshEntryControls()
        {
            Element<TextBlock>("InviteHint").Visibility = Element<TextBox>("InviteInput").Text.Length == 0
                ? Visibility.Visible : Visibility.Collapsed;
            Element<Button>("CreateRoom").IsEnabled = !connecting && !savingNickname && !changingAppearance;
            string code;
            Uri address;
            Element<Button>("JoinRoom").IsEnabled = !connecting && !savingNickname && !changingAppearance && ReadInvite(out code, out address);
        }

        private void RememberAddress()
        {
            if (entry != null || connecting) return;
            try
            {
                preferences.Address = Relay.ReadAddress(Element<TextBox>("ServerAddress").Text).AbsoluteUri.TrimEnd('/');
                preferences.Save();
            }
            catch (RelayError) { }
        }

        private async Task Enter(bool joining)
        {
            if (friendsClient != null || connecting || savingNickname || changingAppearance || entry != null || quitting) return;
            string code = null;
            Uri invitedAddress = null;
            if (joining && !ReadInvite(out code, out invitedAddress)) return;
            connecting = true;
            UpdatePanel();
            ShowFeedback(joining ? "正在加入房间…" : "正在创建房间…");
            try
            {
                Uri address = invitedAddress ?? Relay.ReadAddress(Element<TextBox>("ServerAddress").Text);
                var connection = new Relay(address);
                Entry result = await connection.Enter(code, preferences.Color, preferences.Nickname);
                if (quitting) return;
                if (invitedAddress == null)
                {
                    preferences.Address = address.AbsoluteUri.TrimEnd('/');
                    preferences.Save();
                }
                StartRoom(connection, result, joining ? address : (hostInviteAddress ?? address));
                if (joining) Element<TextBox>("InviteInput").Clear();
                ShowFeedback(joining ? "已和好友联机。" : "点击「复制邀请」，把整条邀请发给好友。");
            }
            catch (Exception problem)
            {
                if (entry != null) ClearRoom();
                ShowFeedback(Explain(problem), true);
            }
            finally
            {
                connecting = false;
                UpdatePanel();
            }
        }

        private void StartRoom(Relay connection, Entry result, Uri invitation)
        {
            ValidateEntry(result);
            relay = connection;
            entry = result;
            roomInviteAddress = result.privateRoom ? null : invitation;
            conversation = chatHistory.Start(result.code);
            revision = result.revision;
            roomLoop = new CancellationTokenSource();
            Apply(result);
            RefreshChatChoices(true);
            Watch(connection, result, roomLoop);
        }

        private static void ValidateEntry(Entry result)
        {
            if (result == null || result.code == null || !ValidCode(result.code) || String.IsNullOrEmpty(result.token) ||
                String.IsNullOrEmpty(result.self) || result.members == null || !result.members.Any(m => m != null && m.id == result.self))
                throw new RelayError("server_error");
        }

        private async void Watch(Relay connection, Entry session, CancellationTokenSource source)
        {
            CancellationToken stop = source.Token;
            try
            {
                int retry = 1;
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        var state = await connection.Sync(session, reconnecting ? -1 : revision, stop);
                        if (stop.IsCancellationRequested) return;
                        bool restored = reconnecting;
                        reconnecting = false;
                        retry = 1;
                        Apply(state);
                        if (restored) ShowFeedback("连接已恢复，还是原来的房间。");
                    }
                    catch (Exception problem)
                    {
                        if (stop.IsCancellationRequested) return;
                        var failure = problem as RelayError;
                        if (failure != null && (failure.Code == "session_lost" || failure.Code == "invalid_revision"))
                        {
                            ClearRoom();
                            ShowFeedback("房间已失效，请重新创建或加入。", true);
                            return;
                        }
                        reconnecting = true;
                        UpdatePanel();
                        ShowFeedback("连接中断，正在重连…", true);
                    }
                    if (!reconnecting) continue;
                    await Task.Delay(TimeSpan.FromSeconds(retry), stop);
                    retry = Math.Min(retry * 2, 8);
                }
            }
            catch (OperationCanceledException)
            {
                if (!stop.IsCancellationRequested) throw;
            }
            finally { source.Dispose(); }
        }

        private void Apply(Snapshot state)
        {
            var self = state.members == null ? null : state.members.FirstOrDefault(m => m != null && m.id == entry.self);
            if (self == null) throw new RelayError("session_lost");
            if (Art.Name(self.color) == null) throw new RelayError("server_error");
            roomColor = self.color;
            localPet.SetColor(LocalColor());
            var next = state.members.FirstOrDefault(m => m != null && m.id != entry.self);
            if (next != null && Art.Name(next.color) == null)
                throw new RelayError("server_error");
            bool newCompanion = next != null && (companion == null || companion.id != next.id);
            bool companionLeft = next == null && companion != null;
            if (next == null || newCompanion)
            {
                if (remotePet != null)
                {
                    placement.SetCompanion(null);
                    remotePet.Close();
                }
                remotePet = null;
            }
            companion = next;
            if (newCompanion)
            {
                remotePet = new PetWindow(next.color, "好友的桌宠", () => GestureAt("pet", true), OpenPanel, TogglePets,
                    preferences.FriendPetScale);
                placement.SetCompanion(remotePet);
                if (petsVisible)
                {
                    remotePet.Show();
                    placement.PlaceCompanion();
                }
            }
            if (remotePet != null)
            {
                remotePet.SetColor(next.color);
                remotePet.Opacity = next.online ? 1 : .48;
            }
            supportsChat = state.messages != null;
            RecordChat(conversation, entry.self, state.messages);
            UpdatePanel();
            if (newCompanion) ShowFeedback(FriendName() + "加入了。点桌宠可以互动。");
            if (companionLeft) ShowFeedback(entry.privateRoom ? "好友离开了。你可以退出房间后再去好友页敲门。" :
                "好友离开了。你可以用当前邀请码再邀请好友。");
            foreach (var gesture in state.events ?? new Gesture[0])
                if (gesture != null && gesture.revision > revision)
                    Play(gesture.kind, gesture.target != entry.self, gesture.from != entry.self);
            revision = state.revision;
        }

        private async Task Leave()
        {
            var session = entry;
            var connection = relay;
            var history = conversation;
            int lastSeen = revision;
            if (session == null) return;
            ClearRoom();
            ShowFeedback("已离开房间。");
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
            {
                try
                {
                    var final = await connection.Leave(session, lastSeen, timeout.Token);
                    RecordChat(history, session.self, final.messages);
                }
                catch (RelayError) { }
                catch (System.Net.Http.HttpRequestException) { }
                catch (OperationCanceledException) { }
            }
        }

        private void ClearRoom()
        {
            if (roomLoop != null) roomLoop.Cancel();
            roomLoop = null;
            if (entry != null && entry.privateRoom) lastFriendRoom = entry.token;
            if (remotePet != null)
            {
                placement.SetCompanion(null);
                remotePet.Close();
            }
            remotePet = null;
            companion = null;
            entry = null;
            relay = null;
            roomInviteAddress = null;
            roomColor = null;
            localPet.SetColor(LocalColor());
            localPet.DismissChatBubble();
            reconnecting = false;
            conversation = null;
            pendingSend = null;
            supportsChat = false;
            unreadMessages = 0;
            RefreshChatChoices(false);
            UpdatePanel();
        }

        private async void GestureAt(string kind, bool toRemote)
        {
            var session = entry;
            if (session == null || (reconnecting && !toRemote))
            {
                Play(kind, false, false);
                return;
            }
            var target = toRemote ? companion : null;
            if (toRemote && (target == null || !target.online || reconnecting))
            {
                ShowFeedback("好友还没连上，稍等一下。", true);
                return;
            }
            try { await relay.Act(session, kind, target == null ? session.self : target.id); }
            catch (Exception problem)
            {
                if (entry != session) return;
                var error = problem as RelayError;
                if (error == null || error.Code != "too_fast") ShowFeedback(Explain(problem), true);
            }
        }

        private void Play(string kind, bool toRemote, bool fromRemote)
        {
            var target = toRemote ? remotePet : localPet;
            if (target == null) return;
            target.Play(kind);
            string action;
            switch (kind)
            {
                case "wave": action = "挥手"; break;
                case "pet": action = "摸头"; break;
                case "feed": action = "投喂"; break;
                default: return;
            }
            var preview = Element<System.Windows.Controls.Image>(toRemote ? "PreviewFriend" : "PreviewSelf");
            var color = toRemote ? CompanionColor() : LocalColor();
            preview.Source = Art.Sprite(color, kind);
            var previousAnimation = preview.Tag as System.Windows.Threading.DispatcherTimer;
            if (previousAnimation != null) previousAnimation.Stop();
            var animation = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1850) };
            animation.Tick += delegate
            {
                animation.Stop();
                preview.Tag = null;
                if (preview.Source == Art.Sprite(color, kind)) preview.Source = Art.Sprite(color);
            };
            preview.Tag = animation;
            animation.Start();
            ShowFeedback((fromRemote ? FriendName() : "你") + "给" + (toRemote ? "好友的桌宠" : "你的桌宠") + "送了一次" + action + "。");
        }

        private string CompanionColor()
        {
            return companion == null ? (LocalColor() == "klee" ? "melody" : "klee") : companion.color;
        }

        private string FriendName()
        {
            return companion == null || String.IsNullOrWhiteSpace(companion.nickname) ? "好友" : companion.nickname;
        }

        private string LocalColor()
        {
            return roomColor ?? preferences.Color;
        }

        internal string GetInvite()
        {
            if (entry == null || roomInviteAddress == null) return null;
            return "pawroom:" + entry.code + ":" + roomInviteAddress.AbsoluteUri;
        }

        private void CopyCode()
        {
            string invite = GetInvite();
            if (invite == null) return;
            try
            {
                Clipboard.SetText(invite);
                ShowFeedback("已复制邀请。请朋友粘贴到加入框，点击「加入」。");
            }
            catch (ExternalException) { ShowFeedback("剪贴板暂时不可用，请再点一次「复制邀请」。", true); }
        }

        private void UpdatePanel()
        {
            bool inRoom = entry != null;
            bool together = companion != null && companion.online && !reconnecting;
            Element<StackPanel>("Lobby").Visibility = inRoom || friendsClient != null ? Visibility.Collapsed : Visibility.Visible;
            Element<TextBlock>("FriendsHint").Visibility = !inRoom && friendsClient != null ? Visibility.Visible : Visibility.Collapsed;
            Element<StackPanel>("Room").Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            Element<Button>("Leave").Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            Element<TextBlock>("PresenceText").Text = reconnecting ? "正在重连" :
                together ? "双人在线" : inRoom ? "等待好友" : "单人陪伴";
            Element<System.Windows.Shapes.Ellipse>("StatusDot").Fill = new SolidColorBrush(
                reconnecting ? System.Windows.Media.Color.FromRgb(182, 129, 62) : System.Windows.Media.Color.FromRgb(94, 143, 98));
            Element<TextBlock>("HeroText").Text = together ? "和好友打个招呼吧。" : "拖到桌角，给自己留个小伙伴。";
            var selfPreview = Element<System.Windows.Controls.Image>("PreviewSelf");
            var friendPreview = Element<System.Windows.Controls.Image>("PreviewFriend");
            if (!CurrentArt(selfPreview, LocalColor())) selfPreview.Source = Art.Sprite(LocalColor());
            if (!CurrentArt(friendPreview, CompanionColor())) friendPreview.Source = Art.Sprite(CompanionColor());
            friendPreview.Opacity = together ? 1 : .60;
            if (inRoom)
            {
                Element<TextBlock>("RoomCode").Text = entry.privateRoom ? "好友房间" : entry.code;
                Element<Button>("CopyCode").Visibility = entry.privateRoom ? Visibility.Collapsed : Visibility.Visible;
                Element<TextBlock>("RoomNote").Text = together ? "你 · " + preferences.Nickname + "\n好友 · " + FriendName() :
                    companion != null ? FriendName() + "暂时离线，房间会保留一会儿。" :
                        entry.privateRoom ? "好友已离开。退出房间后可以再去好友页敲门。" : "把整条邀请发给好友，对方粘贴后即可加入。";
            }
            Element<TextBlock>("TargetText").Text = together ? "对好友的桌宠" : "对自己的桌宠";
            bool canChangeAppearance = !connecting && !reconnecting && !changingAppearance;
            Element<Button>("Klee").IsEnabled = canChangeAppearance && LocalColor() != "klee";
            Element<Button>("Melody").IsEnabled = canChangeAppearance && LocalColor() != "melody";
            Element<Button>("Niuniu").IsEnabled = canChangeAppearance && LocalColor() != "niuniu";
            Element<Button>("SaveNickname").IsEnabled = !savingNickname && !connecting && !reconnecting;
            Element<TextBox>("NicknameInput").IsReadOnly = savingNickname || connecting;
            Element<TextBox>("ServerAddress").IsReadOnly = hostInviteAddress != null || inRoom || connecting;
            var visibilityLabel = petsVisible ? "隐藏桌宠" : "显示桌宠";
            Element<Button>("PetsButton").Content = visibilityLabel;
            trayPets.Text = visibilityLabel;
            RefreshEntryControls();
            RefreshChatState();
            RefreshFriends();
        }

        private void OpenChat()
        {
            if (quitting) return;
            if (chatWindow == null)
            {
                chatWindow = new ChatWindow(SendChat);
                chatWindow.Closed += delegate { chatWindow = null; };
                chatWindow.ConversationViewed += delegate
                {
                    if (chatWindow == null || chatWindow.Current != conversation || unreadMessages == 0) return;
                    unreadMessages = 0;
                    RefreshChatState();
                };
            }
            RefreshChatChoices(true);
            chatWindow.Show();
            chatWindow.WindowState = WindowState.Normal;
            chatWindow.Activate();
            chatWindow.FocusDraft();
        }

        private void RefreshChatChoices(bool selectLive)
        {
            if (chatWindow == null) return;
            chatWindow.SetConversations(conversation, chatHistory.Load(), selectLive && conversation != null);
            RefreshChatState();
        }

        private void RefreshChatState()
        {
            Element<Button>("ChatButton").Content = entry == null ? "聊天记录" :
                unreadMessages > 0 ? "聊天  ·  " + unreadMessages + " 条未读" : "聊天";
            placement.SetUnread(entry != null, unreadMessages);
            if (chatWindow == null) return;
            string blocked = ChatBlockReason();
            string status = blocked ?? (companion.online ? FriendName() + "在线" : FriendName() + "暂时离线，重新连上后可收到消息。");
            chatWindow.SetState(blocked == null, status, chatHistory.ReadFailed || chatHistory.HasPending);
        }

        private string ChatBlockReason()
        {
            if (entry == null) return "加入双人房后就可以和好友聊天。";
            if (reconnecting) return "正在重连，连上后可发送消息。";
            if (!supportsChat) return "请更新并重启联机服务。";
            if (companion == null) return "等待好友加入房间。";
            return companion.chat ? null : "请让好友更新到支持聊天的版本。";
        }

        private void RecordChat(Conversation history, string self, ChatMessage[] messages)
        {
            if (history == null || messages == null) return;
            int previousCount = history.Messages.Count;
            int previousRevision = previousCount == 0 ? 0 : history.Messages[previousCount - 1].Message.revision;
            int received = chatHistory.Record(history, self, messages);
            if (history.Messages.Count == previousCount) return;
            if (history != conversation)
            {
                RefreshChatChoices(false);
                return;
            }
            var latest = history.Messages[history.Messages.Count - 1];
            if (latest.Message.revision > previousRevision)
            {
                if (latest.Mine)
                {
                    if (remotePet != null) remotePet.DismissChatBubble();
                    localPet.ShowChatBubble(latest.Text);
                }
                else
                {
                    localPet.DismissChatBubble();
                    if (remotePet != null && companion.id == latest.Message.from)
                        remotePet.ShowChatBubble(latest.Text);
                }
            }
            if (received > 0 && (chatWindow == null || !chatWindow.IsActive || chatWindow.Current != conversation))
                unreadMessages += received;
            if (chatWindow != null) chatWindow.UpdateMessages(history);
            RefreshChatState();
        }

        private async Task<string> SendChat(Conversation history, string text)
        {
            if (history != conversation) return "房间已切换。";
            var blocked = ChatBlockReason();
            if (blocked != null) return blocked;
            var session = entry;
            string target = companion.id;
            var draft = pendingSend;
            if (draft == null || draft.Target != target || draft.Text != text)
            {
                draft = new PendingSend { Target = target, Text = text, Id = Guid.NewGuid().ToString("N") };
                pendingSend = draft;
            }
            try
            {
                var delivered = await relay.SendMessage(session, target, draft.Id, text);
                if (!delivered.IsFor(session.self) || delivered.from != session.self || delivered.id != draft.Id)
                    throw new RelayError("server_error");
                RecordChat(history, session.self, new[] { delivered });
                if (pendingSend == draft) pendingSend = null;
                return null;
            }
            catch (Exception problem)
            {
                if (history.Messages.Any(saved => saved.Message.from == session.self && saved.Message.id == draft.Id))
                {
                    if (pendingSend == draft) pendingSend = null;
                    return null;
                }
                var error = problem as RelayError;
                if (error != null)
                {
                    switch (error.Code)
                    {
                        case "invalid_message": return "请输入 1 到 500 字的文字消息。";
                        case "chat_rate": return "发得太快了，稍等一下再试。";
                        case "chat_limit": return "这个房间已达消息上限。可创建新房间继续聊。";
                        case "chat_unsupported": return "请更新双方客户端和联机服务。";
                        case "target_missing": return "好友已退出房间。";
                    }
                }
                return "暂未确认发送，请重试。";
            }
        }

        private sealed class PendingSend
        {
            public string Target { get; set; }
            public string Text { get; set; }
            public string Id { get; set; }
        }

        private static bool CurrentArt(System.Windows.Controls.Image image, string color)
        {
            return image.Source == Art.Sprite(color) || image.Source == Art.Sprite(color, "wave") ||
                image.Source == Art.Sprite(color, "pet") || image.Source == Art.Sprite(color, "feed");
        }

        private void ShowFeedback(string message, bool error = false)
        {
            var text = Element<TextBlock>("Feedback");
            text.Text = message;
            text.Foreground = error ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(149, 68, 48)) :
                new SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 103, 86));
        }

        private static string Explain(Exception problem)
        {
            var failure = problem as RelayError;
            if (failure != null)
            {
                switch (failure.Code)
                {
                    case "invalid_address": return "请在设置中填写有效的联机服务地址。";
                    case "invalid_nickname": return "请输入 1 到 20 个字符的昵称。";
                    case "invalid_color": return "请更新并重启联机服务后再开房。";
                    case "room_missing": return "找不到这个房间。请检查邀请码和服务地址。";
                    case "room_full": return "这个房间人数已满，最多两人。";
                    case "target_missing": return "好友暂时离线，等小猫回来再试。";
                    case "session_lost": return "房间已失效，请重新创建或加入。";
                    case "rate_limited": return "操作太频繁，请稍等一会儿再试。";
                    case "at_capacity": return "联机服务暂时满了，请稍后试试。";
                    default: return "联机服务暂时无法响应。请检查服务地址。";
                }
            }
            return "连不上联机服务。请确认服务已启动，并检查设置中的地址。";
        }
    }
}
