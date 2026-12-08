using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using DeskFences.Models;
using DeskFences.Services;

namespace DeskFences.Views;

// A fence that shows the Windows Recycle Bin.
public partial class FenceWindow
{
    private DispatcherTimer? _binTimer;
    private (long, long) _binState = (-1, -1);
    private List<RecycleBin.Entry> _binEntries = new();
    private bool _binBusy;

    private void SetUpRecycleBin()
    {
        // The bin is not a single folder that could be watched.
        _binTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _binTimer.Tick += (_, _) => UpdateRecycleBin();
        _binTimer.Start();
        UpdateRecycleBin();
        TitleText.ToolTip = "Arraste itens para cá para enviá-los à Lixeira";
    }

    // Listing a full bin is slow, so it runs in the background and only when something changed.
    private async void UpdateRecycleBin()
    {
        if (_binBusy)
            return;

        _binBusy = true;
        try
        {
            var state = await ShellWorker.Run(RecycleBin.State);
            if (state == _binState)
                return;

            _binEntries = await ShellWorker.Run(RecycleBin.List);
            _binState = state;
            Refresh();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The next tick tries again.
        }
        finally
        {
            _binBusy = false;
        }
    }

    private List<(FenceItem Item, (string, DateTime) Key)> ListRecycleBin()
    {
        var byName = StringComparer.CurrentCultureIgnoreCase;
        var entries = _binEntries;

        var sorted = _config.SortBy switch
        {
            SortOrder.Date => entries.OrderByDescending(e => e.Deleted),
            SortOrder.Type => entries.OrderBy(e => Path.GetExtension(e.Path), byName).ThenBy(e => e.Name, byName),
            _ => entries.OrderBy(e => e.Name, byName)
        };

        return sorted.Take(MaxItems)
            .Select(e => (new FenceItem(e.Name, e.Path), (e.Path, e.Deleted)))
            .ToList();
    }

    private void BuildRecycleItemMenu(ContextMenu menu, List<string> paths)
    {
        AddEntry(menu, "Restaurar", true, () => RecycleBin.Restore(paths));
        menu.Items.Add(new Separator());
        AddEntry(menu, "Excluir permanentemente", true, () => RecycleBin.DeleteForever(paths));
    }

    private void EmptyRecycleBin() => RecycleBin.Empty(new WindowInteropHelper(this).Handle);

    private void AskRestore(FenceItem item)
    {
        var answer = MessageBox.Show($"Restaurar \"{item.Name}\"?", "DeskFences",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes)
            Run(() => RecycleBin.Restore(new[] { item.Path }));
    }
}
