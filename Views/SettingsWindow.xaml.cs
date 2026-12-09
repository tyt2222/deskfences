using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskFences.Models;
using DeskFences.Services;

namespace DeskFences.Views;

public partial class SettingsWindow : Window
{
    private record Choice(string Name, string Value);
    private record Backup(string Label, string Path);

    private readonly FenceManager _manager;
    private bool _loading;

    public SettingsWindow(FenceManager manager)
    {
        _loading = true;
        InitializeComponent();
        _manager = manager;

        SortBox.ItemsSource = new[] { "Nome", "Data (mais recentes primeiro)", "Tipo" };
        ColorBox.ItemsSource = FenceWindow.Colors.Select(c => new Choice(c.Name, c.Value)).ToList();

        TaskbarBox.ItemsSource = new[]
        {
            "Normal (sem efeito)",
            "Transparente",
            "Colorido translúcido",
            "Desfoque"
        };
        TaskbarColorBox.ItemsSource = FenceWindow.Colors.Select(c => new Choice(c.Name, c.Value)).ToList();

        // Fences may have been changed from their own menus meanwhile.
        Activated += (_, _) => Reload();
        Reload();
    }

    private FenceConfig? Selected => FenceList.SelectedItem as FenceConfig;

    private FenceWindow? SelectedWindow => Selected is { } fence ? _manager.WindowFor(fence) : null;

    private void Reload()
    {
        _loading = true;

        var settings = Settings.Current;
        AutoStartBox.IsChecked = AutoStart.Enabled;
        HideTrayBox.IsChecked = settings.HideTrayIcon;
        SingleClickBox.IsChecked = settings.SingleClickOpen;
        CursorBox.IsChecked = settings.FolderCursor;
        AnimationBox.IsChecked = settings.FolderAnimation;
        TaskbarBox.SelectedIndex = (int)settings.TaskbarEffect;
        TaskbarColorBox.SelectedItem =
            TaskbarColorBox.Items.Cast<Choice>().FirstOrDefault(c => c.Value == settings.TaskbarColor);
        TaskbarStrengthSlider.Value = settings.TaskbarStrength;
        OnTaskbarBox.IsChecked = settings.EffectOnTaskbar;
        OnStartBox.IsChecked = settings.EffectOnStart;
        OnTrayBox.IsChecked = settings.EffectOnTray;
        OnNotificationsBox.IsChecked = settings.EffectOnNotifications;
        OnSearchBox.IsChecked = settings.EffectOnSearch;
        ShowTaskbarOptions();
        WallpaperBox.IsChecked = settings.AnimatedWallpaper;
        WallpaperIntensitySlider.Value = settings.WallpaperIntensity;
        WallpaperSpeedSlider.Value = settings.WallpaperSpeed;
        ShowWallpaperOptions();

        var selected = Selected;
        var fences = _manager.Fences.ToList();
        FenceList.ItemsSource = fences;
        FenceList.SelectedItem = selected != null && fences.Contains(selected) ? selected : fences.FirstOrDefault();

        BackupList.ItemsSource = ConfigStore.Backups()
            .Select(f => new Backup(f.LastWriteTime.ToString("dd/MM/yyyy HH:mm:ss"), f.FullName))
            .ToList();

        _loading = false;
        ShowSelected();
    }

    private void ShowSelected()
    {
        var fence = Selected;
        FencePanel.IsEnabled = fence != null;
        if (fence == null)
            return;

        var wasLoading = _loading;
        _loading = true;
        NameBox.Text = fence.Title;
        NameBox.IsEnabled = !fence.Pinned;
        SortBox.SelectedIndex = (int)fence.SortBy;
        ColorBox.SelectedItem = ColorBox.Items.Cast<Choice>().FirstOrDefault(c => c.Value == fence.Color);
        TransparencySlider.Value = Math.Round((1 - fence.Opacity) * 100);
        TransparencyText.Text = $"Transparência: {TransparencySlider.Value}%";
        AutoHeightBox.IsChecked = fence.AutoHeight;
        CollapsedBox.IsChecked = fence.Collapsed;
        PinnedBox.IsChecked = fence.Pinned;
        _loading = wasLoading;
    }

    private void General_Click(object sender, RoutedEventArgs e)
    {
        if (sender == AutoStartBox)
        {
            AutoStart.Enabled = AutoStartBox.IsChecked == true;
            return;
        }

        var settings = Settings.Current;
        settings.SingleClickOpen = SingleClickBox.IsChecked == true;
        settings.FolderCursor = CursorBox.IsChecked == true;
        settings.FolderAnimation = AnimationBox.IsChecked == true;
        settings.Save();
    }

    private void ShowTaskbarOptions()
    {
        var effect = Settings.Current.TaskbarEffect;
        TaskbarHint.Text = effect switch
        {
            TaskbarEffect.Clear => "Sem fundo: aparece o que está atrás.",
            TaskbarEffect.Tint => "Uma camada de cor transparente.",
            TaskbarEffect.Blur => "O que está atrás aparece desfocado, com um toque de cor.",
            _ => "O Windows fica como é."
        };
        SurfacePanel.IsEnabled = effect != TaskbarEffect.None;
        TaskbarColorPanel.IsEnabled = effect is TaskbarEffect.Tint or TaskbarEffect.Blur;
        TaskbarStrengthText.Text = $"Intensidade da cor: {Settings.Current.TaskbarStrength}%";
    }

    private void Taskbar_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TaskbarBox.SelectedIndex < 0)
            return;

        Settings.Current.TaskbarEffect = (TaskbarEffect)TaskbarBox.SelectedIndex;
        ApplyTaskbar();
    }

    private void Taskbar_ColorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TaskbarColorBox.SelectedItem is not Choice color)
            return;

        Settings.Current.TaskbarColor = color.Value;
        ApplyTaskbar();
    }

    private void Taskbar_StrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
            return;

        Settings.Current.TaskbarStrength = (int)TaskbarStrengthSlider.Value;
        ApplyTaskbar();
    }

    private void Surface_Click(object sender, RoutedEventArgs e)
    {
        var settings = Settings.Current;
        settings.EffectOnTaskbar = OnTaskbarBox.IsChecked == true;
        settings.EffectOnStart = OnStartBox.IsChecked == true;
        settings.EffectOnTray = OnTrayBox.IsChecked == true;
        settings.EffectOnNotifications = OnNotificationsBox.IsChecked == true;
        settings.EffectOnSearch = OnSearchBox.IsChecked == true;
        ApplyTaskbar();
    }

    private void ApplyTaskbar()
    {
        Settings.Current.Save();
        TaskbarEffects.Apply();
        ShowTaskbarOptions();
    }

    private void ShowWallpaperOptions()
    {
        var settings = Settings.Current;
        WallpaperPanel.IsEnabled = settings.AnimatedWallpaper;
        WallpaperImageText.Text = "Imagem: " +
            (settings.WallpaperImage is { } image ? Path.GetFileName(image) : "padrão do DeskFences");
        WallpaperIntensityText.Text = $"Intensidade do movimento: {settings.WallpaperIntensity}%";
        WallpaperSpeedText.Text = $"Velocidade: {settings.WallpaperSpeed}%";
    }

    private void Wallpaper_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.AnimatedWallpaper = WallpaperBox.IsChecked == true;
        ApplyWallpaper();
    }

    private void WallpaperChoose_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolha a imagem",
            Filter = "Imagens|*.jpg;*.jpeg;*.png;*.bmp"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        Settings.Current.WallpaperImage = dialog.FileName;
        ApplyWallpaper();
    }

    private void WallpaperDefault_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.WallpaperImage = null;
        ApplyWallpaper();
    }

    private void Wallpaper_SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
            return;

        Settings.Current.WallpaperIntensity = (int)WallpaperIntensitySlider.Value;
        Settings.Current.WallpaperSpeed = (int)WallpaperSpeedSlider.Value;
        Settings.Current.Save();
        AnimatedWallpaper.Update();
        ShowWallpaperOptions();
    }

    private void ApplyWallpaper()
    {
        Settings.Current.Save();
        AnimatedWallpaper.Apply();
        ShowWallpaperOptions();
    }

    private void HideTray_Click(object sender, RoutedEventArgs e)
    {
        var hide = HideTrayBox.IsChecked == true;
        if (hide)
            Installer.EnsureShortcut();

        Settings.Current.HideTrayIcon = hide;
        Settings.Current.Save();
        ((App)Application.Current).ApplyTrayVisibility();
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    private void NewFence_Click(object sender, RoutedEventArgs e) => CreateAndReload(_manager.CreateFence);

    private void NewPortal_Click(object sender, RoutedEventArgs e) => CreateAndReload(_manager.CreatePortal);

    private void NewRecycleBin_Click(object sender, RoutedEventArgs e) => CreateAndReload(_manager.CreateRecycleBin);

    private void CreateAndReload(Action create)
    {
        create();
        Reload();
    }

    private void FenceList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelected();

    private void Name_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || Selected is not { Pinned: false })
            return;

        SelectedWindow?.Rename(NameBox.Text);
        FenceList.Items.Refresh();
    }

    private void Name_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Name_Changed(sender, e);
    }

    private void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && SortBox.SelectedIndex >= 0)
            SelectedWindow?.SetSort((SortOrder)SortBox.SelectedIndex);
    }

    private void Color_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && ColorBox.SelectedItem is Choice color)
            SelectedWindow?.SetColor(color.Value);
    }

    private void Transparency_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
            return;

        TransparencyText.Text = $"Transparência: {TransparencySlider.Value}%";
        SelectedWindow?.SetOpacity(1 - TransparencySlider.Value / 100);
    }

    private void FenceCheck_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedWindow is not { } window)
            return;

        if (sender == AutoHeightBox)
            window.SetAutoHeight(AutoHeightBox.IsChecked == true);
        else if (sender == CollapsedBox)
            window.SetCollapsed(CollapsedBox.IsChecked == true);
        else
            window.SetPinned(PinnedBox.IsChecked == true);

        ShowSelected();
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (BackupList.SelectedItem is not Backup backup)
            return;

        var answer = MessageBox.Show(this,
            $"Restaurar o layout de {backup.Label}?\nO layout atual é salvo em um backup antes.",
            "DeskFences", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        if (!_manager.Restore(backup.Path))
            MessageBox.Show(this, "Esse backup não pôde ser lido.", "DeskFences");
        Reload();
    }

    private void Backup_Click(object sender, RoutedEventArgs e)
    {
        _manager.Save();
        ConfigStore.Backup(force: true);
        Reload();
    }

    private void Logs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(CrashLog.Folder);
        Process.Start(new ProcessStartInfo(CrashLog.Folder) { UseShellExecute = true });
    }
}
