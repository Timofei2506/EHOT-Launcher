using EHOT.Launcher.Core.Diagnostics;

namespace EHOT.Launcher.Core.Platform;

/// <summary>
/// Сбор характеристик ПК и окружения лаунчера — чтобы по отчёту пользователя было видно,
/// что чинить: слабое железо, нехватка места, неподходящая Java, масштаб экрана.
/// </summary>
public interface ISystemSpecsCollector
{
    /// <summary>
    /// Снимок характеристик. Best-effort и никогда не бросает: раздел, который прочитать не удалось,
    /// остаётся «не определён» — лаунчер из-за диагностики не падает и не тормозит.
    /// </summary>
    Task<SystemSpecsSnapshot> CollectAsync(CancellationToken ct = default);
}
