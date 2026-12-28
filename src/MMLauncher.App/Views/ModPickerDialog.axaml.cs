using Avalonia.Controls;
using Avalonia.Interactivity;
using MMLauncher.App.ViewModels;

namespace MMLauncher.App.Views;

public partial class ModPickerDialog : Window
{
    public ModPickerDialog()
    {
        InitializeComponent();
        Opened += (_, _) => SearchBox.Focus();
    }

    private void OnAdd(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ModPickerViewModel vm) vm.Confirm();
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
