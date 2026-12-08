using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using PiSmtLite.App.ViewModels;

namespace PiSmtLite.App;

public partial class MainWindow : Window
{
    private MainViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Window_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
        }

        _viewModel = e.NewValue as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsPaletteOpen) && _viewModel?.IsPaletteOpen == true)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                PaletteBox.Focus();
                PaletteBox.CaretIndex = PaletteBox.Text.Length;
            }));
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed && WindowState == WindowState.Normal)
        {
            DragMove();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (e.Key == Key.K && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (_viewModel.OpenPaletteCommand.CanExecute(null))
            {
                _viewModel.OpenPaletteCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (_viewModel.ConnectCommand.CanExecute(null))
            {
                _viewModel.ConnectCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.T && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (_viewModel.ToggleThemeCommand.CanExecute(null))
            {
                _viewModel.ToggleThemeCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.W && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (_viewModel.ToggleWriteModeCommand.CanExecute(null))
            {
                _viewModel.ToggleWriteModeCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            string? page = e.Key switch
            {
                Key.D1 or Key.NumPad1 => "tags",
                Key.D2 or Key.NumPad2 => "values",
                Key.D3 or Key.NumPad3 => "security",
                Key.D4 or Key.NumPad4 => "bulk",
                _ => null,
            };

            if (page is not null)
            {
                _viewModel.NavigateToPage(page);
                e.Handled = true;
                return;
            }
        }

        if (!_viewModel.IsPaletteOpen)
        {
            if (e.Key == Key.Escape)
            {
                // Let focused controls handle it; nothing global to close.
            }

            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                _viewModel.ClosePaletteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Down:
                _viewModel.PaletteSelectedIndex = Math.Min(_viewModel.PaletteItems.Count - 1, _viewModel.PaletteSelectedIndex + 1);
                e.Handled = true;
                break;
            case Key.Up:
                _viewModel.PaletteSelectedIndex = Math.Max(0, _viewModel.PaletteSelectedIndex - 1);
                e.Handled = true;
                break;
            case Key.Enter:
                _viewModel.ExecutePaletteCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void PaletteBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _viewModel?.ClosePaletteCommand.Execute(null);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (MaximizeButton is not null)
        {
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        }
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _ = _viewModel.DisposeAsync().AsTask();
            _viewModel = null;
        }
    }
}
