using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Общий «Вход в EHOT»: используется на странице профиля и как карточка-заглушка
/// во вкладках «Чаты»/«Комнаты», когда пользователь ещё не вошёл.
/// </summary>
public sealed partial class EhotAuthViewModel : ObservableObject
{
    private readonly IEhotAccountService _ehot;
    private readonly IToastService _toasts;
    private readonly PresenceReporter _presence;

    public EhotAuthViewModel(IEhotAccountService ehot, IToastService toasts, PresenceReporter presence)
    {
        _ehot = ehot;
        _toasts = toasts;
        _presence = presence;
    }

    [ObservableProperty]
    private string _nick = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _authError = string.Empty;

    [ObservableProperty]
    private bool _isAuthBusy;

    [RelayCommand]
    private Task SignInAsync(CancellationToken ct) => AuthenticateAsync(isRegister: false, ct);

    [RelayCommand]
    private Task RegisterAsync(CancellationToken ct) => AuthenticateAsync(isRegister: true, ct);

    private async Task AuthenticateAsync(bool isRegister, CancellationToken ct)
    {
        AuthError = string.Empty;
        if (string.IsNullOrWhiteSpace(Nick) || string.IsNullOrEmpty(Password))
        {
            AuthError = "Введите ник и пароль.";
            return;
        }

        IsAuthBusy = true;
        try
        {
            var result = isRegister
                ? await _ehot.RegisterAsync(Nick, Password, ct).ConfigureAwait(true)
                : await _ehot.SignInAsync(Nick, Password, ct).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                AuthError = result.Message ?? "Не удалось выполнить операцию.";
                return;
            }

            Password = string.Empty;
            _toasts.Success(isRegister ? "Аккаунт создан" : "С возвращением",
                $"Вы в EHOT как {result.Value!.Nick}.");
            await _presence.RefreshAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            IsAuthBusy = false;
        }
    }
}
