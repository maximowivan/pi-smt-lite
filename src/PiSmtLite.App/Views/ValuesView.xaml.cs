using System.Windows.Controls;
using System.Windows.Input;
using PiSmtLite.App.ViewModels;

namespace PiSmtLite.App.Views;

public partial class ValuesView : UserControl
{
    public ValuesView()
    {
        InitializeComponent();
    }

    private void PointSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ValuesViewModel viewModel)
        {
            viewModel.SearchPointsCommand.Execute(null);
            e.Handled = true;
        }
    }
}
