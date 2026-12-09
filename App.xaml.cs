using System.Windows;
using DeskFences.Services;
using DeskFences.Views;
using Forms = System.Windows.Forms;

namespace DeskFences;

public partial class App : Application
{
    private const string AppName = "DeskFences";

    private Mutex? _mutex;
    private Forms.NotifyIcon? _tray;
    private FenceManager? _manager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--uninstall"))
        {
            Uninstall();
            Shutdown();
            return;
        }

        if (Installer.IsSetup)
        {
            var window = new InstallWindow();
            window.Closed += (_, _) => Shutdown();
            window.Show();
            return;
        }

        // Opening the app again, for instance from Windows search, shows the settings of the running one.
        if (SingleInstance.RequestShow())
        {
            Shutdown();
            return;
        }

        if (CrashLog.RestartWithDumps(e.Args))
        {
            Shutdown();
            return;
        }

        CrashLog.Attach(this);

        _mutex = new Mutex(true, "DeskFences.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        CrashLog.SessionStarted();
        // Shutting down Windows is a normal end, not a crash.
        SessionEnding += (_, _) =>
        {
            _manager?.Save();
            CrashLog.SessionEnded();
        };

        _manager = new FenceManager();
        _manager.Start();
        new IconGuard(_manager).Start();
        TaskbarEffects.Apply();
        AnimatedWallpaper.Apply();

        CreateTrayIcon();
        SingleInstance.Listen(this, _manager.ShowSettings);
    }

    public void ApplyTrayVisibility()
    {
        if (_tray != null)
            _tray.Visible = !Settings.Current.HideTrayIcon;
    }

    private static void Uninstall()
    {
        var answer = MessageBox.Show(
            "Desinstalar o DeskFences?\nOs itens das fences voltam para a área de trabalho.",
            "DeskFences", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            var failed = Installer.Uninstall();
            MessageBox.Show(failed == 0
                    ? "DeskFences desinstalado."
                    : $"{failed} item(ns) em uso não puderam voltar para a área de trabalho. Feche-os e tente de novo.",
                "DeskFences");
        }
        catch (Exception ex)
        {
            CrashLog.Write("Falha na desinstalação", ex);
            MessageBox.Show($"Não foi possível desinstalar:\n{ex.Message}", "DeskFences");
        }
    }

    private void CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Nova fence", null, (_, _) => _manager!.CreateFence());
        menu.Items.Add("Novo portal de pasta...", null, (_, _) => _manager!.CreatePortal());
        menu.Items.Add("Fence da Lixeira", null, (_, _) => _manager!.CreateRecycleBin());

        var autoStart = new Forms.ToolStripMenuItem("Iniciar com o Windows")
        {
            Checked = AutoStart.Enabled,
            CheckOnClick = true
        };
        autoStart.CheckedChanged += (_, _) => AutoStart.Enabled = autoStart.Checked;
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
        var wallpaper = new Forms.ToolStripMenuItem("Papel de parede animado");
        wallpaper.Click += (_, _) =>
        {
            settings.AnimatedWallpaper = !settings.AnimatedWallpaper;
            settings.Save();
            AnimatedWallpaper.Apply();
        };
        menu.Items.Add(wallpaper);
        // The options can also be changed from the fence menu.
        menu.Opening += (_, _) =>
        {
            autoStart.Checked = AutoStart.Enabled;
            singleClick.Checked = settings.SingleClickOpen;
            cursor.Checked = settings.FolderCursor;
            animation.Checked = settings.FolderAnimation;
            wallpaper.Checked = settings.AnimatedWallpaper;
        };

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Configurações...", null, (_, _) => _manager!.ShowSettings());
        menu.Items.Add("Sair", null, (_, _) => Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = AppName,
            ContextMenuStrip = menu,
            Visible = !Settings.Current.HideTrayIcon
        };
        _tray.DoubleClick += (_, _) => _manager!.ShowSettings();
    }

    private static System.Drawing.Icon LoadIcon()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("app.ico")!;
        return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _manager?.Save();
        // Null when this instance quit without starting the fences.
        if (_manager != null)
        {
            TaskbarEffects.Restore();
            AnimatedWallpaper.Stop();
            CrashLog.SessionEnded();
        }
        _tray?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
