using Avalonia.Controls;
using Avalonia.Input;
using EHOT.Launcher.UI.ViewModels;

namespace EHOT.Launcher.UI.Views;

public partial class EhotView : UserControl
{
    public EhotView()
    {
        InitializeComponent();
    }

    private void OnDraftKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (DataContext is EhotViewModel viewModel && viewModel.SendMessageCommand.CanExecute(null))
        {
            e.Handled = true;
            _ = viewModel.SendMessageCommand.ExecuteAsync(null);
        }
    }
}
