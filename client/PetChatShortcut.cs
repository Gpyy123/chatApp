using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pawroom
{
    internal sealed class PetChatShortcut : Popup
    {
        public const int BottomSpace = 38;
        private readonly Button button;
        private double offset;

        public PetChatShortcut(Grid anchor, Action openChat)
        {
            PlacementTarget = anchor;
            Placement = PlacementMode.Custom;
            AllowsTransparency = true;
            CustomPopupPlacementCallback = (size, pet, _) => new[]
            {
                new CustomPopupPlacement(new Point((pet.Width - size.Width) / 2 + offset, pet.Height + 1),
                    PopupPrimaryAxis.Horizontal)
            };
            button = new Button
            {
                Name = "DesktopChatButton", Cursor = Cursors.Hand, Focusable = false,
                Width = 48, Height = 30,
                FontFamily = new FontFamily("Segoe UI"), FontSize = 11,
                FontWeight = FontWeights.SemiBold, Foreground = Brush(45, 78, 58), Template = CreateTemplate()
            };
            button.Click += delegate { openChat(); };
            Child = button;
            SetUnread(false, 0);
            anchor.Children.Add(this);
        }

        public void SetUnread(bool inRoom, int unread)
        {
            string label = inRoom ? "聊天" : "聊天记录";
            button.Content = unread == 0 ? null : unread > 99 ? "99+" : unread.ToString();
            button.ToolTip = unread > 0 ? "查看并回复 · " + unread + " 条未读" : "打开" + label;
            AutomationProperties.SetName(button, (string)button.ToolTip);
        }

        public void UpdatePosition(bool visible, double centerOffset)
        {
            offset = centerOffset;
            if (visible && IsOpen) HorizontalOffset = HorizontalOffset == 0 ? 0.01 : 0;
            else if (visible != IsOpen) IsOpen = visible;
        }

        private static ControlTemplate CreateTemplate()
        {
            var root = new FrameworkElementFactory(typeof(Grid));
            var cloud = new FrameworkElementFactory(typeof(Path), "Cloud");
            cloud.SetValue(Path.DataProperty, Geometry.Parse("M 13,26 C 3,26 2,13 11,11 C 13,4 21,2 27,7 C 33,3 41,8 41,14 C 48,17 45,26 39,26 Z"));
            cloud.SetValue(Shape.FillProperty, Brush(247, 250, 234));
            cloud.SetValue(Shape.StrokeProperty, Brush(137, 164, 127));
            cloud.SetValue(Shape.StrokeThicknessProperty, 1.25);
            root.AppendChild(cloud);
            var text = new FrameworkElementFactory(typeof(ContentPresenter));
            text.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(MarginProperty, new Thickness(0, 3, 0, 0));
            root.AppendChild(text);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = root };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Shape.FillProperty, Brush(226, 241, 211), "Cloud"));
            template.Triggers.Add(hover);
            var press = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            press.Setters.Add(new Setter(Shape.FillProperty, Brush(209, 233, 190), "Cloud"));
            template.Triggers.Add(press);
            return template;
        }

        private static SolidColorBrush Brush(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }
    }
}
