using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Clipcat.Services;

internal static class Program
{
    private static async Task Main()
    {
        var wifi = (IPAddress.Parse("192.0.2.10"), true, true, "wifi");
        var virtualBox = (IPAddress.Parse("198.51.100.1"), false, true, "virtualbox");
        var wsl = (IPAddress.Parse("203.0.113.1"), false, true, "wsl");
        var vpn = (IPAddress.Parse("10.8.0.2"), true, false, "vpn");
        var linkLocal = (IPAddress.Parse("169.254.1.1"), false, true, "apipa");
        Require(NetworkHelpers.SelectLocalIPv4(new[] { linkLocal, wsl }).Equals(wsl.Item1), "Prefer routable addresses");
        Require(NetworkHelpers.SelectLocalIPv4(new[] { linkLocal }).Equals(linkLocal.Item1), "Link-local fallback");
        var candidates = new[] { wifi, virtualBox, wsl, vpn };
        var permutations = Permute(candidates).ToArray();
        foreach (var order in permutations)
            Require(NetworkHelpers.SelectLocalIPv4(order).Equals(wifi.Item1), "LAN selection depends on adapter enumeration order");
        Require(NetworkHelpers.SelectLocalIPv4(Array.Empty<(IPAddress, bool, bool, string)>()).Equals(IPAddress.Loopback), "No-network fallback");
        Require(NetworkHelpers.SelectLocalIPv4(new[] { vpn }).Equals(vpn.Item1), "VPN-only fallback");
        Require(NetworkHelpers.SelectLocalIPv4(new[] { virtualBox, wifi }).Equals(wifi.Item1), "Wi-Fi connecting after virtual network");
        Console.WriteLine($"PASS: {permutations.Length} adapter-order permutations and offline/fallback cases");
        Console.WriteLine($"Selected current LAN: {NetworkHelpers.GetActiveLocalIPv4()}");
        await VerifyReceiver();
    }

    private static async Task VerifyReceiver()
    {
        var key = AesGcmCrypto.GenerateKey();
        var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new TcpImageServer(key, bytes => completion.TrySetResult(bytes), _ => {}, ex => completion.TrySetException(ex));
        server.Start(0);
        var next = NetworkHelpers.BindWithPortFallback(server.BoundAddress, server.BoundPort, out var alternate);
        alternate.Stop();
        Require(next != server.BoundPort, "Port fallback failed");
        var expected = new byte[] { 1, 2, 3, 4, 5 };
        using var client = new TcpClient();
        await client.ConnectAsync(server.BoundAddress, server.BoundPort);
        await Send(client, expected, key);
        Require((await completion.Task.WaitAsync(TimeSpan.FromSeconds(5))).SequenceEqual(expected), "Encrypted receiver output mismatch");
        Console.WriteLine("PASS: encrypted TCP payload received through selected LAN address");
    }

    private static async Task Send(TcpClient client, byte[] plain, byte[] key)
    {
        var encrypted = AesGcmCrypto.Encrypt(plain, key, out var nonce);
        var header = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(header, encrypted.Length);
        await client.GetStream().WriteAsync(header);
        await client.GetStream().WriteAsync(nonce);
        await client.GetStream().WriteAsync(encrypted);
    }

    private static IEnumerable<T[]> Permute<T>(T[] values)
    {
        if (values.Length == 0) { yield return Array.Empty<T>(); yield break; }
        for (var i = 0; i < values.Length; i++)
            foreach (var remainder in Permute(values.Where((_, index) => index != i).ToArray()))
                yield return new[] { values[i] }.Concat(remainder).ToArray();
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
