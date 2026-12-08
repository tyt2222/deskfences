using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Windows.Forms;

namespace DeskFencesDownloader
{
    internal static class Program
    {
        // GitHub points this address at the newest release.
        private const string Package =
            "https://github.com/tyt2222/deskfences/releases/latest/download/DeskFences-Setup.zip";

        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();

            var folder = Path.Combine(Path.GetTempPath(), "DeskFences-" + Guid.NewGuid().ToString("N"));
            var zip = Path.Combine(folder, "pacote.zip");
            Directory.CreateDirectory(folder);

            var label = new Label { Text = "Baixando a versão mais recente...", Left = 14, Top = 14, Width = 360 };
            var progress = new ProgressBar { Left = 14, Top = 42, Width = 360, Height = 20 };
            var form = new Form
            {
                Text = "DeskFences",
                ClientSize = new Size(388, 78),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                StartPosition = FormStartPosition.CenterScreen
            };
            form.Controls.Add(label);
            form.Controls.Add(progress);

            var client = new WebClient();
            client.DownloadProgressChanged += (s, e) => progress.Value = e.ProgressPercentage;
            client.DownloadFileCompleted += (s, e) =>
            {
                if (e.Cancelled)
                    return;

                if (e.Error != null)
                {
                    Fail("Não foi possível baixar. Verifique a internet e tente de novo.\n\n" + e.Error.Message);
                }
                else
                {
                    try
                    {
                        label.Text = "Preparando...";
                        label.Refresh();
                        ZipFile.ExtractToDirectory(zip, folder);
                        File.Delete(zip);
                        Process.Start(Path.Combine(folder, "DeskFences-Setup.exe"));
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                                               ex is Win32Exception || ex is UnauthorizedAccessException)
                    {
                        Fail("Não foi possível abrir o instalador.\n\n" + ex.Message);
                    }
                }

                form.Close();
            };
            form.Shown += (s, e) => client.DownloadFileAsync(new Uri(Package), zip);
            form.FormClosing += (s, e) => client.CancelAsync();

            Application.Run(form);
        }

        private static void Fail(string message) =>
            MessageBox.Show(message, "DeskFences", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
