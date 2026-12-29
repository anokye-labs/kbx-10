using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Kbx10Spike;

public sealed class EngineException(int code, string message) : Exception(message) { public int Code { get; } = code; }

/// <summary>Owns one Engine process. A stopped or stuck process ends this client; the caller starts a new one.</summary>
public sealed class EngineClient : IDisposable
{
    private readonly Process _process;
    private readonly nint _job;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _waiting = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private int _next;
    private int _stopped;

    public event Action<string>? Stopped;
    public int ProcessId => _process.Id;

    public EngineClient(string folder, bool faults)
    {
        var info = new ProcessStartInfo(Path.Combine(folder, "node.exe"))
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add("host.mjs");
        if (faults) info.ArgumentList.Add("--faults");
        info.Environment.Remove("NODE_OPTIONS"); // a machine-wide setting must not change the bundled runtime
        _job = CreateKillOnCloseJob();
        _process = Process.Start(info) ?? throw new InvalidOperationException("The Engine did not start");
        // A stuck Engine must not outlive a killed app. Without this link it would, so do not carry on without it.
        if (!AssignProcessToJobObject(_job, _process.Handle))
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError());
            _process.Kill(); _process.Dispose(); CloseHandle(_job);
            throw new IOException("The Engine could not be tied to the app: " + error.Message, error);
        }
        _ = Task.Run(ReadAsync);
        _ = Task.Run(async () => { while (await _process.StandardError.ReadLineAsync() is { } line) Debug.WriteLine(line); });
    }

    public async Task<JsonElement> CallAsync(string method, object? args, TimeSpan timeout)
    {
        var id = Interlocked.Increment(ref _next);
        var done = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = done;
        try
        {
            if (_stopped != 0) throw new IOException("The Engine stopped");
            var line = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = args ?? new { } });
            await _write.WaitAsync();
            try { await _process.StandardInput.WriteAsync(line + "\n"); await _process.StandardInput.FlushAsync(); }
            finally { _write.Release(); }
            return await done.Task.WaitAsync(timeout);
        }
        catch (TimeoutException) { Stop("The Engine stopped responding"); throw; }
        finally { _waiting.TryRemove(id, out _); }
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync() is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!root.TryGetProperty("id", out var idValue) || idValue.ValueKind != JsonValueKind.Number || !idValue.TryGetInt32(out var id) || !_waiting.TryRemove(id, out var done)) continue;
                if (root.TryGetProperty("error", out var error)) done.TrySetException(new EngineException(error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString() ?? ""));
                else done.TrySetResult(root.GetProperty("result").Clone());
            }
            Stop("The Engine stopped");
        }
        catch (Exception error) { Stop($"The Engine connection failed: {error.GetType().Name}"); }
    }

    private void Stop(string reason)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        CloseHandle(_job); // also kills the process
        foreach (var done in _waiting.Values) done.TrySetException(new IOException(reason));
        Stopped?.Invoke(reason);
    }

    public void Dispose() { Stopped = null; Stop("Closed"); _process.Dispose(); }

    private static nint CreateKillOnCloseJob()
    {
        var job = CreateJobObjectW(0, null);
        if (job == 0) throw new Win32Exception();
        var limits = new ExtendedLimits { LimitFlags = 0x2000 };
        if (!SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<ExtendedLimits>())) throw new Win32Exception();
        return job;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long ProcessTime, JobTime; public uint LimitFlags; public nuint MinWorkingSet, MaxWorkingSet; public uint ActiveProcesses;
        public nuint Affinity; public uint Priority, Scheduling; public ulong Io1, Io2, Io3, Io4, Io5, Io6;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }
    [DllImport("kernel32", SetLastError = true)] private static extern nint CreateJobObjectW(nint security, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    [DllImport("kernel32", SetLastError = true)] private static extern bool SetInformationJobObject(nint job, int kind, ref ExtendedLimits info, int length);
    [DllImport("kernel32", SetLastError = true)] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32")] private static extern bool CloseHandle(nint handle);
}
