using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace TickScope.Core.Audio;

/// <summary>
/// One reading of true (internet) time against this computer's high-resolution timer.
/// </summary>
/// <param name="Timestamp">Stopwatch timestamp halfway between sending the request and receiving the reply.</param>
/// <param name="TrueSeconds">Server time at that moment, seconds since 1900 (NTP era 0).</param>
/// <param name="UncertaintySeconds">Half the network round trip: the most the reading can be off by.</param>
public sealed record TimeReference(long Timestamp, double TrueSeconds, double UncertaintySeconds);

/// <summary>
/// Minimal SNTP client (RFC 4330). Readings are tied to <see cref="Stopwatch"/> rather than the
/// system clock, so Windows adjusting its clock during a calibration cannot affect it.
/// </summary>
public static class Sntp
{
    public static readonly string[] Servers = ["time.cloudflare.com", "pool.ntp.org", "time.windows.com"];

    /// <summary>Resolves the first server that answers; the same address is then used throughout a calibration.</summary>
    public static async Task<IPEndPoint> FindServerAsync(CancellationToken ct) => (await FindNamedServerAsync(ct)).Server;

    /// <summary>As <see cref="FindServerAsync"/>, with the name it was found under.</summary>
    public static async Task<(IPEndPoint Server, string Host)> FindNamedServerAsync(CancellationToken ct)
    {
        Exception? last = null;
        foreach (string host in Servers)
        {
            try
            {
                foreach (var address in await Dns.GetHostAddressesAsync(host, ct))
                {
                    if (address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var server = new IPEndPoint(address, 123);
                    await QueryAsync(server, ct);
                    return (server, host);
                }
            }
            catch (Exception ex) when (ex is SocketException or TimeoutException)
            {
                last = ex;
            }
        }
        throw new TimeoutException("No internet time server answered" + (last != null ? $" ({last.Message})." : "."), last);
    }

    /// <summary>The best (shortest round trip) of several queries.</summary>
    public static async Task<TimeReference> BestOfAsync(IPEndPoint server, int queries, CancellationToken ct)
    {
        TimeReference? best = null;
        Exception? last = null;
        for (int i = 0; i < queries; i++)
        {
            try
            {
                var r = await QueryAsync(server, ct);
                if (best == null || r.UncertaintySeconds < best.UncertaintySeconds) best = r;
            }
            catch (Exception ex) when (ex is SocketException or TimeoutException)
            {
                last = ex;
            }
            await Task.Delay(250, ct);
        }
        return best ?? throw new TimeoutException("The time server did not answer.", last);
    }

    public static async Task<TimeReference> QueryAsync(IPEndPoint server, CancellationToken ct)
    {
        using var udp = new UdpClient(server.AddressFamily);
        var request = new byte[48];
        request[0] = 0x23; // leap indicator 0, version 4, mode 3 (client)

        long sent = Stopwatch.GetTimestamp();
        await udp.SendAsync(request, server, ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        UdpReceiveResult reply;
        try
        {
            reply = await udp.ReceiveAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The time server did not answer.");
        }
        long received = Stopwatch.GetTimestamp();

        var b = reply.Buffer;
        if (b.Length < 48 || (b[0] & 0x07) != 4 || b[1] == 0) throw new TimeoutException("The time server sent an unusable reply.");
        double serverReceive = ReadTimestamp(b, 32), serverTransmit = ReadTimestamp(b, 40);

        double roundTrip = (received - sent) / (double)Stopwatch.Frequency - (serverTransmit - serverReceive);
        return new TimeReference(sent + (received - sent) / 2, (serverReceive + serverTransmit) / 2, Math.Max(roundTrip, 0) / 2);
    }

    private static double ReadTimestamp(byte[] b, int offset)
    {
        uint seconds = (uint)(b[offset] << 24 | b[offset + 1] << 16 | b[offset + 2] << 8 | b[offset + 3]);
        uint fraction = (uint)(b[offset + 4] << 24 | b[offset + 5] << 16 | b[offset + 6] << 8 | b[offset + 7]);
        return seconds + fraction / 4294967296.0;
    }
}
