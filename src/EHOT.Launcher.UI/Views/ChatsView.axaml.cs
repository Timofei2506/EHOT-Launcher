using Avalonia.Controls;
using Avalonia.Input;
using EHOT.Launcher.UI.ViewModels;

namespace EHOT.Launcher.UI.Views;

public partial class ChatsView : UserControl
{
    public ChatsView()
    {
        InitializeComponent();
    }

    private void OnDraftKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (DataContext is ChatsViewModel viewModel && viewModel.SendMessageCommand.CanExecute(null))
        {
            e.Handled = true;
            _ = viewModel.SendMessageCommand.ExecuteAsync(null);
        }
    }
}
