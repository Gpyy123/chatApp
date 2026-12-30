using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pawroom
{
    internal sealed class FriendsWindow : Window
    {
        private readonly TextBox card;
        private readonly Button copy;
        private readonly Button add;
        private readonly TextBlock status;
        private readonly StackPanel contacts;
        private readonly Action<string, object> post;
        private string rendered;

        public FriendsWindow(Action<string> addFriend, Action copyCard, Action<string, object> post)
        {
            this.post = post;
            Title = "好友 · 陪陪";
            Width = 430;
            Height = Math.Min(490, SystemParameters.WorkArea.Height);
            MinWidth = 350;
            MinHeight = 280;
            Background = new SolidColorBrush(Color.FromRgb(248, 247, 239));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = Art.Sprite("melody");
            var frame = new DockPanel { Margin = new Thickness(17) };
            var header = new StackPanel();
            header.Children.Add(new TextBlock { Text = "好友", FontSize = 23, FontWeight = FontWeights.SemiBold });
            header.Children.Add(new TextBlock
            {
                Text = "交换一次名片。成为好友后，点「敲门」，等对方同意再联机。",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 5)
            });
            copy = MakeButton("复制我的名片", copyCard, "CopyFriendCard");
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            header.Children.Add(copy);
            var input = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
            card = new TextBox { Name = "FriendCardInput", MaxLength = 512, Padding = new Thickness(6), MinHeight = 30 };
            System.Windows.Automation.AutomationProperties.SetName(card, "粘贴好友名片");
            add = MakeButton("添加好友", () => addFriend(card.Text), "AddFriend");
            add.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(add, Dock.Right);
            input.Children.Add(add);
            input.Children.Add(card);
            header.Children.Add(new TextBlock { Text = "粘贴好友名片", Margin = new Thickness(0, 8, 0, 0) });
            header.Children.Add(input);
            card.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && add.IsEnabled) { e.Handled = true; addFriend(card.Text); }
            };
            status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
            header.Children.Add(status);
            DockPanel.SetDock(header, Dock.Top);
            frame.Children.Add(header);
            contacts = new StackPanel();
            frame.Children.Add(new ScrollViewer { Content = contacts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = frame;
        }

        public void ClearCard() { card.Clear(); }

        public void Render(FriendState state, string notice, bool busy, bool canKnock)
        {
            copy.IsEnabled = state != null;
            add.IsEnabled = !busy;
            card.IsReadOnly = busy;
            status.Text = notice;
            var signature = state == null ? "" : String.Join("\u0001", state.friends.Select(friend =>
                    friend.id + "\u0002" + friend.nickname + "\u0002" + friend.online + "\u0002" + friend.available)
                .Concat(state.requests.Concat(state.knocks).Select(request =>
                    request.id + "\u0002" + request.peer.nickname + "\u0002" + request.status + "\u0002" + request.incoming)));
            signature = (state != null) + "|" + busy + "|" + canKnock + "|" + signature;
            if (signature == rendered) return;
            rendered = signature;
            contacts.Children.Clear();
            if (state == null) return;
            foreach (var item in state.knocks.Where(request => request.status != "declined" || !request.incoming))
            {
                var row = Row(item.peer.nickname, item.status == "declined" ? "暂时没接门" :
                    item.incoming ? "来敲门了" : "等待对方同意");
                if (item.incoming)
                {
                    Action<bool> answer = accept => post("knock-answer", new { id = item.id, accept });
                    AddAction(row, MakeButton("同意", () => answer(true), "AcceptKnock", !busy && canKnock));
                    AddAction(row, MakeButton("拒绝", () => answer(false), "DeclineKnock", !busy));
                }
                contacts.Children.Add(row);
            }

            foreach (var item in state.requests)
            {
                var row = Row(item.peer.nickname, item.incoming ? "申请加为好友" : "等待通过好友申请");
                if (item.incoming)
                {
                    Action<bool> answer = accept => post("friend-answer", new { id = item.id, accept });
                    AddAction(row, MakeButton("通过", () => answer(true), "AcceptFriend", !busy));
                    AddAction(row, MakeButton("拒绝", () => answer(false), "DeclineFriend", !busy));
                }
                contacts.Children.Add(row);
            }

            foreach (var item in state.friends)
            {
                var row = Row(item.nickname, item.available ? "在线 · 可以敲门" : item.online ? "在线 · 暂不可敲门" : "离线");
                AddAction(row, MakeButton("敲门", () => post("knock", new { target = item.id }),
                    "Knock", !busy && canKnock && item.available && !state.knocks.Any(knock => knock.peer.id == item.id)));
                contacts.Children.Add(row);
            }
            if (contacts.Children.Count == 0)
                contacts.Children.Add(new TextBlock { Text = "还没有好友。复制你的名片发给朋友，或粘贴对方的名片。", TextWrapping = TextWrapping.Wrap });
        }

        private static Grid Row(string name, string subtitle)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new StackPanel { Margin = new Thickness(0, 3, 5, 4) };
            label.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            label.Children.Add(new TextBlock { Text = subtitle, FontSize = 11 });
            row.Children.Add(label);
            return row;
        }

        private static void AddAction(Grid row, Button button)
        {
            Grid.SetColumn(button, row.Children.Count);
            row.Children.Add(button);
        }

        private static Button MakeButton(string text, Action action, string name, bool enabled = true)
        {
            var button = new Button
            {
                Name = name, Content = text, IsEnabled = enabled, MinHeight = 29,
                Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            button.Click += delegate { action(); };
            return button;
        }
    }
}
