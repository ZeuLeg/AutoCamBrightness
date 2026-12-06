using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AutoCamBrightness;

internal static class TaskQueryWorker
{
    internal const string Argument = "--task-query-worker";
    private static TaskQueryResult Unknown(string error) => new(TaskPresence.Unknown, Error: error);
    internal static TaskQueryResult Query(string name)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return Unknown("Cannot locate task query worker.");
        var start = new ProcessStartInfo(exe) { WorkingDirectory = AppContext.BaseDirectory };
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string dll = Path.Combine(AppContext.BaseDirectory, typeof(TaskQueryWorker).Assembly.GetName().Name + ".dll");
            if (!File.Exists(dll)) return Unknown("Cannot locate task query assembly.");
            start.ArgumentList.Add(dll);
        }
        start.ArgumentList.Add(Argument);
        var result = BoundedWorkerProcess.Run(start, JsonSerializer.Serialize(name), 5000);
        if (result.Status != WorkerProcessStatus.Completed || result.ExitCode != 0 || result.Output is null)
            return Unknown("Task status could not be verified (query failed or timed out).");
        try { return JsonSerializer.Deserialize<TaskQueryResult>(result.Output) ?? Unknown("Invalid task query reply."); }
        catch (JsonException) { return Unknown("Invalid task query reply."); }
    }

    internal static int Run()
    {
        TaskQueryResult result;
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            string? name = JsonSerializer.Deserialize<string>(input.ReadLine() ?? "");
            if (name is not (TaskSchedulerHelper.MainTaskName or TaskSchedulerHelper.PeriodicTaskName)) return 2;
            result = QueryNative(name);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { result = Unknown($"Task query failed ({ex.GetType().Name}, 0x{ex.HResult:X8})."); }
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        output.WriteLine(JsonSerializer.Serialize(result));
        return 0;
    }

    private static TaskQueryResult QueryNative(string name)
    {
        object? service = null, folder = null, task = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type is null) return Unknown("Task Scheduler service unavailable.");
            service = Activator.CreateInstance(type);
            if (service is null) return Unknown("Cannot activate Task Scheduler.");
            ((dynamic)service).Connect();
            folder = ((dynamic)service).GetFolder(@"\");
            try { task = ((dynamic)folder!).GetTask(name); }
            catch (Exception ex) when (ex is COMException or FileNotFoundException)
            { return TaskQueryPolicy.LookupFailure(ex.HResult); }
            if (task is null) return Unknown("Task lookup returned no object.");
            bool enabled = ((dynamic)task).Enabled;
            string xml = ((dynamic)task).Xml;
            return TaskQueryPolicy.Parse(enabled, xml);
        }
        finally
        {
            foreach (var value in new[] { task, folder, service })
                if (value is not null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
        }
    }
}
