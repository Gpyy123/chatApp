using System;
using System.Windows.Controls;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Pawroom
{
    internal sealed class PetPlacement
    {
        private readonly PetWindow local;
        private readonly PetChatShortcut shortcut;
        private PetWindow remote;
        private bool paired;
        public event Action<PetWindow, int> ScaleChanged;

        public PetPlacement(PetWindow local, Action openChat)
        {
            this.local = local;
            shortcut = new PetChatShortcut((Grid)local.Content, openChat);
            Listen(local);
        }

        public void SetCompanion(PetWindow pet)
        {
            if (remote != null)
            {
                SetPaired(false);
                remote.DragMoved -= MovePet;
                remote.DragFinished -= FinishDrag;
                remote.SeparateRequested -= Separate;
                remote.ScaleRequested -= Resize;
                remote.LocationChanged -= OnLocationChanged;
                remote.SizeChanged -= OnSizeChanged;
                remote.IsVisibleChanged -= OnVisibilityChanged;
            }
            remote = pet;
            if (remote != null) Listen(remote);
            UpdateShortcut();
        }

        private void Listen(PetWindow pet)
        {
            pet.DragMoved += MovePet;
            pet.DragFinished += FinishDrag;
            pet.SeparateRequested += Separate;
            pet.ScaleRequested += Resize;
            pet.LocationChanged += OnLocationChanged;
            pet.SizeChanged += OnSizeChanged;
            pet.IsVisibleChanged += OnVisibilityChanged;
        }

        private void OnLocationChanged(object sender, EventArgs args) { UpdateShortcut(); }
        private void OnSizeChanged(object sender, System.Windows.SizeChangedEventArgs args) { UpdateShortcut(); }
        private void OnVisibilityChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs args) { UpdateShortcut(); }

        public void SetUnread(bool inRoom, int unread) { shortcut.SetUnread(inRoom, unread); }

        public void Reset(Drawing.Rectangle work)
        {
            var bounds = local.DesktopBounds;
            if (bounds.IsEmpty) return;
            var position = Clamp(new Drawing.Point(work.Right - bounds.Width - 10, work.Bottom),
                bounds.Size, work, BottomSpace(local, bounds), false);
            local.MoveTo(position);
            if (remote != null && !remote.DesktopBounds.IsEmpty) PlaceCompanion(work);
        }

        public void PlaceCompanion()
        {
            PlaceCompanion(Forms.Screen.FromRectangle(local.DesktopBounds).WorkingArea);
        }

        private void PlaceCompanion(Drawing.Rectangle work)
        {
            var own = local.DesktopBounds;
            var friend = remote.DesktopBounds;
            if (own.IsEmpty || friend.IsEmpty) return;
            SetPaired(true);
            PlacePair(remote, local, new Drawing.Point(own.X - PairStride(friend, own), own.Bottom), work, false);
        }

        public void MovePet(PetWindow pet, Drawing.Point position, bool separate)
        {
            if (separate && paired) SetPaired(false);
            var other = Other(pet);
            if (paired && other != null)
            {
                var current = pet.DesktopBounds;
                var neighbor = other.DesktopBounds;
                other.MoveTo(new Drawing.Point(neighbor.X + position.X - current.X, neighbor.Y + position.Y - current.Y));
            }
            pet.MoveTo(position);
        }

        public void FinishDrag(PetWindow pet, bool allowPair)
        {
            var bounds = pet.DesktopBounds;
            var other = Other(pet);
            if (other != null && other.IsVisible)
            {
                var neighbor = other.DesktopBounds;
                if (paired || (allowPair && Near(bounds, neighbor)))
                {
                    var work = Forms.Screen.FromRectangle(paired ? Drawing.Rectangle.Union(bounds, neighbor) : neighbor).WorkingArea;
                    bool petIsLeft = CenterX(bounds) <= CenterX(neighbor);
                    var left = petIsLeft ? pet : other;
                    var right = petIsLeft ? other : pet;
                    int x = paired ? left.DesktopBounds.X :
                        petIsLeft ? neighbor.X - PairStride(bounds, neighbor) : neighbor.X;
                    int bottom = paired ? Math.Max(bounds.Bottom, neighbor.Bottom) : neighbor.Bottom;
                    SetPaired(true);
                    PlacePair(left, right, new Drawing.Point(x, bottom), work, true);
                    return;
                }
            }
            var screen = Forms.Screen.FromRectangle(bounds).WorkingArea;
            pet.MoveTo(Clamp(bounds.Location, bounds.Size, screen, BottomSpace(pet, bounds), true));
        }

        public void Resize(PetWindow pet, int scale)
        {
            scale = PetWindow.NormalizeScale(scale);
            if (pet.ScalePercent == scale) return;
            var before = pet.DesktopBounds;
            var other = Other(pet);
            bool together = paired && other != null && !other.DesktopBounds.IsEmpty;
            var group = together ? Drawing.Rectangle.Union(before, other.DesktopBounds) : before;
            bool petOnLeft = together && CenterX(before) <= CenterX(other.DesktopBounds);
            pet.SetScale(scale);
            if (!before.IsEmpty)
            {
                var after = pet.DesktopBounds;
                var work = Forms.Screen.FromRectangle(group).WorkingArea;
                if (together)
                {
                    var left = petOnLeft ? pet : other;
                    var right = petOnLeft ? other : pet;
                    int width = PairSize(left.DesktopBounds, right.DesktopBounds).Width;
                    PlacePair(left, right, new Drawing.Point((int)Math.Round(CenterX(group) - width / 2.0), group.Bottom), work, false);
                }
                else
                {
                    var origin = new Drawing.Point((int)Math.Round(CenterX(before) - after.Width / 2.0), before.Bottom - after.Height);
                    pet.MoveTo(Clamp(origin, after.Size, work, BottomSpace(pet, after), false));
                    UpdateShortcut();
                }
            }
            if (ScaleChanged != null) ScaleChanged(pet, scale);
        }

        public void Separate(PetWindow pet)
        {
            if (!paired) return;
            var bounds = pet.DesktopBounds;
            var neighbor = Other(pet).DesktopBounds;
            var work = Forms.Screen.FromRectangle(neighbor).WorkingArea;
            int margin = BottomSpace(pet, bounds);
            var positions = new[]
            {
                new Drawing.Point(bounds.X, neighbor.Top - bounds.Height - 12),
                new Drawing.Point(bounds.X, neighbor.Bottom + 12),
                new Drawing.Point(neighbor.Left - bounds.Width - 28, bounds.Y),
                new Drawing.Point(neighbor.Right + 28, bounds.Y)
            };
            SetPaired(false);
            foreach (var position in positions)
            {
                var target = Clamp(position, bounds.Size, work, margin, false);
                if (new Drawing.Rectangle(target, bounds.Size).IntersectsWith(neighbor)) continue;
                pet.MoveTo(target);
                break;
            }
        }

        private void PlacePair(PetWindow left, PetWindow right, Drawing.Point baseline, Drawing.Rectangle work, bool snap)
        {
            var leftBounds = left.DesktopBounds;
            var rightBounds = right.DesktopBounds;
            var size = PairSize(leftBounds, rightBounds);
            var position = Clamp(new Drawing.Point(baseline.X, baseline.Y - size.Height), size, work,
                Math.Max(BottomSpace(left, leftBounds), BottomSpace(right, rightBounds)), snap);
            int bottom = position.Y + size.Height;
            left.MoveTo(new Drawing.Point(position.X, bottom - leftBounds.Height));
            right.MoveTo(new Drawing.Point(position.X + PairStride(leftBounds, rightBounds), bottom - rightBounds.Height));
            UpdateShortcut();
        }

        private void SetPaired(bool value)
        {
            paired = value;
            local.ShowSeparateAction(value);
            if (remote != null) remote.ShowSeparateAction(value);
            UpdateShortcut();
        }

        private void UpdateShortcut()
        {
            var bounds = local.DesktopBounds;
            double offset = 0;
            if (paired && remote.IsVisible && bounds.Width > 0)
            {
                var together = Drawing.Rectangle.Union(bounds, remote.DesktopBounds);
                offset = (CenterX(together) - CenterX(bounds)) * local.ActualWidth / bounds.Width;
            }
            shortcut.UpdatePosition(local.IsVisible && !bounds.IsEmpty, offset);
        }

        private PetWindow Other(PetWindow pet) { return pet == local ? remote : local; }
        private static double CenterX(Drawing.Rectangle bounds) { return bounds.X + bounds.Width / 2.0; }
        private static int PairStride(Drawing.Rectangle left, Drawing.Rectangle right)
        {
            return left.Width - (int)Math.Round(Math.Min(left.Width, right.Width) * 0.18);
        }
        private static Drawing.Size PairSize(Drawing.Rectangle left, Drawing.Rectangle right)
        {
            return new Drawing.Size(PairStride(left, right) + right.Width, Math.Max(left.Height, right.Height));
        }
        private static int BottomSpace(PetWindow pet, Drawing.Rectangle bounds)
        {
            return (int)Math.Ceiling((double)PetChatShortcut.BottomSpace * bounds.Height * 100 /
                (PetWindow.SpriteSize * pet.ScalePercent));
        }

        private static bool Near(Drawing.Rectangle a, Drawing.Rectangle b)
        {
            return Forms.Screen.FromRectangle(a).DeviceName == Forms.Screen.FromRectangle(b).DeviceName &&
                Math.Abs(CenterX(a) - CenterX(b)) <= Math.Max(a.Width, b.Width) * 1.12 &&
                Math.Abs(a.Bottom - b.Bottom) <= Math.Min(a.Height, b.Height) * 0.46;
        }

        private static Drawing.Point Clamp(Drawing.Point point, Drawing.Size size, Drawing.Rectangle work, int bottom, bool snap)
        {
            return new Drawing.Point(
                ClampAxis(point.X, work.Left, work.Right - size.Width, snap),
                ClampAxis(point.Y, work.Top, work.Bottom - size.Height - bottom, snap));
        }

        private static int ClampAxis(int value, int min, int max, bool snap)
        {
            max = Math.Max(min, max);
            if (snap && value < min + 25) return min;
            if (snap && value > max - 25) return max;
            return Math.Max(min, Math.Min(max, value));
        }
    }
}
