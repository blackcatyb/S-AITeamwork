using System.Windows;
using AITeam.ViewModels;

namespace AITeam.Views;

public partial class TeamEditWindow : Window
{
    private readonly TeamEditViewModel _edit;

    public TeamEditWindow(TeamEditViewModel edit)
    {
        InitializeComponent();
        DataContext = _edit = edit;
    }

    private void Save(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Replan(object sender, RoutedEventArgs e)
    {
        _edit.WantsReplan = true;
        DialogResult = true;
    }
}
