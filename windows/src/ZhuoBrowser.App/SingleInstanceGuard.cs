using System.IO;
using System.IO.Pipes;
using System.Text;

namespace ZhuoBrowser.App;

/// <summary>
/// One browser process per desktop session. A second launch forwards its command line (a URL from
/// the shell, or just "activate") over a named pipe and exits, which is the Windows equivalent of
/// the macOS single-instance guard. The pipe name is per-user because the mutex is session-local.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\ZhuoBrowser.SingleInstance.1";
    private const string PipeName = "ZhuoBrowser.Activate.1";

    private Mutex? _mutex;
    private CancellationTokenSource? _cancellation;
    private bool _disposed;

    public bool IsFirstInstance { get; private set; }

    /// <summary>Raised on a worker thread with the forwarded command line.</summary>
    public event Action<string>? ActivationRequested;

    /// <summary>Returns false when another instance owns the session; call <see cref="Forward"/> then.</summary>
    public bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        IsFirstInstance = createdNew;
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        _cancellation = new CancellationTokenSource();
        _ = Task.Run(() => ListenAsync(_cancellation.Token));
        return true;
    }

    /// <summary>Best-effort hand-off to the running instance; returns false when it cannot be reached.</summary>
    public static bool Forward(string commandLine)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            writer.Write(commandLine ?? string.Empty);
            writer.Flush();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task ListenAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var payload = await reader.ReadToEndAsync(token).ConfigureAwait(false);
                ActivationRequested?.Invoke(payload.Trim());
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                // The client went away between connect and read; accept the next one.
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        if (_mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not the owner (shutdown raced the acquire); disposal still matters more.
            }

            _mutex.Dispose();
        }
    }
}
