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
                remote.LocationChanged -= OnLocationChanged;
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
            pet.LocationChanged += OnLocationChanged;
            pet.IsVisibleChanged += OnVisibilityChanged;
        }

        private void OnLocationChanged(object sender, EventArgs args) { UpdateShortcut(); }
        private void OnVisibilityChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs args) { UpdateShortcut(); }

        public void SetUnread(bool inRoom, int unread) { shortcut.SetUnread(inRoom, unread); }

        public void Reset(Drawing.Rectangle work)
        {
            var bounds = local.DesktopBounds;
            if (bounds.IsEmpty) return;
            var position = Clamp(new Drawing.Point(work.Right - bounds.Width - 10, work.Bottom),
                bounds.Size, work, BottomSpace(bounds), false);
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
            PlacePair(remote, local, new Drawing.Point(own.X - PairStride(friend), own.Y), work, false);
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
                    var position = paired ? left.DesktopBounds.Location :
                        new Drawing.Point(petIsLeft ? neighbor.X - PairStride(bounds) : neighbor.X, neighbor.Y);
                    SetPaired(true);
                    PlacePair(left, right, position, work, true);
                    return;
                }
            }
            var screen = Forms.Screen.FromRectangle(bounds).WorkingArea;
            pet.MoveTo(Clamp(bounds.Location, bounds.Size, screen, BottomSpace(bounds), true));
        }

        public void Separate(PetWindow pet)
        {
            if (!paired) return;
            var bounds = pet.DesktopBounds;
            var neighbor = Other(pet).DesktopBounds;
            var work = Forms.Screen.FromRectangle(neighbor).WorkingArea;
            int margin = BottomSpace(bounds);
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

        private void PlacePair(PetWindow left, PetWindow right, Drawing.Point position, Drawing.Rectangle work, bool snap)
        {
            var leftBounds = left.DesktopBounds;
            var rightBounds = right.DesktopBounds;
            int stride = PairStride(leftBounds);
            var size = new Drawing.Size(Math.Max(leftBounds.Width, stride + rightBounds.Width),
                Math.Max(leftBounds.Height, rightBounds.Height));
            position = Clamp(position, size, work, Math.Max(BottomSpace(leftBounds), BottomSpace(rightBounds)), snap);
            left.MoveTo(position);
            right.MoveTo(new Drawing.Point(position.X + stride, position.Y));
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
        private static int PairStride(Drawing.Rectangle bounds) { return (int)Math.Round(bounds.Width * 0.82); }
        private static int BottomSpace(Drawing.Rectangle bounds)
        {
            return (int)Math.Ceiling((double)PetChatShortcut.BottomSpace * bounds.Height / PetWindow.SpriteSize);
        }

        private static bool Near(Drawing.Rectangle a, Drawing.Rectangle b)
        {
            return Forms.Screen.FromRectangle(a).DeviceName == Forms.Screen.FromRectangle(b).DeviceName &&
                Math.Abs(CenterX(a) - CenterX(b)) <= Math.Max(a.Width, b.Width) * 1.12 &&
                Math.Abs(a.Y - b.Y) <= Math.Min(a.Height, b.Height) * 0.46;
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
