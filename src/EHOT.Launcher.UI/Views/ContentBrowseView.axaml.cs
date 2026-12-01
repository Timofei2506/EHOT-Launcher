using Avalonia.Controls;
using Avalonia.Input;
using EHOT.Launcher.UI.ViewModels;

namespace EHOT.Launcher.UI.Views;

public partial class ContentBrowseView : UserControl
{
    public ContentBrowseView() => InitializeComponent();

    // Enter в строке поиска запускает поиск сразу, без ожидания паузы живого поиска.
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (DataContext is ContentBrowseViewModel viewModel && viewModel.SearchCommand.CanExecute(null))
        {
            e.Handled = true;
            _ = viewModel.SearchCommand.ExecuteAsync(null);
        }
    }
}
