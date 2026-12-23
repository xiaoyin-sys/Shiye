using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Shiye.Browser;

// Both endpoints use the browser's little-endian native messaging framing.
internal static class Protocol
{
    public const string Host = "com.shiye.bridge";
    public const string Origin = "chrome-extension://ckpnjnncekeidlkljdhgbdpfbaodojkp/";
    public const string Exe = "Shiye.Bridge.exe";
    public static readonly string Pipe = BuildPipeName();

    private static string BuildPipeName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        // Keep sessions isolated across Windows logins and side-by-side installs.
        var path = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).ToUpperInvariant();
        var installation = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..16];
        return $"Shiye.v1.{identity.User!.Value}.{process.SessionId}.{installation}";
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint id);

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint id);

    public static bool IsSibling(PipeStream pipe, bool expectBridge)
    {
        try
        {
            uint pid;
            bool found = expectBridge
                ? GetNamedPipeClientProcessId(pipe.SafePipeHandle, out pid)
                : GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid);
            if (!found) return false;
            using var peer = Process.GetProcessById(checked((int)pid));
            string? executable = peer.MainModule?.FileName;
            if (executable is null) return false;
            if (expectBridge && !Path.GetFileName(executable).Equals(Exe, StringComparison.OrdinalIgnoreCase))
                return false;
            return string.Equals(Path.GetDirectoryName(executable),
                Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async ValueTask<JsonElement> ReadAsync(Stream input, CancellationToken token)
    {
        byte[] header = new byte[sizeof(int)];
        await input.ReadExactlyAsync(header, token);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is < 2 or > 1024 * 1024)
            throw new InvalidDataException("浏览器消息长度无效。");

        byte[] payload = new byte[size];
        await input.ReadExactlyAsync(payload, token);
        using var doc = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 8 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("浏览器消息格式错误。");
        return doc.RootElement.Clone();
    }

    // A single writer owns each direction on the pipe and on stdin/stdout.
    public static async Task WriteAsync(Stream output, object message, CancellationToken token)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message);
        byte[] frame = new byte[sizeof(int) + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, sizeof(int));
        await output.WriteAsync(frame, token);
        await output.FlushAsync(token);
    }

    public static string? Text(this JsonElement message, string key) =>
        message.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;
}
