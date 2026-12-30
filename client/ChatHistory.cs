using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Pawroom
{
    internal sealed class ChatMessage
    {
        public string id { get; set; }
        public string from { get; set; }
        public string to { get; set; }
        public string text { get; set; }
        public string nickname { get; set; }
        public string sentAt { get; set; }
        public int revision { get; set; }

        public bool IsFor(string member)
        {
            return !String.IsNullOrEmpty(id) && !String.IsNullOrEmpty(from) && !String.IsNullOrWhiteSpace(text) &&
                revision > 0 && (from == member || to == member);
        }
    }

    internal sealed class SavedMessage
    {
        public ChatMessage Message { get; set; }
        public bool Mine { get; set; }

        [ScriptIgnore]
        public string Text { get { return Message.text; } }

        [ScriptIgnore]
        public string Caption
        {
            get { return (String.IsNullOrWhiteSpace(Message.nickname) ? (Mine ? "我" : "同桌") : Message.nickname) +
                "  " + LocalTime.ToString("HH:mm"); }
        }

        [ScriptIgnore]
        public DateTime LocalTime
        {
            get
            {
                DateTimeOffset time;
                return DateTimeOffset.TryParse(Message.sentAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out time)
                    ? time.LocalDateTime : DateTime.MinValue;
            }
        }
    }

    internal sealed class Conversation
    {
        private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        internal readonly List<SavedMessage> Pending = new List<SavedMessage>();
        public readonly ObservableCollection<SavedMessage> Messages = new ObservableCollection<SavedMessage>();
        public string FileName { get; private set; }
        public string Code { get { return FileName.Substring(0, 6); } }
        public DateTime LastTime { get { return Messages.Count == 0 ? DateTime.Now : Messages[Messages.Count - 1].LocalTime; } }
        public string Label { get { return LastTime.ToString("yyyy-MM-dd HH:mm") + "  ·  " + Code; } }

        public Conversation(string fileName)
        {
            FileName = fileName;
        }

        public bool Add(SavedMessage saved)
        {
            var message = saved.Message;
            if (!seen.Add(message.from + "/" + message.id)) return false;
            int index = Messages.Count;
            while (index > 0 && Messages[index - 1].Message.revision > message.revision) index--;
            Messages.Insert(index, saved);
            return true;
        }
    }

    internal sealed class ChatHistory
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private readonly string directory;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly Dictionary<string, Conversation> conversations = new Dictionary<string, Conversation>();
        public bool ReadFailed { get; private set; }
        public bool HasPending { get { return conversations.Values.Any(item => item.Pending.Count != 0); } }

        public ChatHistory(string directory = null)
        {
            this.directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Pawroom", "ChatHistory");
        }

        public Conversation Start(string code)
        {
            return new Conversation(code + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
        }

        public int Record(Conversation conversation, string self, IEnumerable<ChatMessage> messages)
        {
            int received = 0;
            foreach (var message in messages)
            {
                if (message == null || !message.IsFor(self)) continue;
                var saved = new SavedMessage { Message = message, Mine = message.from == self };
                if (!conversation.Add(saved)) continue;
                conversation.Pending.Add(saved);
                if (!saved.Mine) received++;
            }
            if (conversation.Messages.Count > 0)
                conversations[conversation.FileName] = conversation;
            Flush(conversation);
            return received;
        }

        public void FlushPending()
        {
            foreach (var conversation in conversations.Values) Flush(conversation);
        }

        private void Flush(Conversation conversation)
        {
            if (conversation.Pending.Count == 0) return;
            try
            {
                Directory.CreateDirectory(directory);
                var lines = conversation.Pending.Select(saved => json.Serialize(saved));
                // A leading separator also isolates any partially written line after interruption.
                var bytes = Utf8.GetBytes("\n" + String.Join("\n", lines) + "\n");
                using (var file = new FileStream(Path.Combine(directory, conversation.FileName),
                    FileMode.Append, FileAccess.Write, FileShare.Read))
                {
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
                conversation.Pending.Clear();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public IEnumerable<Conversation> Load()
        {
            ReadFailed = false;
            try
            {
                if (Directory.Exists(directory))
                    foreach (string path in Directory.EnumerateFiles(directory, "??????-*.jsonl")) LoadFile(path);
            }
            catch (IOException) { ReadFailed = true; }
            catch (UnauthorizedAccessException) { ReadFailed = true; }
            return conversations.Values.OrderByDescending(conversation => conversation.LastTime).ToArray();
        }

        private void LoadFile(string path)
        {
            string name = Path.GetFileName(path);
            if (name.Length != 45 || name[6] != '-' || conversations.ContainsKey(name)) return;
            var conversation = new Conversation(name);
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(file, Utf8))
                    while (!reader.EndOfStream) LoadLine(conversation, reader.ReadLine());
                if (conversation.Messages.Count > 0) conversations.Add(name, conversation);
            }
            catch (IOException) { ReadFailed = true; }
            catch (UnauthorizedAccessException) { ReadFailed = true; }
        }

        private void LoadLine(Conversation conversation, string line)
        {
            if (String.IsNullOrWhiteSpace(line)) return;
            try
            {
                var saved = json.Deserialize<SavedMessage>(line);
                if (saved != null && saved.Message != null && saved.Message.IsFor(saved.Message.from))
                    conversation.Add(saved);
            }
            catch (ArgumentException) { ReadFailed = true; }
            catch (InvalidOperationException) { ReadFailed = true; }
        }
    }
}
