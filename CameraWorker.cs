using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AutoCamBrightness;

internal sealed record CameraWorkerRequest(string Operation, long Deadline, AppConfig? Config, string Language);
internal sealed record CameraWorkerReply(bool Ok, LightMeasurement? Measurement, List<string>? Cameras, string? Error);

internal static class CameraWorker
{
    internal const string Argument = "--camera-worker";
    private const int MeasurementTimeoutMs = 12000;
    private const int EnumerationTimeoutMs = 5000;
    private const int CleanupGraceMs = 2000;

    internal static string DeadlineError => I18n.T(
        "Camera measurement exceeded its time limit. Cleanup may still be running; brightness was not changed.",
        "Kamera ölçümü zaman sınırını aştı. Temizlik hâlâ sürüyor olabilir; ekran parlaklığı değiştirilmedi.");

    internal static CameraWorkerReply Measure(AppConfig config) =>
        Execute("measure", config, MeasurementTimeoutMs);

    internal static List<string> ListNames() =>
        Execute("list", null, EnumerationTimeoutMs).Cameras ?? [];

    private static CameraWorkerReply Execute(string operation, AppConfig? config, int timeoutMs)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return Failure();
        var start = new ProcessStartInfo(exe) { WorkingDirectory = AppContext.BaseDirectory };
        // Support both apphost/self-contained and dotnet application.dll.
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string assembly = Path.Combine(AppContext.BaseDirectory,
                typeof(CameraWorker).Assembly.GetName().Name + ".dll");
            if (!File.Exists(assembly)) return Failure();
            start.ArgumentList.Add(assembly);
        }
        start.ArgumentList.Add(Argument);
        long expires = CameraDeadline.After(timeoutMs - CleanupGraceMs).ExpiresAt;
        string json = JsonSerializer.Serialize(new CameraWorkerRequest(operation, expires, config, I18n.IsTr ? "tr" : "en"));
        WorkerProcessResult result = BoundedWorkerProcess.Run(start, json, timeoutMs);
        if (result.Status == WorkerProcessStatus.TimedOut)
            return new(false, null, null, DeadlineError);
        if (result.Status != WorkerProcessStatus.Completed || result.ExitCode != 0 ||
            string.IsNullOrWhiteSpace(result.Output))
            return Failure();
        try
        {
            return JsonSerializer.Deserialize<CameraWorkerReply>(result.Output) ?? Failure();
        }
        catch (JsonException) { return Failure(); }
    }

    private static CameraWorkerReply Failure() => new(false, null, null, I18n.T(
        "Camera worker failed or returned an invalid response.",
        "Kamera alt işlemi başarısız oldu veya geçersiz yanıt döndürdü."));

    internal static int Run()
    {
        // Internal IPC entry point: no configuration-file writes, scheduled
        // tasks, brightness changes, GUI, or image data in the response.
        CameraWorkerReply reply;
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            string? line = input.ReadLine();
            if (string.IsNullOrWhiteSpace(line) || line.Length > 256 * 1024) return 2;
            CameraWorkerRequest? request = JsonSerializer.Deserialize<CameraWorkerRequest>(line);
            if (request is null) return 2;
            var deadline = new CameraDeadline(request.Deadline);
            long remaining = request.Deadline - Environment.TickCount64;
            if (remaining <= 0 || remaining > MeasurementTimeoutMs)
                return 2;

            if (request.Operation == "measure" && request.Config is not null)
            {
                request.Config.Validate();
                I18n.ApplyLanguageSetting(request.Language == "tr" ? "tr" : "en");
                bool ok = WebcamLightSensor.TryMeasureInWorker(request.Config, deadline, out var measurement, out string? error);
                reply = new(ok, ok ? measurement : null, null, error);
            }
            else if (request.Operation == "list")
            {
                I18n.ApplyLanguageSetting(request.Language == "tr" ? "tr" : "en");
                reply = new(true, null, WebcamLightSensor.ListCameraNamesInWorker(deadline), null);
            }
            else return 2;
        }
        catch (OperationCanceledException)
        {
            reply = new(false, null, null, DeadlineError);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            reply = Failure();
        }

        // If the parent has already timed out and closed its pipe, just exit
        // after cleanup; no attempt is made to apply the stale measurement.
        try
        {
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            output.WriteLine(JsonSerializer.Serialize(reply));
            output.Flush();
        }
        catch (IOException) { }
        return 0;
    }
}
