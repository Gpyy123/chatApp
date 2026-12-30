using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pawroom
{
    internal sealed class PetChatBubble : Popup
    {
        private readonly TextBlock message;
        private readonly DispatcherTimer expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };

        public PetChatBubble(FrameworkElement anchor)
        {
            PlacementTarget = anchor;
            Placement = PlacementMode.Custom;
            AllowsTransparency = true;
            Focusable = false;
            IsHitTestVisible = false;
            CustomPopupPlacementCallback = Place;
            message = new TextBlock
            {
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(47, 68, 55)),
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                LineHeight = 20, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 80
            };
            Child = new Border
            {
                Child = message, MaxWidth = 236, Padding = new Thickness(11, 6, 11, 6),
                CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb(255, 253, 242)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(151, 172, 139))
            };
            Opened += delegate
            {
                // Let clicks pass through the popup's separate native window.
                var source = PresentationSource.FromVisual(Child) as HwndSource;
                if (source != null)
                {
                    const int extendedStyle = -20, transparent = 0x20, noActivate = 0x08000000;
                    SetWindowLong(source.Handle, extendedStyle,
                        GetWindowLong(source.Handle, extendedStyle) | transparent | noActivate);
                }
            };
            expiry.Tick += delegate { Dismiss(); };
        }

        public void ShowMessage(string text)
        {
            message.Text = text;
            if (IsOpen) FollowPet();
            else IsOpen = true;
            expiry.Stop();
            expiry.Start();
        }

        public void Dismiss()
        {
            expiry.Stop();
            IsOpen = false;
            message.Text = String.Empty;
        }

        public void FollowPet()
        {
            // WPF does not move an open popup when its placement window moves.
            if (IsOpen) HorizontalOffset = HorizontalOffset == 0 ? 0.01 : 0;
        }

        private static CustomPopupPlacement[] Place(Size bubble, Size pet, Point offset)
        {
            double x = (pet.Width - bubble.Width) / 2;
            return new[]
            {
                new CustomPopupPlacement(new Point(x, -bubble.Height - 4), PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(x, pet.Height + PetChatShortcut.BottomSpace + 4), PopupPrimaryAxis.Horizontal)
            };
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern int SetWindowLong(IntPtr window, int index, int value);
    }
}
