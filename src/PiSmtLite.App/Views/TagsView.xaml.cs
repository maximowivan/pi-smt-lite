using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PiSmtLite.App.ViewModels;
using PiSmtLite.Core.Models;

namespace PiSmtLite.App.Views;

public partial class TagsView : UserControl
{
    public TagsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is TagsViewModel viewModel)
        {
            viewModel.Points.CollectionChanged += (_, _) =>
            {
                if (viewModel.Points.Count > 0 && PointsGrid.SelectedIndex < 0)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (PointsGrid.SelectedIndex < 0 && viewModel.Points.Count > 0)
                        {
                            PointsGrid.SelectedIndex = 0;
                        }
                    }));
                }
            };
        }
    }

    private void PointsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is TagsViewModel viewModel)
        {
            viewModel.SetSelection(PointsGrid.SelectedItems.Cast<PiPointSummary>().ToList());
        }
    }

    private void PointsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is TagsViewModel viewModel && viewModel.OpenValuesCommand.CanExecute(null))
        {
            viewModel.OpenValuesCommand.Execute(null);
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is TagsViewModel viewModel)
        {
            viewModel.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus();
    }
}
