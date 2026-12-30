using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace Clipcat.Services;

public sealed class TcpImageServer : IAsyncDisposable
{
    private readonly byte[] _key;
    private readonly Action<byte[]> _onImageReceived;
    private readonly Action<string> _onClientSeen;
    private readonly Action<Exception> _onError;

    private CancellationTokenSource? _cts;
    private TcpListener? _listener;
    private Task? _acceptLoopTask;

    public IPAddress BoundAddress { get; private set; } = IPAddress.Loopback;
    public int BoundPort { get; private set; }

    public TcpImageServer(byte[] key, Action<byte[]> onImageReceived, Action<string> onClientSeen, Action<Exception> onError)
    {
        _key = key;
        _onImageReceived = onImageReceived;
        _onClientSeen = onClientSeen;
        _onError = onError;
    }

    public void Start(int startPort) => Start(startPort, NetworkHelpers.GetActiveLocalIPv4());

    internal void Start(int startPort, IPAddress address)
    {
        BoundAddress = address;
        BoundPort = NetworkHelpers.BindWithPortFallback(BoundAddress, startPort, out var listener);
        _listener = listener;
        _cts = new CancellationTokenSource();
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        if (_listener is null)
        {
            return;
        }

        while (!token.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await _listener.AcceptTcpClientAsync(token);
                _ = Task.Run(() => HandleClientAsync(client, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                client?.Dispose();
                _onError(ex);
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 3000;

                if (client.Client.RemoteEndPoint is IPEndPoint remote)
                {
                    _onClientSeen(remote.Address.ToString());
                }

                using var network = client.GetStream();

                var sizeBytes = new byte[4];
                await ReadExactlyAsync(network, sizeBytes, token);

                var payloadSize = BinaryPrimitives.ReadInt32BigEndian(sizeBytes);
                if (payloadSize <= 0 || payloadSize > 64 * 1024 * 1024)
                {
                    throw new InvalidDataException("Invalid payload size.");
                }

                var nonce = new byte[AesGcmCrypto.NonceSizeBytes];
                await ReadExactlyAsync(network, nonce, token);

                var encryptedPayload = new byte[payloadSize];
                await ReadExactlyAsync(network, encryptedPayload, token);

                var plainImageBytes = AesGcmCrypto.Decrypt(encryptedPayload, nonce, _key);
                _onImageReceived(plainImageBytes);
            }
            catch (OperationCanceledException)
            {
                // expected during shutdown
            }
            catch (Exception ex)
            {
                _onError(ex);
            }
        }
    }

    private static async Task ReadExactlyAsync(NetworkStream stream, byte[] buffer, CancellationToken token)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), token);
            if (read == 0)
            {
                throw new EndOfStreamException("Connection closed before full payload was received.");
            }

            offset += read;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // no-op
        }

        _listener?.Stop();

        if (_acceptLoopTask is not null)
        {
            try
            {
                await _acceptLoopTask;
            }
            catch
            {
                // no-op
            }
        }

        _cts?.Dispose();
    }
}
