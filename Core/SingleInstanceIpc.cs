using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Peel.Core;

public sealed record LaunchPayload(string Mode, List<string> Files);

/// <summary>
/// Per-user single-instance coordinator using a named Mutex + NamedPipeServerStream.
/// Prevents Windows Explorer multi-select from spawning N competing windows and merges files into one session.
/// </summary>
public sealed class SingleInstanceIpc : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public bool IsPrimaryInstance { get; }

    public event Action<LaunchPayload>? PayloadReceived;

    public SingleInstanceIpc(string channelSuffix = "Default")
    {
        string userSid = Environment.UserName.Replace("\\", "_").Replace("/", "_");
        string mutexName = $@"Local\Peel_SingleInstance_{userSid}_{channelSuffix}";
        _pipeName = $"Peel_IPC_{userSid}_{channelSuffix}";
        _mutex = new Mutex(initiallyOwned: true, mutexName, out bool createdNew);
        IsPrimaryInstance = createdNew;
    }

    public void StartListening()
    {
        if (!IsPrimaryInstance) return;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    public bool ForwardToPrimary(LaunchPayload payload, int timeoutMs = 2000)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            string json = JsonSerializer.Serialize(payload);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server, Encoding.UTF8);
                string json = await reader.ReadToEndAsync(ct);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var payload = JsonSerializer.Deserialize<LaunchPayload>(json);
                    if (payload != null)
                        PayloadReceived?.Invoke(payload);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
    }

    public static LaunchPayload ParseArgs(string[] args)
    {
        string mode = "open";
        var files = new List<string>();
        foreach (string arg in args)
        {
            if (arg.Equals("--stream-delete", StringComparison.OrdinalIgnoreCase)) mode = "stream-delete";
            else if (arg.Equals("--browse", StringComparison.OrdinalIgnoreCase)) mode = "browse";
            else if (arg.Equals("--verify", StringComparison.OrdinalIgnoreCase)) mode = "verify";
            else if (arg.Equals("--smart-extract", StringComparison.OrdinalIgnoreCase)) mode = "smart-extract";
            else if (arg.Equals("--compress", StringComparison.OrdinalIgnoreCase)) mode = "compress";
            else if (arg.Equals("--explore", StringComparison.OrdinalIgnoreCase)) mode = "explore";
            else if (arg.Equals("--themes", StringComparison.OrdinalIgnoreCase)) mode = "themes";
            else if (arg.Equals("--settings", StringComparison.OrdinalIgnoreCase)) mode = "settings";
            else if (arg.Equals("--queue", StringComparison.OrdinalIgnoreCase)) mode = "queue";
            else if (!arg.StartsWith("--") && (File.Exists(arg) || Directory.Exists(arg))) files.Add(Path.GetFullPath(arg));
        }
        return new LaunchPayload(mode, files);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts?.Cancel();
        _cts?.Dispose();
        if (IsPrimaryInstance)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
    }
}
