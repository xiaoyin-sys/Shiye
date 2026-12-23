using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Shiye.Browser;

namespace Shiye.Bridge;

// Chrome/Edge owns the lifetime of this child process. Nothing except framed
// native messages is ever written to stdout, including on malformed input.
internal sealed class Program
{
    private NamedPipeClientStream? _desktop;

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], Protocol.Origin, StringComparison.Ordinal))
            return 1;

        try
        {
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            using var stop = new CancellationTokenSource();
            var hello = await Protocol.ReadAsync(input, stop.Token);
            if (hello.Text("type") != "hello" || hello.Text("browser") is not ("chrome" or "edge"))
                return 2;

            var relay = new Program();
            // Standard input may be a synchronous anonymous pipe. Its EOF must
            // also end reconnect attempts when the desktop client is closed.
            var incoming = Task.Run(() => relay.ReceiveAsync(input, stop.Token));
            var outgoing = relay.ReconnectAsync(output, hello, stop.Token);
            var done = await Task.WhenAny(incoming, outgoing);
            await stop.CancelAsync();
            await done;
            return 0;
        }
        catch (EndOfStreamException) { return 0; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException
                                      or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            return 3;
        }
    }

    private async Task ReceiveAsync(Stream input, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var response = await Protocol.ReadAsync(input, token);
            if (response.Text("type") != "result") continue;
            var destination = Volatile.Read(ref _desktop);
            if (destination is null) continue;
            try { await Protocol.WriteAsync(destination, response, token); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                // The client closed while the browser was replying. Do not
                // replay this message into a different desktop session.
                destination.Dispose();
            }
        }
    }

    private async Task ReconnectAsync(Stream output, JsonElement hello, CancellationToken token)
    {
        await Protocol.WriteAsync(output, new { type = "status", connected = false }, token);
        while (!token.IsCancellationRequested)
        {
            using var pipe = new NamedPipeClientStream(".", Protocol.Pipe, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(1200, token);
                if (!Protocol.IsSibling(pipe, expectBridge: false)) throw new UnauthorizedAccessException();
                await Protocol.WriteAsync(pipe, hello, token);
                Volatile.Write(ref _desktop, pipe);
                await Protocol.WriteAsync(output, new { type = "status", connected = true }, token);
                while (!token.IsCancellationRequested)
                {
                    var request = await Protocol.ReadAsync(pipe, token);
                    if (request.Text("type") != "open") throw new InvalidDataException();
                    await Protocol.WriteAsync(output, request, token);
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException
                                           or InvalidDataException or InvalidOperationException or JsonException)
            {
                // Wait for another desktop connection without restarting the
                // extension (its session-scoped tab mapping must survive).
            }
            finally
            {
                if (Interlocked.Exchange(ref _desktop, null) != null && !token.IsCancellationRequested)
                    await Protocol.WriteAsync(output, new { type = "status", connected = false }, token);
            }
            await Task.Delay(700, token);
        }
    }
}
