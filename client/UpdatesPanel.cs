using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Pawroom
{
    internal sealed partial class PanelWindow
    {
        private System.Windows.Forms.ToolStripItem trayUpdate;
        private UpdateRelease availableUpdate;
        private string announcedUpdate;
        private string updateNotice;
        private bool downloadingUpdate;
        private Action onTrayNoticeClick;

        private void ShowTrayNotice(string title, string message, Action onClick)
        {
            onTrayNoticeClick = onClick;
            tray.ShowBalloonTip(3800, title, message, System.Windows.Forms.ToolTipIcon.Info);
        }

        private async void WatchUpdates(CancellationToken stop)
        {
            if (!String.Equals(Assembly.GetExecutingAssembly().Location, AppUpdates.InstalledPath, StringComparison.OrdinalIgnoreCase))
                return;
            var updates = new AppUpdates(friendsClient.PublicAddress);
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        var release = await updates.Check(AppUpdates.RunningVersion, stop);
                        if (quitting) return;
                        if (!downloadingUpdate)
                        {
                            if (availableUpdate == null || release == null || availableUpdate.version != release.version)
                                updateNotice = null;
                            availableUpdate = release;
                            RefreshUpdate();
                            if (release != null && announcedUpdate != release.version)
                            {
                                announcedUpdate = release.version;
                                ShowTrayNotice("陪陪有新版", "版本 " + release.version + " 已发布。点这里打开更新入口。", OpenPanel);
                            }
                        }
                    }
                    catch (Exception) { /* A missing or untrusted release must not interrupt chat. */ }
                    await Task.Delay(TimeSpan.FromMinutes(2), stop);
                }
            }
            catch (OperationCanceledException) { }
        }

        private void RefreshUpdate()
        {
            bool visible = availableUpdate != null;
            Element<Border>("UpdateNotice").Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            trayUpdate.Visible = visible;
            if (!visible) return;
            string name = "更新到 " + availableUpdate.version;
            trayUpdate.Text = name;
            trayUpdate.Enabled = !downloadingUpdate;
            Element<Button>("InstallUpdateButton").Content = downloadingUpdate ? "正在下载…" : name;
            Element<Button>("InstallUpdateButton").IsEnabled = !downloadingUpdate;
            Element<TextBlock>("UpdateMessage").Text = updateNotice ?? "有新版本，更新后会自动重启陪陪。";
        }

        private async Task InstallUpdate()
        {
            var release = availableUpdate;
            if (release == null || downloadingUpdate || quitting || friendsLoop == null) return;
            downloadingUpdate = true;
            updateNotice = "正在下载并验证安装包…";
            RefreshUpdate();
            string installer = null;
            try
            {
                var stop = friendsLoop.Token;
                var updates = new AppUpdates(friendsClient.PublicAddress);
                var bytes = await updates.Download(release, stop);
                if (quitting || stop.IsCancellationRequested) return;
                var staging = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(AppUpdates.InstalledPath)), "Updates");
                Directory.CreateDirectory(staging);
                installer = Path.Combine(staging, "Pawroom-Update.exe");
                using (var output = new FileStream(installer, FileMode.Create, FileAccess.Write, FileShare.None))
                    output.Write(bytes, 0, bytes.Length);
                using (var current = Process.GetCurrentProcess())
                using (var child = Process.Start(new ProcessStartInfo(installer,
                    "--update " + current.Id.ToString(CultureInfo.InvariantCulture)) { UseShellExecute = false }))
                {
                    if (child == null) throw new InvalidOperationException("Could not launch the installer.");
                }
                installer = null; // The installer process now owns this file.
                await Quit();
            }
            catch (InvalidDataException) { updateNotice = "安装包验证失败，未安装。请稍后再试。"; }
            catch (Exception)
            {
                updateNotice = "更新没完成。请确认开房电脑在线，再点一次更新。";
            }
            finally
            {
                if (installer != null)
                {
                    try { File.Delete(installer); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                downloadingUpdate = false;
                if (!quitting) RefreshUpdate();
            }
        }
    }
}
