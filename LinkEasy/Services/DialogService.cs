using Microsoft.Win32;
using Forms = System.Windows.Forms;
using WpfMessageBox = System.Windows.MessageBox;

namespace LinkEasy.Services;

public sealed class DialogService
{
    public string? PickFolder(string description)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = description,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        return dialog.ShowDialog() == Forms.DialogResult.OK ? dialog.SelectedPath : null;
    }

    public string? PickFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a file",
            CheckFileExists = true,
            Multiselect = false
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public bool Confirm(string title, string message) =>
        WpfMessageBox.Show(message, title, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) == System.Windows.MessageBoxResult.Yes;

    public void ShowMessage(string title, string message, string? details = null) =>
        WpfMessageBox.Show(
            string.IsNullOrWhiteSpace(details) ? message : $"{message}{Environment.NewLine}{Environment.NewLine}Details:{Environment.NewLine}{details}",
            title,
            System.Windows.MessageBoxButton.OK,
            string.IsNullOrWhiteSpace(details) ? System.Windows.MessageBoxImage.Information : System.Windows.MessageBoxImage.Warning);
}
