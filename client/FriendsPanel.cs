using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Pawroom
{
    internal sealed partial class PanelWindow
    {
        private readonly SemaphoreSlim friendsNetwork = new SemaphoreSlim(1);
        private FriendsClient friendsClient;
        private FriendsWindow friendsWindow;
        private KnockDoorWindow knockDoor;
        private string knockDoorError;
        private FriendState friendsState;
        private CancellationTokenSource friendsLoop;
        private string lastFriendRoom;
        private string friendNotice;
        private string friendNetworkError;
        private bool friendsBusy;

        private bool AvailableForKnock
        {
            get { return entry == null && !connecting && !changingAppearance && !savingNickname && !quitting; }
        }

        private void ConfigureFriends(Uri host, bool autoHost)
        {
            if (host == null && (autoHost || preferences.UseTemporaryAddress || String.IsNullOrEmpty(preferences.FriendAddress)))
                return;
            try
            {
                var address = host ?? FriendsClient.ReadServiceAddress(preferences.FriendAddress);
                var local = host == null ? null : Relay.ReadAddress(preferences.Address);
                friendsClient = new FriendsClient(preferences, address, local);
                friendsClient.Remember(preferences);
                Loaded += delegate { StartFriends(); };
                if (host != null) ContentRendered += delegate { if (friendsWindow == null) OpenFriends(); };
            }
            catch (RelayError problem) { friendNotice = ExplainFriends(problem); }
        }

        private void OpenFriends()
        {
            if (quitting) return;
            if (friendsWindow == null)
            {
                friendsWindow = new FriendsWindow(async card => await AddFriend(card), CopyFriendCard,
                    async (operation, body) => await PostFriend(operation, body));
                friendsWindow.Closed += delegate { friendsWindow = null; };
            }
            RefreshFriends();
            friendsWindow.Show();
            friendsWindow.WindowState = WindowState.Normal;
            friendsWindow.Activate();
        }

        private void StartFriends()
        {
            if (friendsLoop != null || friendsClient == null || quitting) return;
            friendsLoop = new CancellationTokenSource();
            WatchUpdates(friendsLoop.Token);
            WatchFriends(friendsLoop);
        }

        private void StopFriends()
        {
            if (friendsLoop != null) friendsLoop.Cancel();
            friendsLoop = null;
            CloseKnockDoor();
        }

        private async void WatchFriends(CancellationTokenSource source)
        {
            var stop = source.Token;
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        await WithFriendsNetwork(async () =>
                        {
                            ApplyFriends(await friendsClient.State(preferences.Nickname, preferences.Color, AvailableForKnock, stop));
                        }, stop);
                    }
                    catch (Exception problem)
                    {
                        if (stop.IsCancellationRequested) return;
                        friendNetworkError = ExplainFriends(problem);
                        RefreshFriends();
                    }
                    await Task.Delay(friendNetworkError == null ? 2500 : 5000, stop);
                }
            }
            catch (OperationCanceledException) { }
            finally { source.Dispose(); }
        }

        private async Task WithFriendsNetwork(Func<Task> work, CancellationToken stop)
        {
            await friendsNetwork.WaitAsync(stop);
            try { if (!quitting && !stop.IsCancellationRequested) await work(); }
            finally { friendsNetwork.Release(); }
        }

        private async Task AddFriend(string card)
        {
            if (friendsBusy || quitting) return;
            string id;
            Uri address;
            if (!FriendsClient.ReadCard(card, out id, out address))
            {
                friendNotice = "请粘贴对方复制的完整好友名片。";
                RefreshFriends();
                return;
            }
            if (entry != null || connecting)
            {
                friendNotice = "先退出当前房间，再添加好友。";
                RefreshFriends();
                return;
            }
            if (friendsClient != null && !friendsClient.PublicAddress.Equals(address))
            {
                friendNotice = "这张名片来自另一台联机服务。请使用同一台开房电脑上的好友名片。";
                RefreshFriends();
                return;
            }
            if (friendsClient == null)
            {
                friendsBusy = true;
                friendNotice = "正在连接好友服务…";
                RefreshFriends();
                try
                {
                    var connected = new FriendsClient(preferences, address, null);
                    connected.Remember(preferences, selectService: false);
                    await connected.State(preferences.Nickname, preferences.Color, true, CancellationToken.None);
                    var added = await connected.Post("add", new { target = id }, CancellationToken.None);
                    if (quitting || entry != null || connecting) return;
                    friendsClient = connected;
                    friendsClient.Remember(preferences);
                    ApplyFriends(added);
                    if (friendsWindow != null) friendsWindow.ClearCard();
                    friendNotice = null;
                    UpdatePanel();
                    StartFriends();
                }
                catch (Exception error) { friendNotice = ExplainFriends(error); }
                finally
                {
                    friendsBusy = false;
                    if (!quitting) RefreshFriends();
                }
                return;
            }
            await PostFriend("add", new { target = id });
        }

        private async Task PostFriend(string operation, object body)
        {
            if (friendsBusy || quitting || friendsClient == null || friendsLoop == null) return;
            friendsBusy = true;
            if (operation == "knock-answer") knockDoorError = null;
            friendNotice = "正在处理…";
            RefreshFriends();
            var stop = friendsLoop.Token;
            try
            {
                await WithFriendsNetwork(async () =>
                {
                    ApplyFriends(await friendsClient.State(preferences.Nickname, preferences.Color, AvailableForKnock, stop));
                    ApplyFriends(await friendsClient.Post(operation, body, stop));
                    if (operation == "add" && friendsWindow != null) friendsWindow.ClearCard();
                    friendNotice = null;
                }, stop);
            }
            catch (Exception error)
            {
                if (!stop.IsCancellationRequested)
                {
                    friendNotice = ExplainFriends(error);
                    if (operation == "knock-answer") knockDoorError = friendNotice;
                }
            }
            finally
            {
                friendsBusy = false;
                if (!quitting) RefreshFriends();
            }
        }

        private void ApplyFriends(FriendState state)
        {
            if (quitting) return;
            var prior = friendsState;
            friendsState = state;
            friendNetworkError = null;
            var incoming = state.knocks.FirstOrDefault(knock => knock.incoming && knock.status == "pending" &&
                (prior == null || !prior.knocks.Any(old => old.id == knock.id)));
            if (incoming != null && (friendsWindow == null || !friendsWindow.IsActive))
                ShowTrayNotice("好友来敲门了", incoming.peer.nickname + " 在门外等你。点这里查看。",
                    () => { if (knockDoor != null) knockDoor.Activate(); else OpenFriends(); });
            if (state.room != null && state.room.privateRoom && AvailableForKnock && state.room.token != lastFriendRoom)
            {
                StartRoom(friendsClient.Relay, state.room, null);
                ShowFeedback("敲门成功，已和好友联机。");
                friendNotice = "已进入好友房间。可以点桌宠下方的小云朵聊天。";
            }
            RefreshFriends();
        }

        private void CopyFriendCard()
        {
            var card = GetFriendCard();
            if (card == null) return;
            try
            {
                Clipboard.SetText(card);
                friendNotice = "名片已复制。发给好友，对方只需加一次。";
            }
            catch (ExternalException) { friendNotice = "剪贴板暂时不可用，请再点一次。"; }
            RefreshFriends();
        }

        internal string GetFriendCard()
        {
            return friendsState == null || friendsClient == null ? null :
                "pawfriend:" + friendsState.self + ":" + friendsClient.PublicAddress.AbsoluteUri;
        }

        private void RefreshFriends()
        {
            var state = friendNetworkError == null ? friendsState : null;
            var pending = state == null ? 0 : state.requests.Count(item => item.incoming) +
                state.knocks.Count(item => item.incoming && item.status == "pending");
            Element<Button>("FriendsButton").Content = pending > 0 ? "好友 · " + pending : "好友";
            RefreshKnockDoor(state);
            if (friendsWindow == null) return;
            var status = friendNetworkError ?? friendNotice ??
                (friendsClient == null ? "粘贴在开房电脑上复制的好友名片。" :
                    state == null ? "正在连接好友服务…" :
                        entry != null ? "你正在房间里，退出后就能再敲门。" : "双方都开着桌宠时可以敲门。");
            friendsWindow.Render(state, status, friendsBusy, AvailableForKnock);
        }

        private void RefreshKnockDoor(FriendState state)
        {
            var waiting = quitting || entry != null || state == null ? null :
                state.knocks.FirstOrDefault(item => item.incoming && item.status == "pending");
            if (waiting == null)
            {
                CloseKnockDoor();
                return;
            }
            if (knockDoor == null)
            {
                knockDoor = new KnockDoorWindow(localPet,
                    async accept => await PostFriend("knock-answer", new { id = knockDoor.KnockId, accept }));
                knockDoor.Closed += delegate { knockDoor = null; };
            }
            if (knockDoor.KnockId != waiting.id) knockDoorError = null;
            knockDoor.Update(waiting, friendsBusy, AvailableForKnock && waiting.peer.available, knockDoorError);
        }

        private void CloseKnockDoor()
        {
            if (knockDoor != null) knockDoor.Close();
            knockDoorError = null;
        }

        private static string ExplainFriends(Exception error)
        {
            var failure = error as RelayError;
            if (failure != null)
            {
                switch (failure.Code)
                {
                    case "friend_missing": return "找不到这个好友，或这张名片是你自己的。";
                    case "friend_unavailable": return "好友离线或正在房间里，稍后再敲门。";
                    case "friend_limit": return "待处理的请求或好友数量已达上限。";
                    case "not_friends": return "先成为好友，再敲门。";
                    case "request_missing": return "这个请求已经处理或已过期。";
                    case "friend_https": return "异地加好友需要 HTTPS 联机地址。";
                    case "unknown_route": return "这台服务器还没有好友功能，请更新并重启开房脚本。";
                    case "rate_limited": return "操作太频繁，请稍后重试。";
                }
            }
            return "暂时连不上好友服务，请确认开房窗口还在运行。";
        }
    }
}
