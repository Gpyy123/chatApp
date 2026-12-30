using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Installer
{
    private const string AppName = "爪爪同桌";
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Pawroom";
    private static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pawroom");
    private static readonly string ProgramPath = Path.Combine(Data, "Program");
    private static readonly string Client = Path.Combine(ProgramPath, "Pawroom.exe");
    private static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
    private static readonly string SetupCopy = Path.Combine(Data, "Pawroom-Setup.exe");

    [STAThread]
    private static void Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--uninstall") Uninstall();
            else Install();
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message + "\n如果桌宠正在运行，请先从托盘图标退出后重试。", AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void Install()
    {
        if (MessageBox.Show("将爪爪同桌安装到当前 Windows 用户，并创建开始菜单快捷方式？",
            AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        Directory.CreateDirectory(ProgramPath);
        using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("Pawroom.exe"))
        using (var output = File.Create(Client))
            payload.CopyTo(output);
        string source = Assembly.GetExecutingAssembly().Location;
        if (!String.Equals(source, SetupCopy, StringComparison.OrdinalIgnoreCase))
            File.Copy(source, SetupCopy, true);
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        var link = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, Shortcut);
        Invoke(link, "TargetPath", BindingFlags.SetProperty, Client);
        Invoke(link, "WorkingDirectory", BindingFlags.SetProperty, ProgramPath);
        Invoke(link, "Description", BindingFlags.SetProperty, AppName);
        Invoke(link, "Save", BindingFlags.InvokeMethod);
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
        {
            key.SetValue("DisplayName", AppName + " (Pawroom)");
            key.SetValue("DisplayIcon", Client);
            key.SetValue("DisplayVersion", "0.4.0");
            key.SetValue("InstallLocation", ProgramPath);
            key.SetValue("UninstallString", "\"" + SetupCopy + "\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        Process.Start(Client);
    }

    private static object Invoke(object target, string name, BindingFlags operation, params object[] args)
    {
        return target.GetType().InvokeMember(name, operation, null, target, args);
    }

    private static void Uninstall()
    {
        if (MessageBox.Show("卸载爪爪同桌？聊天记录和应用设置将保留。", AppName,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        File.Delete(Client);
        if (Directory.Exists(ProgramPath) && Directory.GetFileSystemEntries(ProgramPath).Length == 0)
            Directory.Delete(ProgramPath);
        File.Delete(Shortcut);
        Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, false);
        MessageBox.Show("爪爪同桌已卸载。", AppName);
    }
}
