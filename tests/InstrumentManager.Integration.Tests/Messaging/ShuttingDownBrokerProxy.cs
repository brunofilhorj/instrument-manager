using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Fica entre o cliente e o broker de teste. Com <see cref="HidesBrokers"/>, a resposta de Metadata sai sem nenhum
/// broker, como a de um broker único que está desligando. Limita Metadata e FindCoordinator a versões de formato
/// simples e troca nelas a porta do broker pela do proxy, para que o cliente nunca o contorne.
/// </summary>
internal sealed class ShuttingDownBrokerProxy : IDisposable
{
    private const short MetadataKey = 3;
    private const short FindCoordinatorKey = 10;
    private const short ApiVersionsKey = 18;
    private const short MetadataVersion = 4;
    private const byte UnsupportedVersion = 35;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _brokerHost;
    private readonly int _brokerPort;

    public ShuttingDownBrokerProxy(string bootstrapServers)
    {
        var address = new Uri(bootstrapServers.Contains("://", StringComparison.Ordinal) ? bootstrapServers : "kafka://" + bootstrapServers);
        _brokerHost = address.Host;
        _brokerPort = address.Port;
        _listener.Start();
        _ = AcceptAsync();
    }

    public bool HidesBrokers { get; set; }

    public string BootstrapServers => $"127.0.0.1:{Port}";

    private int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
                _ = RelayAsync(await _listener.AcceptTcpClientAsync(_stop.Token));
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // O teste terminou.
        }
    }

    private async Task RelayAsync(TcpClient client)
    {
        using var _ = client;
        using var broker = new TcpClient();
        var pending = new ConcurrentDictionary<int, short>();
        try
        {
            await broker.ConnectAsync(_brokerHost, _brokerPort, _stop.Token);
            await Task.WhenAny(
                RelayRequestsAsync(client.GetStream(), broker.GetStream(), pending),
                RelayResponsesAsync(broker.GetStream(), client.GetStream(), pending));
        }
        catch (Exception exception) when (IsDisconnect(exception))
        {
            // Um dos lados fechou a conexão: o cliente abre outra quando precisar.
        }
    }

    private async Task RelayRequestsAsync(NetworkStream client, NetworkStream broker, ConcurrentDictionary<int, short> pending)
    {
        while (true)
        {
            var request = await ReadFrameAsync(client);
            var apiKey = BinaryPrimitives.ReadInt16BigEndian(request);
            var apiVersion = BinaryPrimitives.ReadInt16BigEndian(request.AsSpan(2));
            if (apiKey == ApiVersionsKey && apiVersion > 0)
            {
                // O cliente repete o pedido na versão 0, que o proxy sabe reescrever.
                await WriteFrameAsync(client, UnsupportedApiVersions(request.AsSpan(4, 4)));
                continue;
            }

            pending[BinaryPrimitives.ReadInt32BigEndian(request.AsSpan(4))] = apiKey;
            await WriteFrameAsync(broker, request);
        }
    }

    private async Task RelayResponsesAsync(NetworkStream broker, NetworkStream client, ConcurrentDictionary<int, short> pending)
    {
        while (true)
        {
            var response = await ReadFrameAsync(broker);
            pending.TryRemove(BinaryPrimitives.ReadInt32BigEndian(response), out var apiKey);
            await WriteFrameAsync(client, apiKey switch
            {
                ApiVersionsKey => LimitVersions(response),
                MetadataKey => RewriteMetadata(response),
                FindCoordinatorKey => RewriteCoordinator(response),
                _ => response,
            });
        }
    }

    private static byte[] UnsupportedApiVersions(ReadOnlySpan<byte> correlationId) =>
        [.. correlationId, 0, UnsupportedVersion, 0, 0, 0, 1, 0, (byte)ApiVersionsKey, 0, 0, 0, 0];

    /// <summary>ApiVersions v0: correlação, erro e uma lista de chave, versão mínima e máxima.</summary>
    private static byte[] LimitVersions(byte[] response)
    {
        var count = BinaryPrimitives.ReadInt32BigEndian(response.AsSpan(6));
        for (var entry = response.AsMemory(10, count * 6); entry.Length > 0; entry = entry[6..])
        {
            var key = BinaryPrimitives.ReadInt16BigEndian(entry.Span);
            if (key is MetadataKey or FindCoordinatorKey)
                BinaryPrimitives.WriteInt16BigEndian(entry.Span[4..], key == MetadataKey ? MetadataVersion : (short)0);
        }

        return response;
    }

    /// <summary>Metadata v4: correlação, throttle e a lista de brokers (id, host, porta e rack), seguida do resto.</summary>
    private byte[] RewriteMetadata(byte[] response)
    {
        const int brokersAt = 8;
        var offset = brokersAt + 4;
        for (var remaining = BinaryPrimitives.ReadInt32BigEndian(response.AsSpan(brokersAt)); remaining > 0; remaining--)
        {
            offset = SkipString(response, offset + 4);
            BinaryPrimitives.WriteInt32BigEndian(response.AsSpan(offset), Port);
            offset = SkipString(response, offset + 4);
        }

        return HidesBrokers ? [.. response[..brokersAt], 0, 0, 0, 0, .. response[offset..]] : response;
    }

    /// <summary>FindCoordinator v0: correlação, erro, id, host e porta.</summary>
    private byte[] RewriteCoordinator(byte[] response)
    {
        var portAt = SkipString(response, 10);
        if (BinaryPrimitives.ReadInt16BigEndian(response.AsSpan(4)) == 0)
            BinaryPrimitives.WriteInt32BigEndian(response.AsSpan(portAt), Port);
        return response;
    }

    private static int SkipString(byte[] frame, int offset) =>
        offset + 2 + Math.Max((short)0, BinaryPrimitives.ReadInt16BigEndian(frame.AsSpan(offset)));

    private async Task<byte[]> ReadFrameAsync(NetworkStream stream)
    {
        var size = new byte[4];
        await stream.ReadExactlyAsync(size, _stop.Token);
        var frame = new byte[BinaryPrimitives.ReadInt32BigEndian(size)];
        await stream.ReadExactlyAsync(frame, _stop.Token);
        return frame;
    }

    private async Task WriteFrameAsync(NetworkStream stream, byte[] frame)
    {
        var sized = new byte[frame.Length + 4];
        BinaryPrimitives.WriteInt32BigEndian(sized, frame.Length);
        frame.CopyTo(sized, 4);
        await stream.WriteAsync(sized, _stop.Token);
    }

    private static bool IsDisconnect(Exception exception) =>
        exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException;
}
