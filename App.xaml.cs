using System.Windows;
using DeskFences.Services;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DeskFences;

public partial class App : Application
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "DeskFences";

    private Mutex? _mutex;
    private Forms.NotifyIcon? _tray;
    private FenceManager? _manager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, "DeskFences.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        _manager = new FenceManager();
        _manager.Start();
        new IconGuard(_manager).Start();

        CreateTrayIcon();
    }

    private void CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Nova fence", null, (_, _) => _manager!.CreateFence());
        menu.Items.Add("Novo portal de pasta...", null, (_, _) => _manager!.CreatePortal());
        menu.Items.Add("Fence da Lixeira", null, (_, _) => _manager!.CreateRecycleBin());

        var autoStart = new Forms.ToolStripMenuItem("Iniciar com o Windows")
        {
            Checked = IsAutoStartEnabled(),
            CheckOnClick = true
        };
        autoStart.CheckedChanged += (_, _) => SetAutoStart(autoStart.Checked);
        menu.Items.Add(autoStart);

        var settings = Settings.Current;
        var singleClick = new Forms.ToolStripMenuItem("Abrir com um clique");
        singleClick.Click += (_, _) =>
        {
            settings.SingleClickOpen = !settings.SingleClickOpen;
            settings.Save();
        };
        menu.Items.Add(singleClick);
        var cursor = new Forms.ToolStripMenuItem("Mudar o cursor em pastas");
        cursor.Click += (_, _) =>
        {
            settings.FolderCursor = !settings.FolderCursor;
            settings.Save();
        };
        var animation = new Forms.ToolStripMenuItem("Animação em pastas");
        animation.Click += (_, _) =>
        {
            settings.FolderAnimation = !settings.FolderAnimation;
            settings.Save();
        };
        menu.Items.Add(cursor);
        menu.Items.Add(animation);
        // The options can also be changed from the fence menu.
        menu.Opening += (_, _) =>
        {
            singleClick.Checked = settings.SingleClickOpen;
            cursor.Checked = settings.FolderCursor;
            animation.Checked = settings.FolderAnimation;
        };

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = AppName,
            ContextMenuStrip = menu,
            Visible = true
        };
    }

    private static bool IsAutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) != null;
    }

    private static void SetAutoStart(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
        else
            key.DeleteValue(AppName, false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _manager?.Save();
        _tray?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
