using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskFences.Models;
using DeskFences.Services;
using Microsoft.Win32;

namespace DeskFences.Views;

// Fence menu (title bar and empty area), appearance and the Windows menu for items.
public partial class FenceWindow
{
    internal static readonly (string Name, string Value)[] Colors =
    {
        ("Preto", "#000000"), ("Cinza", "#505050"), ("Azul", "#0B4F8A"),
        ("Verde", "#14633A"), ("Roxo", "#4B2A7B"), ("Vermelho", "#8A1F24")
    };

    private static readonly int[] Transparencies = { 20, 40, 60, 80 };

    private bool _menuOpen;

    private void Fence_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Open(BuildFenceMenu());
    }

    private ContextMenu BuildFenceMenu()
    {
        var menu = NewMenu();

        MenuItem Entry(ItemsControl parent, string header, Action action, bool isChecked = false)
        {
            var entry = new MenuItem { Header = header, IsChecked = isChecked };
            entry.Click += (_, _) => action();
            parent.Items.Add(entry);
            return entry;
        }

        MenuItem Group(string header)
        {
            var group = new MenuItem { Header = header };
            menu.Items.Add(group);
            return group;
        }

        var sort = Group("Ordenar por");
        foreach (var (name, order) in new[]
                 {
                     ("Nome", SortOrder.Name), ("Data (mais recentes primeiro)", SortOrder.Date),
                     ("Tipo", SortOrder.Type)
                 })
            Entry(sort, name, () => SetSort(order), _config.SortBy == order);

        var color = Group("Cor");
        foreach (var (name, value) in Colors)
        {
            var entry = Entry(color, name, () => SetColor(value), _config.Color == value);
            entry.Icon = new Border
            {
                Width = 12,
                Height = 12,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value))
            };
        }

        var transparency = Group("Transparência");
        var current = (int)Math.Round((1 - _config.Opacity) * 100);
        foreach (var percent in Transparencies)
            Entry(transparency, $"{percent}%", () => SetOpacity(1 - percent / 100d), current == percent);

        Entry(menu, "Ajustar altura ao conteúdo", ToggleAutoHeight, _config.AutoHeight);

        var settings = Settings.Current;
        Entry(menu, "Abrir com um clique", () =>
        {
            settings.SingleClickOpen = !settings.SingleClickOpen;
            settings.Save();
        }, settings.SingleClickOpen);

        var effects = Group("Efeitos em pastas");
        Entry(effects, "Mudar o cursor", () =>
        {
            settings.FolderCursor = !settings.FolderCursor;
            settings.Save();
        }, settings.FolderCursor);
        Entry(effects, "Animação", () =>
        {
            settings.FolderAnimation = !settings.FolderAnimation;
            settings.Save();
        }, settings.FolderAnimation);

        menu.Items.Add(new Separator());

        // Waits for the context menu to close, which would otherwise take the focus back.
        Entry(menu, "Renomear", () => Dispatcher.BeginInvoke(StartRename, DispatcherPriority.ApplicationIdle))
            .IsEnabled = !_config.Pinned;
        if (_config.PortalPath != null)
            Entry(menu, "Abrir pasta", () => Start(_folder));
        if (_config.IsRecycleBin)
            Entry(menu, "Esvaziar lixeira", EmptyRecycleBin);
        Entry(menu, "Nova fence", _manager.CreateFence);
        Entry(menu, "Novo portal de pasta...", _manager.CreatePortal);
        Entry(menu, "Fence da Lixeira", _manager.CreateRecycleBin);
        Entry(menu, "Configurações...", _manager.ShowSettings);

        menu.Items.Add(new Separator());
        var remove = _config.IsRecycleBin ? "Remover esta fence"
            : _config.PortalPath != null ? "Remover portal"
            : "Excluir fence";
        Entry(menu, remove, ConfirmDelete);

        return menu;
    }

    internal void SetSort(SortOrder order)
    {
        _config.SortBy = order;
        Refresh();
        _manager.Save();
    }

    internal void SetColor(string value)
    {
        _config.Color = value;
        ApplyAppearance();
        _manager.Save();
    }

    internal void SetOpacity(double opacity)
    {
        _config.Opacity = opacity;
        ApplyAppearance();
        _manager.Save();
    }

    private void ApplyAppearance()
    {
        Color color;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(_config.Color);
        }
        catch (FormatException)
        {
            color = System.Windows.Media.Colors.Black;
        }

        color.A = (byte)Math.Round(Math.Clamp(_config.Opacity, 0.1, 1) * 255);
        Panel.Background = new SolidColorBrush(color);
    }

    private void ConfirmDelete()
    {
        var question = _config.IsRecycleBin
            ? $"Remover a fence \"{_config.Title}\"?\nO conteúdo da Lixeira não é alterado."
            : _config.PortalPath == null
            ? $"Excluir a fence \"{_config.Title}\"?\nOs itens voltam para a área de trabalho."
            : $"Remover o portal \"{_config.Title}\"?\nOs arquivos da pasta não são alterados.";
        var answer = MessageBox.Show(question, "DeskFences", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes)
            _manager.RemoveFence(_config);
    }

    private void Item_RightClick(object sender, MouseButtonEventArgs e)
    {
        var container = (ListBoxItem)sender;
        if (container.DataContext is not FenceItem item)
            return;

        e.Handled = true;
        if (!container.IsSelected)
        {
            Items.SelectedItems.Clear();
            container.IsSelected = true;
        }

        Open(BuildItemMenu(item));
    }

    // The targets are captured here so the actions do not depend on the selection at click time.
    private ContextMenu BuildItemMenu(FenceItem item)
    {
        var paths = SelectedPaths();
        if (!paths.Contains(item.Path))
            paths = new List<string> { item.Path };

        var menu = NewMenu();
        if (_config.IsRecycleBin)
        {
            BuildRecycleItemMenu(menu, paths);
            return menu;
        }

        var vsCode = ItemActions.FindVsCode();
        var runnable = paths.Where(ItemActions.CanRunAsAdmin).ToList();

        void Add(string header, bool enabled, Action action) => AddEntry(menu, header, enabled, action);

        AddFavoriteEntry(menu, item);

        Add("Abrir no Terminal", true, () => ItemActions.OpenTerminal(item.Path));
        Add("Abrir no VS Code", vsCode != null, () => ItemActions.OpenInVsCode(vsCode!, paths));
        Add("Executar como administrador", runnable.Count > 0, () => runnable.ForEach(ItemActions.RunAsAdmin));
        menu.Items.Add(new Separator());
        Add("Excluir", true, () => paths.ForEach(ItemActions.Delete));
        return menu;
    }

    private static void AddEntry(ContextMenu menu, string header, bool enabled, Action action)
    {
        var entry = new MenuItem { Header = header, IsEnabled = enabled };
        entry.Click += (_, _) => Run(action);
        menu.Items.Add(entry);
    }

    private static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The administrator prompt was refused.
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "DeskFences");
        }
    }

    // Menus follow the Windows app theme, read every time so a theme change applies at once.
    private static ContextMenu NewMenu()
    {
        var menu = new ContextMenu();
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        if (key?.GetValue("AppsUseLightTheme") is 0)
        {
            var theme = new ResourceDictionary
            {
                Source = new Uri("/DeskFences;component/Themes/DarkMenu.xaml", UriKind.Relative)
            };
            menu.Resources.MergedDictionaries.Add(theme);
            menu.Style = (Style)theme["DarkContextMenu"];
        }

        return menu;
    }

    private void Open(ContextMenu menu)
    {
        menu.PlacementTarget = this;
        menu.Placement = PlacementMode.MousePoint;
        menu.Closed += (_, _) => _menuOpen = false;
        _menuOpen = true;
        Activate();
        menu.IsOpen = true;
    }
}
