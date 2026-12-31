using System.Net;
using System.Net.Sockets;

namespace Resurgency.Net;

/// <summary>
/// A poor connection for testing: passes UDP between clients and a server, late and with some packets lost.
/// </summary>
public sealed class BadLine : IDisposable
{
    readonly UdpClient _front;
    readonly Dictionary<IPEndPoint, UdpClient> _backs = [];
    readonly IPEndPoint _server;
    readonly CancellationTokenSource _stop = new();
    readonly int _oneWayMs, _jitterMs;
    readonly double _loss;
    readonly Random _random = new(5);

    public int Port => ((IPEndPoint)_front.Client.LocalEndPoint!).Port;
    public int Passed, Lost;

    public BadLine(int serverPort, int oneWayMs, int jitterMs, double loss, IPEndPoint? listen = null)
    {
        _front = new(listen ?? new IPEndPoint(IPAddress.Loopback, 0));
        (_server, _oneWayMs, _jitterMs, _loss) = (new(IPAddress.Loopback, serverPort), oneWayMs, jitterMs, loss);
        _ = Forward(_front, async (data, from) =>
        {
            UdpClient? back;
            lock (_backs)
                if (!_backs.TryGetValue(from, out back))
                {
                    _backs[from] = back = new(new IPEndPoint(IPAddress.Loopback, 0));
                    _ = Forward(back, (reply, _) => _front.SendAsync(reply, from).AsTask());
                }
            await back.SendAsync(data, _server);
        });
    }

    async Task Forward(UdpClient source, Func<ReadOnlyMemory<byte>, IPEndPoint, Task> deliver)
    {
        while (!_stop.IsCancellationRequested)
        {
            UdpReceiveResult packet;
            try { packet = await source.ReceiveAsync(_stop.Token); }
            catch (SocketException) { continue; }
            catch (Exception) { return; }
            int wait;
            lock (_random)
            {
                if (_random.NextDouble() < _loss) { Lost++; continue; }
                Passed++;
                wait = _oneWayMs + _random.Next(_jitterMs + 1);
            }
            _ = Later();
            async Task Later()
            {
                try { await Task.Delay(wait, _stop.Token); await deliver(packet.Buffer, packet.RemoteEndPoint); }
                catch (Exception) { /* closing down */ }
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _front.Dispose();
        lock (_backs) foreach (var back in _backs.Values) back.Dispose();
    }
}
