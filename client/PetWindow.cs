using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Pawroom
{
    internal static class Art
    {
        private static readonly Dictionary<string, BitmapImage> Images = new Dictionary<string, BitmapImage>();

        public static string Name(string color)
        {
            switch (color)
            {
                case "klee": return "可莉";
                case "melody": return "美乐蒂";
                case "niuniu": return "妞妞";
                default: return null;
            }
        }

        public static BitmapImage Sprite(string color, string action = "idle")
        {
            var key = color + "-" + action;
            BitmapImage image;
            if (Images.TryGetValue(key, out image)) return image;
            using (var stream = typeof(Art).Assembly.GetManifestResourceStream(key + ".png"))
            {
                image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
            }
            Images.Add(key, image);
            return image;
        }
    }

    internal sealed class PetWindow : Window
    {
        public const int SpriteSize = 136;
        public const int DefaultScale = 100;
        public const int MinScale = 50;
        public const int MaxScale = 200;
        private const int ScaleStep = 25;
        private readonly Image sprite;
        private readonly Border bubble;
        private readonly TextBlock bubbleText;
        private readonly PetChatBubble chatBubble;
        private readonly TranslateTransform bounce = new TranslateTransform();
        private readonly DispatcherTimer settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1850) };
        private readonly DispatcherTimer idle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(115) };
        private int idleFrame;
        private string color;
        private Drawing.Point pressedAt;
        private Drawing.Point windowAt;
        private bool dragging;
        private bool separateDrag;
        private IntPtr handle;
        private readonly MenuItem separateItem;
        private readonly MenuItem sizeMenu, growItem, shrinkItem, resetSizeItem;
        public int ScalePercent { get; private set; }

        public event Action<PetWindow, Drawing.Point, bool> DragMoved;
        public event Action<PetWindow, bool> DragFinished;
        public event Action<PetWindow> SeparateRequested;
        public event Action<PetWindow, int> ScaleRequested;

        public PetWindow(string color, string title, Action pet, Action openPanel, Action hidePets, int scale = DefaultScale)
        {
            this.color = color;
            Title = title;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Cursor = Cursors.Hand;

            var layout = new Grid();
            sprite = new Image { Source = Art.Sprite(color), RenderTransform = bounce };
            layout.Children.Add(sprite);
            bubbleText = new TextBlock
            {
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"), FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(47, 77, 58)), FontWeight = FontWeights.SemiBold
            };
            bubble = new Border
            {
                Child = bubbleText, Background = new SolidColorBrush(Color.FromRgb(245, 249, 232)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(164, 184, 151)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 3, 7, 3),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            layout.Children.Add(bubble);
            chatBubble = new PetChatBubble(layout);
            layout.Children.Add(chatBubble);
            Content = layout;

            SourceInitialized += delegate
            {
                handle = new WindowInteropHelper(this).Handle;
                const int extendedStyle = -20;
                const int noActivate = 0x08000000;
                SetWindowLong(handle, extendedStyle, GetWindowLong(handle, extendedStyle) | noActivate);
            };
            sprite.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                RectNative rect;
                if (!GetCursorPos(out pressedAt) || !GetWindowRect(handle, out rect)) return;
                windowAt = new Drawing.Point(rect.Left, rect.Top);
                dragging = false;
                CaptureMouse();
                e.Handled = true;
            };
            PreviewMouseMove += delegate
            {
                Drawing.Point position;
                if (!IsMouseCaptured || !GetCursorPos(out position)) return;
                int x = position.X - pressedAt.X;
                int y = position.Y - pressedAt.Y;
                if (!dragging && (Math.Abs(x) > 4 || Math.Abs(y) > 4))
                {
                    dragging = true;
                    separateDrag = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                }
                if (dragging && DragMoved != null)
                    DragMoved(this, new Drawing.Point(windowAt.X + x, windowAt.Y + y), separateDrag);
            };
            PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!IsMouseCaptured) return;
                ReleaseMouseCapture();
                if (dragging)
                {
                    if (DragFinished != null) DragFinished(this, !separateDrag);
                }
                else pet();
                e.Handled = true;
            };
            settle.Tick += delegate
            {
                settle.Stop();
                bubble.Visibility = Visibility.Collapsed;
                sprite.Source = Art.Sprite(this.color);
                if (IsVisible) idle.Start();
            };
            idle.Tick += delegate
            {
                idleFrame = (idleFrame + 1) % 32;
                sprite.Source = Art.Sprite(this.color, idleFrame == 26 ? "blink" : "idle");
                bounce.Y = -1.8 * (1 - Math.Cos(idleFrame * Math.PI / 16));
            };
            IsVisibleChanged += delegate
            {
                if (IsVisible && !settle.IsEnabled) idle.Start();
                else idle.Stop();
                if (!IsVisible) DismissChatBubble();
            };
            LocationChanged += delegate { chatBubble.FollowPet(); };
            SizeChanged += delegate { chatBubble.FollowPet(); };
            Closed += delegate { settle.Stop(); idle.Stop(); DismissChatBubble(); };
            layout.ContextMenu = new ContextMenu();
            AddMenuItem(layout.ContextMenu, "打开陪陪", openPanel);
            sizeMenu = new MenuItem();
            layout.ContextMenu.Items.Add(sizeMenu);
            growItem = AddMenuItem(sizeMenu, "放大", () => RequestScale(ScalePercent + ScaleStep));
            shrinkItem = AddMenuItem(sizeMenu, "缩小", () => RequestScale(ScalePercent - ScaleStep));
            resetSizeItem = AddMenuItem(sizeMenu, "恢复默认大小", () => RequestScale(DefaultScale));
            SetScale(scale);
            separateItem = AddMenuItem(layout.ContextMenu, "分开摆放", () =>
            {
                if (SeparateRequested != null) SeparateRequested(this);
            });
            ShowSeparateAction(false);
            AddMenuItem(layout.ContextMenu, "隐藏桌宠", hidePets);
        }

        private static MenuItem AddMenuItem(ItemsControl menu, string title, Action action)
        {
            var item = new MenuItem { Header = title };
            item.Click += delegate { action(); };
            menu.Items.Add(item);
            return item;
        }

        public static int NormalizeScale(int value)
        {
            return Math.Max(MinScale, Math.Min(MaxScale, value));
        }

        private void RequestScale(int scale)
        {
            if (ScaleRequested != null) ScaleRequested(this, scale);
        }

        public void SetScale(int scale)
        {
            ScalePercent = NormalizeScale(scale);
            Width = Height = SpriteSize * ScalePercent / 100.0;
            sizeMenu.Header = "大小 · " + ScalePercent + "%";
            growItem.IsEnabled = ScalePercent < MaxScale;
            shrinkItem.IsEnabled = ScalePercent > MinScale;
            resetSizeItem.IsEnabled = ScalePercent != DefaultScale;
        }

        public void SetColor(string value)
        {
            if (color == value) return;
            color = value;
            sprite.Source = Art.Sprite(color);
        }

        public void ShowChatBubble(string text)
        {
            if (IsVisible) chatBubble.ShowMessage(text);
        }

        public void DismissChatBubble()
        {
            chatBubble.Dismiss();
        }

        public void Play(string kind)
        {
            switch (kind)
            {
                case "wave": bubbleText.Text = "你好呀！"; break;
                case "pet": bubbleText.Text = "好开心 ♥"; break;
                case "feed": bubbleText.Text = "啊呜！"; break;
                default: return;
            }
            idle.Stop();
            bounce.Y = 0;
            sprite.Source = Art.Sprite(color, kind);
            bubble.Visibility = Visibility.Visible;
            var hop = new DoubleAnimationUsingKeyFrames();
            hop.FillBehavior = FillBehavior.Stop;
            hop.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            hop.KeyFrames.Add(new EasingDoubleKeyFrame(kind == "wave" ? -8 : -4,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            hop.KeyFrames.Add(new EasingDoubleKeyFrame(0,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(350)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            bounce.BeginAnimation(TranslateTransform.YProperty, hop);
            settle.Stop();
            settle.Start();
        }

        public void ShowSeparateAction(bool available)
        {
            separateItem.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        }

        public Drawing.Rectangle DesktopBounds
        {
            get
            {
                RectNative rect;
                return GetWindowRect(handle, out rect)
                    ? Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom) : Drawing.Rectangle.Empty;
            }
        }

        public void MoveTo(Drawing.Point position)
        {
            SetWindowPos(handle, IntPtr.Zero, position.X, position.Y, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RectNative { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Drawing.Point point);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RectNative rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern int SetWindowLong(IntPtr window, int index, int value);
    }
}
