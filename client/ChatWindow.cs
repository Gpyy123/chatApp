using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Threading.Tasks;

namespace Pawroom
{
    internal sealed class ChatWindow : Window
    {
        private readonly Grid layout;
        private readonly Func<Conversation, string, Task<string>> send;
        private Conversation live;
        private bool canSend;
        private bool sending;
        private bool loadingChoices;
        private string liveStatus;
        private Conversation draftFor;

        public Conversation Current
        {
            get
            {
                var choice = Element<ComboBox>("Rooms").SelectedItem as RoomChoice;
                return choice == null ? null : choice.Conversation;
            }
        }

        public event Action ConversationViewed;

        public ChatWindow(Func<Conversation, string, Task<string>> send)
        {
            this.send = send;
            Title = "好友聊天 · 陪陪";
            Width = 448;
            Height = Math.Min(540, SystemParameters.WorkArea.Height);
            MinWidth = 340;
            MinHeight = 300;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = Art.Sprite("klee");
            using (var stream = GetType().Assembly.GetManifestResourceStream("Chat.xaml"))
                layout = (Grid)XamlReader.Load(stream);
            Content = layout;
            Element<Image>("CatIcon").Source = Art.Sprite("klee");
            Element<Image>("EmptyCat").Source = Art.Sprite("melody");
            Element<ComboBox>("Rooms").SelectionChanged += delegate { if (!loadingChoices) SelectConversation(); };
            Element<TextBox>("Draft").TextChanged += delegate { RefreshComposer(); };
            Element<TextBox>("Draft").PreviewKeyDown += async delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
                e.Handled = true;
                await SendDraft();
            };
            Element<Button>("Send").Click += async delegate { await SendDraft(); };
            Activated += delegate { NotifyViewed(); };
        }

        private T Element<T>(string name) where T : FrameworkElement
        {
            return (T)layout.FindName(name);
        }

        public void SetConversations(Conversation active, IEnumerable<Conversation> history, bool selectLive)
        {
            var previous = Current;
            live = active;
            var choices = new List<RoomChoice>();
            if (active != null) choices.Add(new RoomChoice { Conversation = active, Label = "当前房间  ·  " + active.Code });
            choices.AddRange(history.Where(item => item != active)
                .Select(item => new RoomChoice { Conversation = item, Label = item.Label }));
            var picker = Element<ComboBox>("Rooms");
            loadingChoices = true;
            try
            {
                picker.ItemsSource = choices;
                picker.IsEnabled = choices.Count > 0;
                picker.Visibility = choices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                picker.SelectedItem = choices.FirstOrDefault(item => item.Conversation == (selectLive ? active : previous))
                    ?? choices.FirstOrDefault();
            }
            finally { loadingChoices = false; }
            SelectConversation();
        }

        public void SetState(bool available, string status, bool historyError)
        {
            canSend = available;
            liveStatus = status;
            Element<TextBlock>("StorageNotice").Visibility = historyError ? Visibility.Visible : Visibility.Collapsed;
            RefreshComposer();
        }

        public void FocusDraft()
        {
            var draft = Element<TextBox>("Draft");
            if (draft.IsEnabled) draft.Focus();
        }

        public void UpdateMessages(Conversation conversation)
        {
            if (Current != conversation) return;
            Element<StackPanel>("Empty").Visibility = conversation.Messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (!IsVisible || Current != conversation || conversation.Messages.Count == 0) return;
                Element<ListBox>("Transcript").ScrollIntoView(conversation.Messages[conversation.Messages.Count - 1]);
            }));
            NotifyViewed();
        }

        private void SelectConversation()
        {
            var selected = Current;
            Element<ListBox>("Transcript").ItemsSource = selected == null ? null : selected.Messages;
            if (selected == live && selected != draftFor)
            {
                Element<TextBox>("Draft").Clear();
                ShowSendError(null);
                draftFor = selected;
            }
            Element<TextBlock>("EmptyText").Text = selected == null ? "还没有聊天记录" : "还没有消息";
            if (selected != null) UpdateMessages(selected);
            else Element<StackPanel>("Empty").Visibility = Visibility.Visible;
            RefreshComposer();
        }

        private void NotifyViewed()
        {
            if (IsActive && Current != null && ConversationViewed != null) ConversationViewed();
        }

        private void RefreshComposer()
        {
            var selected = Current;
            bool currentRoom = live != null && selected == live;
            Element<TextBlock>("Status").Text = currentRoom ? liveStatus :
                selected != null ? "房间 " + selected.Code + "  ·  本机记录" : "加入双人房后就可以和好友聊天。";
            var draft = Element<TextBox>("Draft");
            Element<Grid>("Composer").Visibility = currentRoom ? Visibility.Visible : Visibility.Collapsed;
            draft.IsEnabled = currentRoom && canSend && !sending;
            Element<Button>("Send").IsEnabled = draft.IsEnabled && !String.IsNullOrWhiteSpace(draft.Text);
            Element<TextBlock>("Hint").Visibility = draft.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!currentRoom) ShowSendError(null);
        }

        private async Task SendDraft()
        {
            if (!Element<Button>("Send").IsEnabled) return;
            var draft = Element<TextBox>("Draft");
            var conversation = Current;
            var text = draft.Text.Trim();
            sending = true;
            ShowSendError(null);
            RefreshComposer();
            try
            {
                string error = await send(conversation, text);
                if (conversation != live) return;
                if (error == null) draft.Clear();
                else if (Current == conversation) ShowSendError(error);
            }
            finally
            {
                sending = false;
                RefreshComposer();
                if (IsActive && Current == conversation && draft.IsEnabled) draft.Focus();
            }
        }

        private void ShowSendError(string message)
        {
            var error = Element<TextBlock>("SendError");
            error.Text = message;
            error.Visibility = String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private sealed class RoomChoice
        {
            public Conversation Conversation { get; set; }
            public string Label { get; set; }
        }
    }
}
