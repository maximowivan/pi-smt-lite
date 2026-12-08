using System.Windows;
using System.Windows.Input;
using PiSmtLite.App.Services;
using PiSmtLite.App.ViewModels;

namespace PiSmtLite.App;

public partial class ConnectDialog : Window
{
    private readonly ConnectDialogViewModel _viewModel = new();

    public ConnectDialog()
    {
        InitializeComponent();
        DataContext = _viewModel;
    }

    public ConnectRequest? Request { get; private set; }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Demo_Click(object sender, RoutedEventArgs e)
    {
        Request = new ConnectRequest(true);
        DialogResult = true;
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Password = PasswordBox.Password;
        var request = _viewModel.BuildRequest(false);
        if (request is null)
        {
            MessageBox.Show(this, "Укажите имя сервера PI Data Archive.", "Подключение", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Request = request;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
