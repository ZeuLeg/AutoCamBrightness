using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AutoCamBrightness;

internal sealed record BrightnessRequest(bool Write, int Target, BrightnessTransitionMode Mode, int? Expected, long Deadline, PowerConstraint? Power = null);
internal sealed record BrightnessReply(bool Ok, int Applied, string? Backend, int[]? Levels, string? Error);

internal static class BrightnessWorker
{
    internal const string Argument = "--brightness-worker";
    private static BrightnessReply Failure(string error) => new(false, -1, null, null, error);

    internal static BrightnessReply Execute(bool write, int target, BrightnessTransitionMode mode, int? expected, PowerConstraint? power = null)
    {
        int timeout = !write ? 5000 : mode is BrightnessTransitionMode.Natural or BrightnessTransitionMode.Subtle ? 40000 : 10000;
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return Failure("Cannot locate brightness worker.");
        var start = new ProcessStartInfo(exe) { WorkingDirectory = AppContext.BaseDirectory };
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string assembly = Path.Combine(AppContext.BaseDirectory, typeof(BrightnessWorker).Assembly.GetName().Name + ".dll");
            if (!File.Exists(assembly)) return Failure("Cannot locate brightness worker assembly.");
            start.ArgumentList.Add(assembly);
        }
        start.ArgumentList.Add(Argument);
        string request = JsonSerializer.Serialize(new BrightnessRequest(write, target, mode, expected,
            CameraDeadline.After(timeout - 500).ExpiresAt, power));
        var result = BoundedWorkerProcess.Run(start, request, timeout);
        if (result.Status == WorkerProcessStatus.TimedOut)
            return Failure(I18n.T("Brightness operation timed out. An in-flight driver call may still change the display.",
                "Parlaklık işlemi zaman aşımına uğradı. Devam eden sürücü çağrısı ekranı hâlâ değiştirebilir."));
        if (result.Status != WorkerProcessStatus.Completed || result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.Output))
            return Failure("Brightness worker failed.");
        try { return JsonSerializer.Deserialize<BrightnessReply>(result.Output) ?? Failure("Invalid brightness reply."); }
        catch (JsonException) { return Failure("Invalid brightness reply."); }
    }

    internal static int Run()
    {
        BrightnessReply reply;
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            string? json = input.ReadLine();
            if (string.IsNullOrWhiteSpace(json) || json.Length > 4096) return 2;
            var request = JsonSerializer.Deserialize<BrightnessRequest>(json);
            if (request is null || !Enum.IsDefined(request.Mode) || request.Deadline - Environment.TickCount64 is <= 0 or > 40000 ||
                request.Target is < 0 or > 100 || request.Expected is < 0 or > 100 ||
                request.Power is { Ceiling: < 0 or > 100 }) return 2;
            reply = BrightnessController.ExecuteInWorker(request);
        }
        catch (PowerChangedException) { reply = Failure("Power status changed; automatic adjustment stopped."); }
        catch (OperationCanceledException) { reply = Failure("Brightness deadline expired; display state may have changed."); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { reply = Failure($"Brightness worker failed ({ex.GetType().Name})."); }
        try
        {
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            output.WriteLine(JsonSerializer.Serialize(reply));
        }
        catch (IOException) { }
        return 0;
    }
}
