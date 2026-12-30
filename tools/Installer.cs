using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("陪陪安装程序")]
[assembly: AssemblyProduct("陪陪")]

internal static class Installer
{
    private const string AppName = "陪陪";
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Pawroom";
    private static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pawroom");
    private static readonly string ProgramPath = Path.Combine(Data, "Program");
    private static readonly string Client = Path.Combine(ProgramPath, "Pawroom.exe");
    private static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
    private static readonly string OldShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "爪爪同桌.lnk");
    private static readonly string SetupCopy = Path.Combine(Data, "Pawroom-Setup.exe");

    [STAThread]
    private static void Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--uninstall") Uninstall();
            else if (args.Length == 2 && args[0] == "--update") InstallUpdate(args[1]);
            else Install();
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message + "\n如果桌宠正在运行，请先从托盘图标退出后重试。", AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void Install()
    {
        if (MessageBox.Show("将陪陪安装到当前 Windows 用户，并创建开始菜单快捷方式？",
            AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        InstallFiles();
        Process.Start(Client);
    }

    private static void InstallUpdate(string processId)
    {
        int id;
        if (!Int32.TryParse(processId, out id) || id <= 0) throw new InvalidOperationException("找不到要更新的陪陪程序。");
        Process current = null;
        try { current = Process.GetProcessById(id); }
        catch (ArgumentException) { /* The old app already exited. */ }
        if (current != null)
        {
            using (current)
            {
                if (!current.HasExited && !current.WaitForExit(15000))
                    throw new InvalidOperationException("陪陪还没退出，暂时无法更新。");
            }
        }
        if (!File.Exists(Client)) throw new InvalidOperationException("未找到已安装的陪陪。");
        var installedVersion = AssemblyName.GetAssemblyName(Client).Version;
        if (Assembly.GetExecutingAssembly().GetName().Version <= installedVersion)
        {
            Process.Start(Client);
            return;
        }
        InstallFiles();
        Process.Start(Client);
    }

    private static void InstallFiles()
    {
        Directory.CreateDirectory(ProgramPath);
        using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("Pawroom.exe"))
            WriteFile(Client, payload);
        string source = Assembly.GetExecutingAssembly().Location;
        if (!String.Equals(source, SetupCopy, StringComparison.OrdinalIgnoreCase))
            using (var setup = File.OpenRead(source)) WriteFile(SetupCopy, setup);
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        var link = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, Shortcut);
        Invoke(link, "TargetPath", BindingFlags.SetProperty, Client);
        Invoke(link, "WorkingDirectory", BindingFlags.SetProperty, ProgramPath);
        Invoke(link, "Description", BindingFlags.SetProperty, AppName);
        Invoke(link, "Save", BindingFlags.InvokeMethod);
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
        {
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayIcon", Client);
            key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            key.SetValue("InstallLocation", ProgramPath);
            key.SetValue("UninstallString", "\"" + SetupCopy + "\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        RemoveOldShortcut(shell);
    }

    private static void WriteFile(string target, Stream content)
    {
        string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                content.CopyTo(output);
                output.Flush(true);
            }
            if (File.Exists(target)) File.Replace(staged, target, null);
            else File.Move(staged, target);
        }
        finally { File.Delete(staged); }
    }

    private static object Invoke(object target, string name, BindingFlags operation, params object[] args)
    {
        return target.GetType().InvokeMember(name, operation, null, target, args);
    }

    private static void Uninstall()
    {
        if (MessageBox.Show("卸载陪陪？聊天记录和应用设置将保留。", AppName,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        File.Delete(Client);
        if (Directory.Exists(ProgramPath) && Directory.GetFileSystemEntries(ProgramPath).Length == 0)
            Directory.Delete(ProgramPath);
        File.Delete(Shortcut);
        RemoveOldShortcut();
        Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, false);
        MessageBox.Show("陪陪已卸载。", AppName);
    }

    private static void RemoveOldShortcut(object shell = null)
    {
        if (!File.Exists(OldShortcut)) return;
        try
        {
            if (shell == null) shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var link = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, OldShortcut);
            var target = Invoke(link, "TargetPath", BindingFlags.GetProperty) as string;
            if (String.Equals(target, Client, StringComparison.OrdinalIgnoreCase)) File.Delete(OldShortcut);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (COMException) { }
        catch (TargetInvocationException) { }
    }
}
