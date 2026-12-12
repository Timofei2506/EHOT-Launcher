using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Network.Ice;
using Microsoft.Extensions.DependencyInjection;

namespace EHOT.Launcher.Network;

public sealed record LanWorld(string Motd, string Address, string AdvertisedPort, bool IsOpen);

/// <summary>
/// Обнаружение LAN-миров Minecraft: хост мира сам рассылает рекламу формата
/// "[MOTD]...[/MOTD][AD]port[/AD]" на multicast-группу 224.0.2.60:4445 примерно раз в 1,5 секунды.
/// Значит, правильный клиент — пассивный слушатель, вступивший в multicast-группу:
/// без JoinMulticastGroup реклама до сокета просто не доходит (раньше миры «не находились»).
/// </summary>
public interface ILanDiscoveryService
{
    Task<IReadOnlyList<LanWorld>> DiscoverAsync(TimeSpan window, CancellationToken ct = default);
}

public sealed class LanDiscoveryService(ILogService log) : ILanDiscoveryService
{
    private const int LanPort = 4445;
    private static readonly IPAddress MulticastGroup = IPAddress.Parse("224.0.2.60");

    public async Task<IReadOnlyList<LanWorld>> DiscoverAsync(TimeSpan window, CancellationToken ct = default)
    {
        var found = new Dictionary<string, LanWorld>(StringComparer.Ordinal);

        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, LanPort));

            // Вступаем в multicast-группу каждым подходящим интерфейсом: Wi-Fi, Ethernet, VPN —
            // на машинах с несколькими сетями реклама мира приходит только через один из них.
            foreach (var local in LocalAddresses())
            {
                try
                {
                    udp.JoinMulticastGroup(MulticastGroup, local);
                }
                catch (SocketException ex)
                {
                    log.Write(LogLevel2.Debug, "Network", $"Multicast join на {local} не удался: {ex.SocketErrorCode}");
                }
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(window);

            while (!timeout.IsCancellationRequested)
            {
                var result = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                var text = Encoding.UTF8.GetString(result.Buffer);
                var world = Parse(text, result.RemoteEndPoint.Address.ToString());
                if (world is not null)
                {
                    found[world.Address] = world;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // штатное завершение окна прослушивания
        }
        catch (SocketException ex)
        {
            log.Write(LogLevel2.Debug, "Network", $"LAN discovery недоступен: {ex.SocketErrorCode}");
        }
        catch (Exception ex)
        {
            log.Warn("Network", $"Ошибка обнаружения LAN: {ex.Message}");
        }

        return found.Values.ToArray();
    }

    private static IEnumerable<IPAddress> LocalAddresses()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            foreach (var uni in nic.GetIPProperties().UnicastAddresses)
            {
                if (uni.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    yield return uni.Address;
                }
            }
        }
    }

    public static LanWorld? Parse(string payload, string fallbackAddress)
    {
        var motdStart = payload.IndexOf("[MOTD]", StringComparison.Ordinal);
        var motdEnd = payload.IndexOf("[/MOTD]", StringComparison.Ordinal);
        var adStart = payload.IndexOf("[AD]", StringComparison.Ordinal);
        var adEnd = payload.IndexOf("[/AD]", StringComparison.Ordinal);

        if (motdStart < 0 || motdEnd < 0 || adStart < 0 || adEnd < 0 || adEnd <= adStart + 4)
        {
            return null;
        }

        var motd = payload[(motdStart + 6)..motdEnd];
        var port = payload[(adStart + 4)..adEnd];
        return new LanWorld(motd, $"{fallbackAddress}:{port}", port, true);
    }
}

public static class NetworkModule
{
    /// <summary>Регистрирует сетевые сервисы; INetworkAdapter должен быть зарегистрирован отдельно.</summary>
    public static Microsoft.Extensions.DependencyInjection.IServiceCollection AddEhotNetworkFactory(
        this Microsoft.Extensions.DependencyInjection.IServiceCollection services,
        RoomSessionOptions? options = null)
    {
        services.AddSingleton(options ?? new RoomSessionOptions());
        services.AddSingleton<IStunClient, Ice.StunClient>();
        services.AddSingleton<IControlPlaneClient, ControlPlaneClient>();
        services.AddSingleton<IRoomSession, RoomSession>();
        services.AddSingleton<ILanDiscoveryService, LanDiscoveryService>();
        return services;
    }
}
