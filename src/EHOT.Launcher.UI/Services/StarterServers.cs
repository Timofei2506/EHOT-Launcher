namespace EHOT.Launcher.UI.Services;

/// <summary>Курируемый список стартовых серверов (показывается во вкладке «Рекомендуемые»,
/// опрашивается живым Server List Ping — онлайн и иконка всегда актуальные).</summary>
public sealed record StarterServer(string Name, string Host, int Port, string Kind);

public static class StarterServers
{
    public static IReadOnlyList<StarterServer> All { get; } =
    [
        new StarterServer("MineBlaze", "mineblaze.ru", 25565, "Выживание"),
        new StarterServer("VimeWorld", "vimeworld.net", 25565, "Мини-игры"),
        new StarterServer("ReallyWorld", "reallyworld.ru", 25565, "Выживание")
    ];
}
