using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace ControlTime;

internal static class InternetTime
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    // SNTP can bootstrap even when a bad BIOS date prevents TLS certificate validation.
    public static async Task<DateTimeOffset?> Read(CancellationToken token)
    {
        var samples = await Task.WhenAll(Ntp("time.cloudflare.com", token),
            Ntp("time.google.com", token), Ntp("time.windows.com", token));
        var match = ScheduleClock.Consensus(samples);
        if (match.HasValue || token.IsCancellationRequested)
            return match;

        var dates = await Task.WhenAll(WebDate("https://www.microsoft.com/", token),
            WebDate("https://www.google.com/", token), WebDate("https://github.com/", token));
        return ScheduleClock.Consensus(dates);
    }

    private static async Task<DateTimeOffset?> WebDate(string url, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            return (int)response.StatusCode is >= 200 and < 400 ? response.Headers.Date : null;
        }
        catch (Exception) { return null; }
    }

    private static async Task<DateTimeOffset?> Ntp(string host, CancellationToken token)
    {
        try
        {
            var lookup = Dns.GetHostAddressesAsync(host);
            if (await Task.WhenAny(lookup, Task.Delay(3000, token)) != lookup) return null;
            var ip = (await lookup).First(a => a.AddressFamily == AddressFamily.InterNetwork);
            using var udp = new UdpClient();
            udp.Connect(ip, 123);
            var packet = new byte[48];
            packet[0] = 0x23;
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(packet, 40, 8);
            await udp.SendAsync(packet, packet.Length);
            var receive = udp.ReceiveAsync();
            if (await Task.WhenAny(receive, Task.Delay(3000, token)) != receive) return null;
            var reply = (await receive).Buffer;
            if (reply.Length < 48 || (reply[0] & 7) != 4 || (reply[0] >> 6) == 3 || reply[1] is 0 or > 15)
                return null;
            for (int i = 0; i < 8; i++)
                if (reply[24 + i] != packet[40 + i]) return null;

            long seconds = (long)reply[40] << 24 | (long)reply[41] << 16 | (long)reply[42] << 8 | reply[43];
            if (seconds < 0x80000000L) seconds += 1L << 32; // NTP era rollover in 2036.
            return new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(seconds);
        }
        catch (Exception) { return null; }
    }
}
