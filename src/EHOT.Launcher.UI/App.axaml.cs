using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Storage;
using EHOT.Launcher.UI.Services;
using EHOT.Launcher.UI.ViewModels;
using EHOT.Launcher.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EHOT.Launcher.UI;

public partial class App : Application
{
    private IServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 2.0: сначала сплэш с прогрессом, затем основное окно по стадиям подготовки.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Show();

            Dispatcher.UIThread.Post(() => _ = BootAsync(desktop, splash), DispatcherPriority.Loaded);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task BootAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash)
    {
        try
        {
            splash.Report(0.10, "Инициализация сервисов…");
            await Dispatcher.Yield(DispatcherPriority.Background);
            _services = AppBootstrap.BuildServiceProvider();
            var logProvider = _services.GetRequiredService<ILoggerFactory>();

            splash.Report(0.32, "Проверяю данные и переезды…");
            await Dispatcher.Yield(DispatcherPriority.Background);

            // Одноразовый переезд старой структуры папок (instances\instances\… → game\ + profiles\).
            // Никогда не должен ронять запуск лаунчера.
            try
            {
                var migration = await EHOT.Launcher.Game.Profiles.DataLayoutMigrator.RunAsync(
                    _services.GetRequiredService<IAppPaths>(),
                    _services.GetRequiredService<ISettingsRepository>(),
                    _services.GetRequiredService<IProfileRepository>(),
                    _services.GetRequiredService<Core.Diagnostics.ILogService>()).ConfigureAwait(true);
                if (migration.Ran)
                {
                    logProvider.CreateLogger("Migration").LogInformation("Переезд данных: {Note}", migration.Note);
                }
            }
            catch (Exception ex)
            {
                logProvider.CreateLogger("Migration").LogError(ex, "Авто-переезд папки данных не удался");
            }

            splash.Report(0.55, "Готовлю профили и настройки…");
            await Dispatcher.Yield(DispatcherPriority.Background);
            var viewModel = _services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = viewModel };

            splash.Report(0.72, "Проверяю сеть и сессию…");
            // Оффлайн-детект с жёстким потолком: без сети не висим, уходим в оффлайн-режим.
            var offline = _services.GetRequiredService<IOfflineState>();
            var probe = offline.ProbeAsync();
            var capped = await Task.WhenAny(probe, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(true);
            if (capped == probe)
            {
                await probe.ConfigureAwait(true);
            }

            splash.Report(0.88, "Почти готово…");
            await Dispatcher.Yield(DispatcherPriority.Background);

            // --- Ссылки ehot://… и файлы .mrpack -----------------------
            // Аргументы приходят из установщика/браузера/ярлыка. Если лаунчер уже запущен,
            // второй экземпляр передаёт ссылку первому и завершается (одно окно — один лаунчер).
            var router = _services.GetRequiredService<DeepLinkRouter>();
            var args = DeepLinkRouter.StartupArguments;

            var alreadyRunning = args.Count > 0
                                 && await DeepLinkRouter.TryForwardToRunningInstanceAsync(args[0]).ConfigureAwait(true);
            if (alreadyRunning)
            {
                logProvider.CreateLogger("UI").LogInformation("Ссылка передана запущенному экземпляру, выход");
                splash.Close();
                desktop.Shutdown();
                return;
            }

            // Окно-компаньон подписывается на запуски игры с момента создания.
            _services.GetRequiredService<GameCompanionService>();

            router.StartListening();
            foreach (var argument in args)
            {
                _ = router.HandleAsync(argument);
            }

            desktop.Exit += (_, _) => router.Dispose();
            desktop.Exit += (_, _) => (_services as IDisposable)?.Dispose();

            desktop.MainWindow = window;
            window.Show();
            splash.Report(1.0, "Готово!");
            await Task.Delay(260).ConfigureAwait(true);
            splash.Close();
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

            logProvider.CreateLogger("UI").LogInformation("EHOT Launcher запущен");
        }
        catch (Exception ex)
        {
            // Сплэш не должен становиться причиной «чёрного экрана»: падаем честно в лог и всё равно открываем окно.
            try
            {
                _services?.GetRequiredService<Core.Diagnostics.ILogService>().Error("Boot", ex.ToString());
            }
            catch
            {
                // лог недоступен — ничего не поделать
            }

            splash.Close();
            throw;
        }
    }
}
