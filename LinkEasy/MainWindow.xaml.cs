using System.Windows;

namespace LinkEasy;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Closing += (_, eventArgs) =>
        {
            if (DataContext is ViewModels.MainViewModel { IsBusy: true })
            {
                eventArgs.Cancel = true;
                System.Windows.MessageBox.Show(
                    "An operation is in progress. Cancel it, wait for it to finish, and then close LinkEasy.",
                    "LinkEasy is busy",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
            }
        };
    }
}
