using System.Collections.ObjectModel;
using System.Net;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Content;
using EHOT.Launcher.Core.Models;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Официальные новости Minecraft Java Edition + читалка статьи внутри лаунчера.
/// Источник (launchercontent.mojang.com) публикует только английский текст, поэтому
/// статью переводим на русский best-effort: не вышло (офлайн/лимит) — показываем оригинал
/// и честно пишем об этом.
/// </summary>
public sealed partial class NewsViewModel : ViewModelBase
{
    private readonly IMinecraftNewsService _news;
    private readonly ITranslationService _translate;
    private IReadOnlyList<NewsCardViewModel> _all = [];
    private string _englishTitle = string.Empty;
    private string _englishBody = string.Empty;

    public NewsViewModel(IMinecraftNewsService news, ITranslationService translate)
    {
        _news = news;
        _translate = translate;
    }

    public ObservableCollection<NewsCardViewModel> Items { get; } = [];

    /// <summary>Первая новость — крупная карточка с обложкой (концепт).</summary>
    [ObservableProperty]
    private NewsCardViewModel? _featuredItem;

    /// <summary>Остальные новости — плитки правого рельса (концепт).</summary>
    public ObservableCollection<NewsCardViewModel> RestItems { get; } = [];
    public ObservableCollection<string> Tabs { get; } = ["Все", "Обновления", "Снапшоты"];

    [ObservableProperty]
    private string _selectedTab = "Все";

    [ObservableProperty]
    private NewsCardViewModel? _selectedArticle;

    [ObservableProperty]
    private bool _isArticleOpen;

    [ObservableProperty]
    private bool _isArticleLoading;

    [ObservableProperty]
    private string _articleTitle = string.Empty;

    [ObservableProperty]
    private string _articleMeta = string.Empty;

    [ObservableProperty]
    private string _articleImageUrl = string.Empty;

    [ObservableProperty]
    private string _articleBody = string.Empty;

    [ObservableProperty]
    private string _articleLink = string.Empty;

    [ObservableProperty]
    private string _translationNote = string.Empty;

    /// <summary>Показывать статью по-русски (перевод машинный, оригинал всегда доступен кнопкой).</summary>
    [ObservableProperty]
    private bool _isRussian = true;

    [ObservableProperty]
    private bool _hasItems;

    public override async Task OnNavigatedToAsync(CancellationToken ct = default) => await RefreshAsync(ct).ConfigureAwait(true);

    partial void OnSelectedTabChanged(string value)
    {
        _ = value;
        ApplyFilter();
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken ct = default)
    {
        IsBusy = true;
        try
        {
            var items = await _news.GetLatestAsync(30, ct).ConfigureAwait(true);
            _all = items.Select(i => new NewsCardViewModel(i)).ToArray();
            ApplyFilter();
            _ = TranslateCardTitlesAsync(ct);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Заголовки карточек переводим в фоне по одному: список сразу виден по-английски,
    /// а через секунды карточки «переодеваются» в русский. Ошибка перевода не ломает список.
    /// </summary>
    private async Task TranslateCardTitlesAsync(CancellationToken ct)
    {
        if (!IsRussian)
        {
            return;
        }

        foreach (var card in _all.Take(15))
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            try
            {
                var translated = await _translate.TranslateToRussianAsync(card.Title, ct).ConfigureAwait(true);
                if (translated is not null && !string.Equals(translated, card.Title, StringComparison.Ordinal))
                {
                    Dispatcher.UIThread.Post(() => card.DisplayTitle = translated);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // одна карточка без перевода лучше, чем список без карточек
            }
        }
    }

    private void ApplyFilter()
    {
        Items.Clear();
        IEnumerable<NewsCardViewModel> filtered = SelectedTab switch
        {
            "Обновления" => _all.Where(i => i.Kind == NewsKind.Release),
            "Снапшоты" => _all.Where(i => i.Kind == NewsKind.Snapshot),
            _ => _all
        };

        foreach (var item in filtered)
        {
            Items.Add(item);
        }

        HasItems = Items.Count > 0;
        FeaturedItem = Items.FirstOrDefault();
        RestItems.Clear();
        foreach (var item in Items.Skip(1))
        {
            RestItems.Add(item);
        }
    }

    [RelayCommand]
    private void SetTab(string? tab)
    {
        if (tab is not null)
        {
            SelectedTab = tab;
        }
    }

    [RelayCommand]
    private async Task OpenArticleAsync(NewsCardViewModel? item)
    {
        item ??= SelectedArticle;
        if (item is null)
        {
            return;
        }

        SelectedArticle = item;
        IsArticleOpen = true;
        IsArticleLoading = true;
        ArticleMeta = item.Meta;
        ArticleImageUrl = item.ImageUrl;
        ArticleTitle = item.DisplayTitle;
        ArticleBody = "Загружаем статью…";
        TranslationNote = string.Empty;
        ArticleLink = $"https://www.minecraft.net/en-us/article/{item.Id}";

        try
        {
            var article = await _news.GetArticleAsync(item.ContentPath).ConfigureAwait(true);
            if (article is null)
            {
                _englishTitle = item.Title;
                _englishBody = string.Empty;
                ArticleTitle = item.DisplayTitle;
                ArticleBody = "Официальный текст статьи не загрузился. Откройте оригинал по кнопке ниже.";
                return;
            }

            _englishTitle = article.Title;
            _englishBody = StripHtml(article.BodyHtml);
            await RenderArticleAsync().ConfigureAwait(true);
        }
        finally
        {
            IsArticleLoading = false;
        }
    }

    /// <summary>Переключатель RU/EN в читалке: язык применяем к уже открытой статье без повторного запроса.</summary>
    [RelayCommand]
    private async Task ToggleLanguageAsync()
    {
        IsRussian = !IsRussian;
        if (IsArticleOpen && _englishBody.Length > 0)
        {
            IsArticleLoading = true;
            try
            {
                await RenderArticleAsync().ConfigureAwait(true);
            }
            finally
            {
                IsArticleLoading = false;
            }
        }
    }

    private async Task RenderArticleAsync()
    {
        if (!IsRussian)
        {
            ArticleTitle = _englishTitle;
            ArticleBody = _englishBody;
            TranslationNote = "Оригинал Mojang на английском.";
            return;
        }

        var titleTask = _translate.TranslateToRussianAsync(_englishTitle);
        var bodyTask = _translate.TranslateToRussianAsync(_englishBody);
        await Task.WhenAll(titleTask, bodyTask).ConfigureAwait(true);

        var title = titleTask.Result;
        var body = bodyTask.Result;

        ArticleTitle = title ?? _englishTitle;
        ArticleBody = body ?? _englishBody;
        TranslationNote = body is null
            ? "Перевод сейчас недоступен (нет сети или лимит) — показан оригинал Mojang."
            : "Переведено автоматически с английского; оригинал — по кнопке ниже.";
    }

    [RelayCommand]
    private void CloseArticle() => IsArticleOpen = false;

    [RelayCommand]
    private void OpenOriginal()
    {
        if (string.IsNullOrWhiteSpace(ArticleLink))
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ArticleLink) { UseShellExecute = true })?.Dispose();
        }
        catch
        {
            // Ссылка показана на экране — пользователь сможет открыть её вручную.
        }
    }

    private static string StripHtml(string html)
    {
        var text = html
            .Replace("</li>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<li>", "• ", StringComparison.OrdinalIgnoreCase)
            .Replace("</p>", "\n\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</h1>", "\n\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</h2>", "\n\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</h3>", "\n\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br />", "\n", StringComparison.OrdinalIgnoreCase);

        text = Regex.Replace(text, "<[^>]+>", string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "[ \t]+\n", "\n");
        return Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
    }
}

public enum NewsKind
{
    Release,
    Snapshot,
    Other
}

public sealed partial class NewsCardViewModel : ObservableObject
{
    public NewsCardViewModel(NewsItem item)
    {
        Item = item;
        DisplayTitle = item.Title;
    }

    public NewsItem Item { get; }
    public string Id => Item.Id;
    public string Title => Item.Title;

    /// <summary>Заголовок для показа: сначала английский, фоном подменяется переводом.</summary>
    [ObservableProperty]
    private string _displayTitle;

    public string Version => Item.Version;
    public string ContentPath => Item.ContentPath;
    public string ImageUrl => Item.ImageUrl;
    public bool HasImage => !string.IsNullOrWhiteSpace(ImageUrl);
    public string DateLabel => Item.Date.ToLocalTime().ToString("dd.MM.yyyy");
    public NewsKind Kind => string.Equals(Item.Type, "snapshot", StringComparison.OrdinalIgnoreCase) ? NewsKind.Snapshot
        : string.Equals(Item.Type, "release", StringComparison.OrdinalIgnoreCase) ? NewsKind.Release
        : NewsKind.Other;
    public string TypeLabel => Kind switch
    {
        NewsKind.Snapshot => "Снапшот",
        NewsKind.Release => "Обновление",
        _ => Item.Type
    };
    public string Meta => $"{TypeLabel} · {DateLabel}";
    public bool HasVersion => !string.IsNullOrWhiteSpace(Version);
}
