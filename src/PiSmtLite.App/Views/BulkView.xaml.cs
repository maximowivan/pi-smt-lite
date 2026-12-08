using System.Windows.Controls;
using System.Windows.Input;
using PiSmtLite.App.ViewModels;

namespace PiSmtLite.App.Views;

public partial class BulkView : UserControl
{
    public BulkView()
    {
        InitializeComponent();
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is BulkViewModel viewModel)
        {
            viewModel.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }
}
