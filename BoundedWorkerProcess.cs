using System.Diagnostics;
using System.Text;

namespace AutoCamBrightness;

internal enum WorkerProcessStatus { Completed, TimedOut, Failed }
internal sealed record WorkerProcessResult(WorkerProcessStatus Status, int? ExitCode, string? Output);

internal static class BoundedWorkerProcess
{
    // No Kill(): the worker may be in a native call and must retain its chance
    // to restore camera properties. The parent never consumes a late result.
    internal static WorkerProcessResult Run(ProcessStartInfo start, string request, int timeoutMs)
    {
        if (timeoutMs <= 0) return new(WorkerProcessStatus.TimedOut, null, null);
        if (Encoding.UTF8.GetByteCount(request) > 256 * 1024)
            return new(WorkerProcessStatus.Failed, null, null);

        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.StandardOutputEncoding = Encoding.UTF8;
        start.StandardErrorEncoding = Encoding.UTF8;

        using var process = new Process { StartInfo = start };
        try
        {
            var clock = Stopwatch.StartNew();
            if (!process.Start()) return new(WorkerProcessStatus.Failed, null, null);
            using var cancellation = new CancellationTokenSource();
            var task = ExchangeAsync(process, request, cancellation.Token);
            try
            {
                int remaining = timeoutMs - (int)Math.Min(clock.ElapsedMilliseconds, timeoutMs);
                return task.WaitAsync(TimeSpan.FromMilliseconds(remaining)).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                cancellation.Cancel();
                // Observe errors from abandoned IPC, without waiting for a stuck driver.
                _ = task.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                return new(WorkerProcessStatus.TimedOut, null, null);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or
            System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return new(WorkerProcessStatus.Failed, null, null);
        }
    }

    private static async Task<WorkerProcessResult> ExchangeAsync(Process process, string request, CancellationToken token)
    {
        Task<string> output = process.StandardOutput.ReadToEndAsync(token);
        Task<string> errors = process.StandardError.ReadToEndAsync(token);
        // Send a single UTF-8 JSON line. Avoid buffering a StreamWriter whose
        // disposal could otherwise flush a blocked pipe after the deadline.
        byte[] bytes = Encoding.UTF8.GetBytes(request + "\n");
        var input = process.StandardInput.BaseStream;
        await input.WriteAsync(bytes, token).ConfigureAwait(false);
        await input.FlushAsync(token).ConfigureAwait(false);
        await Task.WhenAll(process.WaitForExitAsync(token), output, errors).ConfigureAwait(false);
        return new(WorkerProcessStatus.Completed, process.ExitCode, output.Result);
    }
}
