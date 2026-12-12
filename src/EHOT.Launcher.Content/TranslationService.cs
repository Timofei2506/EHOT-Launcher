using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Net;
using EHOT.Launcher.Core.Platform;

namespace EHOT.Launcher.Content;

/// <summary>
/// Перевод текста на русский. Официальные новости Mojang выходят только по-английски,
/// а читать их в русском лаунchiere хочется по-русски: переводим best-effort машинным
/// переводчиком, результат кэшируем на диске. Не получилось (офлайн, лимит) — возвращаем null,
/// вызывающий показывает оригинал.
/// </summary>
public interface ITranslationService
{
    Task<string?> TranslateToRussianAsync(string text, CancellationToken ct = default);
}

public sealed class TranslationService(IHttpService http, IAppPaths paths, ILogService log) : ITranslationService
{
    private const int ChunkLimit = 1400;
    private readonly Dictionary<string, string> _memory = new(StringComparer.Ordinal);

    public async Task<string?> TranslateToRussianAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (IsMostlyCyrillic(text))
        {
            return text;
        }

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..24];
        lock (_memory)
        {
            if (_memory.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        var disk = Path.Combine(paths.CacheDirectory, "translations-ru", key + ".txt");
        try
        {
            if (File.Exists(disk))
            {
                var fromDisk = await File.ReadAllTextAsync(disk, ct).ConfigureAwait(false);
                if (fromDisk.Length > 0)
                {
                    Remember(key, disk, fromDisk);
                    return fromDisk;
                }
            }
        }
        catch (Exception ex)
        {
            log.Write(LogLevel2.Debug, "Translate", $"Кэш перевода не читается: {ex.Message}");
        }

        try
        {
            var builder = new StringBuilder(text.Length);
            foreach (var chunk in Split(text))
            {
                ct.ThrowIfCancellationRequested();
                var piece = await TranslateChunkAsync(chunk, ct).ConfigureAwait(false);
                if (piece is null)
                {
                    return null; // любой непро переведённый кусок роняет весь перевод: половинчатый хуже оригинала
                }

                if (builder.Length > 0)
                {
                    builder.Append("\n\n");
                }

                builder.Append(piece);
            }

            var result = builder.ToString().Trim();
            if (result.Length == 0)
            {
                return null;
            }

            Remember(key, disk, result);
            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.Warn("Translate", $"Перевод недоступен, покажем оригинал: {ex.Message}");
            return null;
        }
    }

    private void Remember(string key, string diskPath, string value)
    {
        lock (_memory)
        {
            _memory[key] = value;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(diskPath)!);
            File.WriteAllText(diskPath, value);
        }
        catch (Exception ex)
        {
            log.Write(LogLevel2.Debug, "Translate", $"Кэш перевода не пишется: {ex.Message}");
        }
    }

    private async Task<string?> TranslateChunkAsync(string chunk, CancellationToken ct)
    {
        var url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=ru&dt=t&q="
            + Uri.EscapeDataString(chunk);
        var response = await http.GetStringAsync(new Uri(url), ct: ct).ConfigureAwait(false);
        if (!response.IsSuccess)
        {
            return null;
        }

        // Ответ gtx — массив вида [[["перевод","original",...],...],null,"en",...]: склеиваем первые элементы.
        using var doc = JsonDocument.Parse(response.Content);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0
            || doc.RootElement[0].ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var builder = new StringBuilder(chunk.Length);
        foreach (var segment in doc.RootElement[0].EnumerateArray())
        {
            if (segment.ValueKind == JsonValueKind.Array && segment.GetArrayLength() > 0
                && segment[0].ValueKind == JsonValueKind.String)
            {
                builder.Append(segment[0].GetString());
            }
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>Режем по границам абзацев: переводчик не должен рвать предложения посередине.</summary>
    internal static IReadOnlyList<string> Split(string text)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();

        foreach (var paragraph in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            if (paragraph.Length > ChunkLimit)
            {
                Flush();
                for (var i = 0; i < paragraph.Length; i += ChunkLimit)
                {
                    chunks.Add(paragraph[i..Math.Min(i + ChunkLimit, paragraph.Length)]);
                }

                continue;
            }

            if (current.Length + paragraph.Length + 2 > ChunkLimit)
            {
                Flush();
            }

            if (current.Length > 0)
            {
                current.Append("\n\n");
            }

            current.Append(paragraph);
        }

        Flush();
        return chunks;

        void Flush()
        {
            if (current.Length > 0)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }
        }
    }

    internal static bool IsMostlyCyrillic(string text)
    {
        var letters = 0;
        var cyrillic = 0;
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch))
            {
                continue;
            }

            letters++;
            if (ch is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё')
            {
                cyrillic++;
            }
        }

        return letters > 0 && cyrillic * 10 >= letters * 3;
    }
}
