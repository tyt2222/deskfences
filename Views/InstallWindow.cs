using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using DeskFences.Services;

namespace DeskFences.Views;

public class InstallWindow : Window
{
    public InstallWindow()
    {
        Title = "Instalar DeskFences";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var autoStart = new CheckBox { Content = "Iniciar junto com o Windows", IsChecked = true };
        var install = new Button { Content = "Instalar", Width = 90, Padding = new Thickness(0, 4, 0, 4), IsDefault = true };
        var cancel = new Button { Content = "Cancelar", Width = 90, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        buttons.Children.Add(install);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = $"O DeskFences será instalado para o seu usuário em:\n{Installer.Folder}",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });
        panel.Children.Add(autoStart);
        panel.Children.Add(buttons);
        Content = panel;

        cancel.Click += (_, _) => Close();
        install.Click += (_, _) =>
        {
            install.IsEnabled = cancel.IsEnabled = false;
            try
            {
                Installer.Install(autoStart.IsChecked == true);
                Process.Start(new ProcessStartInfo(Installer.Executable) { UseShellExecute = true });
                MessageBox.Show(this, "Instalado. Para encontrá-lo depois, pesquise \"DeskFences\" no Windows.",
                    "DeskFences");
            }
            catch (Exception ex)
            {
                CrashLog.Write("Falha na instalação", ex);
                MessageBox.Show(this, $"Não foi possível instalar:\n{ex.Message}", "DeskFences");
            }

            Close();
        };
    }
}
