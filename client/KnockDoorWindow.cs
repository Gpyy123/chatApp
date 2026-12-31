using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Pawroom
{
    internal sealed class KnockDoorWindow : Window
    {
        private readonly Border layout;
        private readonly Action<bool> answer;
        private readonly PetWindow pet;

        public string KnockId { get; private set; }

        public KnockDoorWindow(PetWindow pet, Action<bool> answer)
        {
            this.pet = pet;
            this.answer = answer;
            Title = "好友来敲门了 · 陪陪";
            Width = 212;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            using (var stream = GetType().Assembly.GetManifestResourceStream("KnockDoor.xaml"))
                layout = (Border)XamlReader.Load(stream);
            Content = layout;
            Element<Button>("OpenDoor").Click += delegate { this.answer(true); };
            Element<Button>("DeclineDoor").Click += delegate { this.answer(false); };
            SizeChanged += delegate { if (IsVisible) Position(); };
        }

        public void Update(FriendRequest knock, bool busy, bool canOpen, string error)
        {
            KnockId = knock.id;
            var label = Element<TextBlock>("VisitorLabel");
            label.Text = (String.IsNullOrWhiteSpace(knock.peer.nickname) ? "好友" : knock.peer.nickname) + " 来敲门了";
            label.ToolTip = label.Text;
            var image = Element<Image>("PeekingPet");
            image.Source = Art.Name(knock.callerColor) != null ? Art.Sprite(knock.callerColor) : null;
            Canvas.SetTop(image, knock.callerColor == "klee" ? -10 : knock.callerColor == "niuniu" ? 13 : 3);
            Element<Button>("OpenDoor").IsEnabled = !busy && canOpen;
            Element<Button>("DeclineDoor").IsEnabled = !busy;
            Element<TextBlock>("OpenLabel").Text = busy ? "稍等一下…" : "开门";
            var notice = Element<TextBlock>("DoorMessage");
            notice.Text = error;
            notice.Visibility = String.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;
            if (IsVisible) return;
            Opacity = 0;
            Show();
            Position();
            Opacity = 1;
        }

        private T Element<T>(string name) where T : FrameworkElement { return (T)layout.FindName(name); }

        private void Position()
        {
            var handle = new WindowInteropHelper(this).Handle;
            Rect rect;
            if (!GetWindowRect(handle, out rect)) return;
            var nearby = pet.IsVisible ? pet.DesktopBounds : Drawing.Rectangle.Empty;
            var screen = nearby.IsEmpty ? Forms.Screen.FromPoint(Forms.Cursor.Position) : Forms.Screen.FromRectangle(nearby);
            var work = screen.WorkingArea;
            uint moveOnly = 0x0001 | 0x0004 | 0x0010;
            if (Forms.Screen.FromHandle(handle).DeviceName != screen.DeviceName)
            {
                SetWindowPos(handle, IntPtr.Zero, work.Left + 8, work.Top + 8, 0, 0, moveOnly);
                if (!GetWindowRect(handle, out rect)) return;
            }
            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            int y = nearby.IsEmpty ? work.Bottom - height - 24 : nearby.Bottom - height;
            int x = nearby.IsEmpty ? work.Right - width - 24 : nearby.Left - width - 10;
            if (!nearby.IsEmpty && x < work.Left + 8)
            {
                if (nearby.Right + 10 + width <= work.Right - 8) x = nearby.Right + 10;
                else { x = nearby.Left; y = nearby.Top - height - 10; }
            }
            x = Math.Max(work.Left + 8, Math.Min(x, work.Right - width - 8));
            y = Math.Max(work.Top + 8, Math.Min(y, work.Bottom - height - 8));
            SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, moveOnly);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
