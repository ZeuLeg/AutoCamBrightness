using System.Diagnostics;

namespace AutoCamBrightness;

internal static class BoundedCommand
{
    internal static int Run(ProcessStartInfo start, int timeoutMs, out string output)
    {
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using var process = new Process { StartInfo = start };
        try
        {
            var clock = Stopwatch.StartNew();
            if (!process.Start()) { output = "Process could not start."; return -1; }
            using var cancellation = new CancellationTokenSource();
            var stdout = process.StandardOutput.ReadToEndAsync(cancellation.Token);
            var stderr = process.StandardError.ReadToEndAsync(cancellation.Token);
            var all = Task.WhenAll(stdout, stderr, process.WaitForExitAsync(cancellation.Token));
            try
            {
                all.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(0, timeoutMs - clock.ElapsedMilliseconds))).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                cancellation.Cancel();
                _ = all.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                // Kill only the client, not the scheduler service. Submitted
                // requests can already have modified the task.
                try { if (!process.HasExited) process.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                output = "Command timed out; outcome may be unknown. Verify task state before retrying.";
                return -1;
            }
            output = string.IsNullOrWhiteSpace(stderr.Result) ? stdout.Result : stderr.Result;
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            output = ex.Message;
            return -1;
        }
    }
}
