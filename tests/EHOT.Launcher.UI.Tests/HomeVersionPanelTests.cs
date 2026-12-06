using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EHOT.Launcher.Game.Minecraft;
using EHOT.Launcher.UI.Services;
using EHOT.Launcher.UI.ViewModels;
using EHOT.Launcher.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

/// <summary>
/// Регрессия «выпадающий список версий не нажимается»: загрузка данных главного экрана
/// включала модальный оверлей <c>IsBusy</c>, который лежит поверх панели версий и съедал клики.
/// Теперь оверлей — только на время запуска игры, а загрузка данных идёт в фоне (<c>IsLoadingHome</c>).
/// </summary>
public sealed class HomeVersionPanelTests
{
    [AvaloniaFact]
    public void HomeDataLoad_DoesNotTurnOnModalOverlay()
    {
        var services = AppBootstrap.BuildServiceProvider();
        var main = services.GetRequiredService<MainWindowViewModel>();

        var window = new MainWindow { DataContext = main };
        window.Show();

        Assert.True(WaitUntil(() => !main.IsBusy, TimeSpan.FromSeconds(30)),
            "Оболочка не завершила стартовую инициализацию.");

        var home = Assert.IsType<HomeViewModel>(main.CurrentPage);

        // Крутим диспетчер, пока идёт фоновая загрузка главного экрана, и следим за оверлеем.
        var overlayWasOn = false;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(25);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (home.IsBusy)
            {
                overlayWasOn = true;
            }

            var finished = !home.IsLoadingHome && (home.VersionRows.Count > 0 || home.HasVersionsError);
            if (finished)
            {
                break;
            }

            Thread.Sleep(20);
        }

        Assert.False(overlayWasOn,
            "Во время загрузки данных главного экрана включился модальный оверлей — список версий под ним не нажимается.");

        window.Close();
    }

    [AvaloniaFact]
    public void VersionPanel_IsNotInsideLaunchOverlay_AndOpensOnTop()
    {
        var services = AppBootstrap.BuildServiceProvider();
        var home = services.GetRequiredService<HomeViewModel>();

        var view = new HomeView { DataContext = home };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        window.Show();
        Pump(TimeSpan.FromSeconds(1));

        home.OpenVersionPanelCommand.Execute(null);
        Assert.True(WaitUntil(() => home.IsVersionPanelOpen, TimeSpan.FromSeconds(5)),
            "Панель выбора версий не открылась.");
        Pump(TimeSpan.FromSeconds(0.5));
        window.UpdateLayout();

        var panel = view.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "VersionPanel");
        Assert.NotNull(panel);

        // Оверлей запуска — Grid с подписью «Запуск Minecraft…». Панель версий не должна быть внутри него:
        // иначе он накрывает список и клики до версий не доходят.
        var launchText = view.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(t => t.Text == "Запуск Minecraft…");
        Assert.NotNull(launchText);

        var overlay = launchText!.GetVisualAncestors().OfType<Grid>().FirstOrDefault();
        Assert.NotNull(overlay);
        Assert.False(overlay!.GetVisualDescendants().Contains(panel!),
            "Панель версий оказалась внутри оверлея запуска — клики будет съедать оверлей.");

        // Открытая панель видна и имеет размер, а оверлей запуска в этот момент выключен.
        Assert.True(panel!.IsVisible);
        Assert.True(panel.Bounds.Width > 100 && panel.Bounds.Height > 100,
            $"Панель версий не уложена: {panel.Bounds}");
        Assert.False(home.IsBusy, "Оверлей запуска включён, хотя игра не запускается.");

        window.Close();
    }

    [AvaloniaFact]
    public void SelectVersion_ClosesPanelAndSetsSelection()
    {
        var services = AppBootstrap.BuildServiceProvider();
        var home = services.GetRequiredService<HomeViewModel>();

        home.OpenVersionPanelCommand.Execute(null);
        Assert.True(home.IsVersionPanelOpen);

        var choice = new VersionChoice(new VersionSummary
        {
            Id = "1.21.4",
            Type = "release",
            Url = "https://example.invalid/1.21.4.json",
            Time = DateTimeOffset.UtcNow,
            ReleaseTime = DateTimeOffset.UtcNow
        });

        home.SelectVersionCommand.Execute(choice);

        Assert.False(home.IsVersionPanelOpen, "После выбора версии панель должна закрываться.");
        Assert.NotNull(home.SelectedVersion);
        Assert.Equal("1.21.4", home.SelectedVersion!.Id);
    }

    private static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        Dispatcher.UIThread.RunJobs();
        return condition();
    }

    private static void Pump(TimeSpan duration)
    {
        var deadline = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }

        Dispatcher.UIThread.RunJobs();
    }
}
