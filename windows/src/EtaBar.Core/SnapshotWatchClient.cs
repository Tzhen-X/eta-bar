using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace EtaBar.Core;

/// <summary>
/// Incrementally splits NDJSON output lines from a chunked byte stream.
/// </summary>
public sealed class NdjsonLineBuffer
{
    private readonly List<byte> _remainder = new();

    public IReadOnlyList<byte[]> Append(ReadOnlySpan<byte> chunk)
    {
        if (chunk.IsEmpty)
        {
            return Array.Empty<byte[]>();
        }

        for (var i = 0; i < chunk.Length; i++)
        {
            _remainder.Add(chunk[i]);
        }

        var lines = new List<byte[]>();
        var searchStart = 0;
        while (searchStart < _remainder.Count)
        {
            var newlineIndex = _remainder.IndexOf((byte)'\n', searchStart);
            if (newlineIndex < 0)
            {
                break;
            }

            var length = newlineIndex - searchStart;
            if (length > 0 && _remainder[searchStart + length - 1] == (byte)'\r')
            {
                length--;
            }

            if (length > 0)
            {
                lines.Add(_remainder.GetRange(searchStart, length).ToArray());
            }

            searchStart = newlineIndex + 1;
        }

        if (searchStart > 0)
        {
            _remainder.RemoveRange(0, searchStart);
        }

        return lines;
    }

    public byte[]? FlushRemaining()
    {
        if (_remainder.Count == 0)
        {
            return null;
        }

        var count = _remainder.Count;
        if (_remainder[count - 1] == (byte)'\r')
        {
            count--;
        }

        var result = count > 0 ? _remainder.GetRange(0, count).ToArray() : null;
        _remainder.Clear();
        return result;
    }
}

/// <summary>
/// Streams <c>schemaVersion: 1</c> snapshots from <c>eta-bar watch --interval-ms &lt;n&gt;</c>,
/// drains stderr asynchronously to prevent pipe deadlocks, falls back to periodic <c>snapshot --json</c>
/// on exit or failure, and kills child process trees on <see cref="Dispose"/>.
/// </summary>
public sealed class SnapshotWatchClient : IDisposable
{
    private readonly CliCommand _command;
    private readonly int _intervalMs;
    private readonly int? _stallThresholdMs;
    private readonly IReadOnlyDictionary<string, string?>? _environment;
    private readonly object _gate = new();
    private readonly HashSet<Process> _activeProcesses = new();
    private bool _disposed;

    public SnapshotWatchClient(
        CliCommand command,
        int intervalMs = 1000,
        IReadOnlyDictionary<string, string?>? environment = null,
        int? stallThresholdMs = null)
    {
        _command = command ?? throw new ArgumentNullException(nameof(command));
        _intervalMs = Math.Max(250, intervalMs);
        _stallThresholdMs = stallThresholdMs is int ms && ms > 0 ? ms : null;
        _environment = environment;
    }

    public int? StallThresholdMs => _stallThresholdMs;

    public IReadOnlyList<string> BuildSnapshotArguments()
    {
        var args = new List<string> { "snapshot", "--json" };
        if (_stallThresholdMs is int stallMs)
        {
            args.Add("--stall-ms");
            args.Add(stallMs.ToString(CultureInfo.InvariantCulture));
        }
        return args;
    }

    public IReadOnlyList<string> BuildWatchArguments()
    {
        var args = new List<string> { "watch", "--interval-ms", _intervalMs.ToString(CultureInfo.InvariantCulture) };
        if (_stallThresholdMs is int stallMs)
        {
            args.Add("--stall-ms");
            args.Add(stallMs.ToString(CultureInfo.InvariantCulture));
        }
        return args;
    }

    public static EtaSnapshot DecodeSnapshot(ReadOnlySpan<byte> utf8Json)
    {
        var decoded = JsonSerializer.Deserialize<EtaSnapshot>(utf8Json, SnapshotJsonOptions.Default)
            ?? throw new SnapshotClientException("Snapshot JSON deserialized to null.");

        if (decoded.SchemaVersion != 1)
        {
            throw new UnsupportedSchemaVersionException(decoded.SchemaVersion);
        }

        return decoded;
    }

    public static EtaSnapshot DecodeSnapshot(string json)
    {
        return DecodeSnapshot(Encoding.UTF8.GetBytes(json));
    }

    public async Task<EtaSnapshot> FetchSingleSnapshotAsync(CancellationToken cancellationToken = default)
    {
        using var process = CreateProcess(BuildSnapshotArguments().ToArray());
        RegisterAndStart(process);

        try
        {
            var stdoutTask = ReadAllBytesAsync(process.StandardOutput.BaseStream, cancellationToken);
            var stderrTask = ReadAllTextAsync(process.StandardError.BaseStream, cancellationToken);

            await Task.WhenAll(stdoutTask, stderrTask, process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                var err = (await stderrTask.ConfigureAwait(false)).Trim();
                throw new SnapshotClientException(
                    string.IsNullOrEmpty(err)
                        ? $"snapshot exited with status {process.ExitCode}"
                        : err);
            }

            var bytes = await stdoutTask.ConfigureAwait(false);
            return DecodeSnapshot(bytes);
        }
        catch
        {
            TryKillProcessTree(process);
            throw;
        }
        finally
        {
            Unregister(process);
        }
    }

    public async IAsyncEnumerable<EtaSnapshot> WatchSnapshotsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var consecutiveWatchFailures = 0;

        while (!cancellationToken.IsCancellationRequested && !IsDisposed())
        {
            var channel = System.Threading.Channels.Channel.CreateUnbounded<EtaSnapshot>();
            var watchTask = RunWatchProcessOnceAsync(channel.Writer, cancellationToken);

            await foreach (var snapshot in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return snapshot;
            }

            var succeeded = await watchTask.ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || IsDisposed())
            {
                yield break;
            }

            if (succeeded)
            {
                consecutiveWatchFailures = 0;
            }
            else
            {
                consecutiveWatchFailures++;
                EtaSnapshot? fallback = null;
                try
                {
                    fallback = await FetchSingleSnapshotAsync(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Keep retrying cleanly on the next backoff tick.
                }

                if (fallback is not null)
                {
                    yield return fallback;
                }
            }

            var backoffMs = Math.Min(5000, Math.Max(_intervalMs, consecutiveWatchFailures * 1000));
            try
            {
                await Task.Delay(backoffMs, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }

    private async Task<bool> RunWatchProcessOnceAsync(
        System.Threading.Channels.ChannelWriter<EtaSnapshot> writer,
        CancellationToken cancellationToken)
    {
        using var process = CreateProcess(BuildWatchArguments().ToArray());
        var hadSnapshot = false;

        try
        {
            RegisterAndStart(process);
        }
        catch
        {
            writer.TryComplete();
            return false;
        }

        try
        {
            var stderrDrainTask = DrainStreamAsync(process.StandardError.BaseStream, cancellationToken);
            var lineBuffer = new NdjsonLineBuffer();
            var buffer = new byte[8192];
            var stdout = process.StandardOutput.BaseStream;

            while (!cancellationToken.IsCancellationRequested && !IsDisposed())
            {
                var read = await stdout.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                foreach (var line in lineBuffer.Append(buffer.AsSpan(0, read)))
                {
                    if (TryDecodeSnapshot(line, out var snapshot) && snapshot is not null)
                    {
                        hadSnapshot = true;
                        writer.TryWrite(snapshot);
                    }
                }
            }

            if (lineBuffer.FlushRemaining() is byte[] trailing &&
                TryDecodeSnapshot(trailing, out var trailingSnapshot) &&
                trailingSnapshot is not null)
            {
                hadSnapshot = true;
                writer.TryWrite(trailingSnapshot);
            }

            await Task.WhenAll(stderrDrainTask, process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            return hadSnapshot && process.ExitCode == 0;
        }
        catch
        {
            TryKillProcessTree(process);
            return false;
        }
        finally
        {
            Unregister(process);
            writer.TryComplete();
        }
    }

    public void Stop()
    {
        List<Process> toKill;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            toKill = _activeProcesses.ToList();
            _activeProcesses.Clear();
        }

        foreach (var process in toKill)
        {
            TryKillProcessTree(process);
        }
    }

    public void Dispose()
    {
        Stop();
    }

    private Process CreateProcess(params string[] subcommand)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _command.ExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (_command.IsCmdBatchWrapper)
        {
            psi.Arguments = _command.BuildCmdArgumentsString(subcommand);
        }
        else
        {
            foreach (var arg in _command.BuildArguments(subcommand))
            {
                psi.ArgumentList.Add(arg);
            }
        }

        if (_environment is not null)
        {
            foreach (var (key, value) in _environment)
            {
                if (value is null)
                {
                    psi.Environment.Remove(key);
                }
                else
                {
                    psi.Environment[key] = value;
                }
            }
        }

        return new Process { StartInfo = psi };
    }

    private void RegisterAndStart(Process process)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                throw new OperationCanceledException("SnapshotWatchClient has been stopped.");
            }
            if (!process.Start())
            {
                throw new SnapshotClientException($"Failed to start process '{_command.ExecutablePath}'.");
            }
            _activeProcesses.Add(process);
        }
    }

    private void Unregister(Process process)
    {
        lock (_gate)
        {
            _activeProcesses.Remove(process);
        }
    }

    private bool IsDisposed()
    {
        lock (_gate)
        {
            return _disposed;
        }
    }

    private static bool TryDecodeSnapshot(byte[] line, out EtaSnapshot? snapshot)
    {
        try
        {
            snapshot = DecodeSnapshot(line);
            return true;
        }
        catch
        {
            snapshot = null;
            return false;
        }
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        return ms.ToArray();
    }

    private static async Task<string> ReadAllTextAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task DrainStreamAsync(Stream stream, CancellationToken cancellationToken)
    {
        var scratch = new byte[4096];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var n = await stream.ReadAsync(scratch.AsMemory(0, scratch.Length), cancellationToken).ConfigureAwait(false);
                if (n <= 0)
                {
                    break;
                }
            }
        }
        catch
        {
            // Ignore cancellation/stream disposal during shutdown.
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Process may have exited concurrently.
        }
    }
}

public class SnapshotClientException : Exception
{
    public SnapshotClientException(string message) : base(message) { }
}

public sealed class UnsupportedSchemaVersionException : SnapshotClientException
{
    public int SchemaVersion { get; }

    public UnsupportedSchemaVersionException(int schemaVersion)
        : base($"Unsupported eta-bar snapshot schemaVersion: {schemaVersion}")
    {
        SchemaVersion = schemaVersion;
    }
}
