using AutoCamBrightness;
using System.Diagnostics;
using System.Reflection;
using System.Text;

if (args.Length == 1 && args[0] == "--test-command")
{
    Console.Error.Write(new string('e', 150000));
    Console.Write("done");
    return 0;
}
if (args.Length == 1 && args[0] == "--test-command-slow")
{
    Thread.Sleep(10000);
    return 0;
}

// Synthetic IPC peer only: never opens a camera. Tests exercise the same
// transport and process lifecycle that production uses.
if (args.Length >= 1 && args[0] == "--test-worker")
{
    using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
    string? request = input.ReadLine();
    if (request is null) return 2;
    if (args.Length == 3 && args[1] == "slow")
    {
        // This marker proves the caller did not forcibly terminate the peer.
        Thread.Sleep(1500);
        string pending = args[2] + ".pending";
        File.WriteAllText(pending, "cleanup complete");
        File.Move(pending, args[2]);
    }
    try
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        output.WriteLine(request);
        output.Flush();
    }
    catch (IOException) { }
    return 0;
}

var physical = new CameraCandidate(1, "USB2.0 HD UVC WebCam", true, "USB");
var droid = new CameraCandidate(0, "DroidCam Video", true, "ROOT");
var virtualUnknownName = new CameraCandidate(2, "Video Source", true, "SWD");
var ir = new CameraCandidate(3, "Integrated IR Camera", true, "USB");
var integrated = new CameraCandidate(4, "Integrated RGB Camera", true, "ACPI");
var external = new CameraCandidate(5, "External Webcam", true, "USB");
var unknown = new CameraCandidate(6, "Camera Without PnP Info", true, null);
var software = new CameraCandidate(7, "Software Source", false, "USB");
var knownVirtualOnUsb = new CameraCandidate(8, "DroidCam Video", true, "USB");
var missingHw = new CameraCandidate(9, "Physical Without MF Flag", null, "USB");
var duplicate = new CameraCandidate(10, physical.Name, true, "USB");

int passed = 0, failed = 0;
void Check(string name, CameraCandidate[] cameras, string? filter, CameraSelectionStatus status, int? index = null)
{
    var result = CameraSelection.Select(cameras, filter);
    if (result.Status == status && result.Camera?.Index == index)
    {
        Console.WriteLine($"PASS {name}");
        passed++;
    }
    else
    {
        Console.Error.WriteLine($"FAIL {name}: expected {status}/{index}, got {result.Status}/{result.Camera?.Index}");
        failed++;
    }
}

Check("DroidCam regression: same MF hardware flag, physical wins", [droid, physical], "", CameraSelectionStatus.Selected, 1);
Check("Physical wins regardless of enumeration order", [physical, droid], "", CameraSelectionStatus.Selected, 1);
Check("Unknown virtual name on SWD rejected", [virtualUnknownName, physical], null, CameraSelectionStatus.Selected, 1);
Check("IR device excluded even on physical bus", [ir, physical], "", CameraSelectionStatus.Selected, 1);
Check("Unique integrated device preferred", [external, integrated], "", CameraSelectionStatus.Selected, 4);
Check("Multiple indistinguishable physical devices require explicit selection", [physical, external], "", CameraSelectionStatus.MultipleAutomaticCameras);
Check("Virtual-only never silently selected", [droid, virtualUnknownName], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("IR-only never silently selected", [ir], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Missing PnP information fails closed", [unknown], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Explicit software metadata excluded", [software], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Known virtual name excluded even with USB", [knownVirtualOnUsb], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Physical PnP evidence suffices when MF flag missing", [missingHw], "", CameraSelectionStatus.Selected, 9);
Check("Explicit selection can override automatic policy", [droid, physical], "DroidCam Video", CameraSelectionStatus.Selected, 0);
Check("Explicit name exact match preferred over substring", [physical, physical with { Index = 11, Name = physical.Name + " Plus" }], physical.Name, CameraSelectionStatus.Selected, 1);
Check("Unique partial filter is case insensitive", [droid, physical], "uvc", CameraSelectionStatus.Selected, 1);
Check("Ambiguous substring rejected", [physical, external], "webcam", CameraSelectionStatus.AmbiguousFilter);
Check("Duplicate exact name rejected", [physical, duplicate], physical.Name, CameraSelectionStatus.AmbiguousFilter);
Check("Missing explicit selection never falls back", [physical], "Missing Camera", CameraSelectionStatus.FilterNotFound);
Check("Empty device list", [], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Whitespace auto filter", [physical], "  ", CameraSelectionStatus.Selected, 1);

void Assert(string name, Func<bool> test)
{
    try
    {
        if (test()) { Console.WriteLine($"PASS {name}"); passed++; }
        else { Console.Error.WriteLine($"FAIL {name}"); failed++; }
    }
    catch (Exception ex) { Console.Error.WriteLine($"FAIL {name}: {ex.Message}"); failed++; }
}

var manual = new CameraControlState(20, CameraControlState.Manual);
var auto = new CameraControlState(10, CameraControlState.Auto);
var target = new CameraControlState(30, CameraControlState.Manual);

Assert("Unreadable original does not mutate", () =>
{
    var tx = new CameraControlTransaction();
    int writes = 0;
    var result = tx.TryApply("exposure", () => null, _ => { writes++; return true; }, target, 0, 100);
    return result == CameraControlApplyStatus.Unavailable && writes == 0 && tx.Restore().VerifiedCount == 0;
});
Assert("Unknown original mode does not mutate", () =>
{
    var tx = new CameraControlTransaction();
    int writes = 0;
    return tx.TryApply("gain", () => new CameraControlState(10, 3),
        _ => { writes++; return true; }, target, 0, 100) == CameraControlApplyStatus.Unavailable && writes == 0;
});
Assert("Out of range original does not mutate", () =>
{
    var tx = new CameraControlTransaction();
    int writes = 0;
    return tx.TryApply("gain", () => new CameraControlState(-1, 1),
        _ => { writes++; return true; }, target, 0, 100) == CameraControlApplyStatus.Unavailable && writes == 0;
});
Assert("Unchanged manual property requires no write", () =>
{
    var tx = new CameraControlTransaction();
    int writes = 0;
    var result = tx.TryApply("exposure", () => target, _ => { writes++; return true; }, target, 0, 100);
    return result == CameraControlApplyStatus.Applied && writes == 0 && tx.Restore().VerifiedCount == 0;
});
Assert("Manual original value and mode restored", () =>
{
    var tx = new CameraControlTransaction();
    var state = manual;
    var result = tx.TryApply("exposure", () => state, s => { state = s; return true; }, target, 0, 100);
    var restore = tx.Restore();
    return result == CameraControlApplyStatus.Applied && state == manual &&
        restore.VerifiedCount == 1 && restore.FailedControls.Count == 0;
});
Assert("Auto restore verifies mode, not dynamic value", () =>
{
    var tx = new CameraControlTransaction();
    var state = auto;
    var result = tx.TryApply("exposure", () => state, s =>
    { state = s.Mode == CameraControlState.Auto ? s with { Value = 17 } : s; return true; }, target, 0, 100);
    var restore = tx.Restore();
    return result == CameraControlApplyStatus.Applied && state.Mode == 1 && state.Value == 17 &&
        restore.VerifiedCount == 1 && restore.FailedControls.Count == 0;
});
Assert("Partial mutation on failed Set still restored", () =>
{
    var tx = new CameraControlTransaction();
    var state = manual;
    var result = tx.TryApply("gain", () => state, s => { state = s; return s == manual; }, target, 0, 100);
    var restore = tx.Restore();
    return result == CameraControlApplyStatus.Failed && state == manual && restore.VerifiedCount == 1;
});
Assert("Successful Set without readback match fails", () =>
{
    var tx = new CameraControlTransaction();
    var result = tx.TryApply("gain", () => manual, _ => true, target, 0, 100);
    return result == CameraControlApplyStatus.Failed && tx.Restore().VerifiedCount == 1;
});
Assert("Restore readback mismatch reported", () =>
{
    var tx = new CameraControlTransaction();
    var state = manual;
    tx.TryApply("exposure", () => state, s => { if (s == target) state = s; return true; }, target, 0, 100);
    var restore = tx.Restore();
    return restore.VerifiedCount == 0 && restore.FailedControls.SequenceEqual(new[] { "exposure" });
});
Assert("Restore retries transient failure", () =>
{
    var tx = new CameraControlTransaction();
    var state = manual;
    int restores = 0;
    tx.TryApply("gain", () => state, s =>
    {
        if (s == manual && ++restores == 1) return false;
        state = s; return true;
    }, target, 0, 100);
    return tx.Restore().VerifiedCount == 1 && restores == 2 && state == manual;
});
Assert("Restore reverse order and continue after failure", () =>
{
    var tx = new CameraControlTransaction();
    var a = manual; var b = manual;
    var order = new List<string>();
    tx.TryApply("first", () => a, s => { a = s; if (s == manual) order.Add("first"); return true; }, target, 0, 100);
    tx.TryApply("second", () => b, s =>
    {
        if (s == manual) { order.Add("second"); return false; }
        b = s; return true;
    }, target, 0, 100);
    var restore = tx.Restore();
    return restore.VerifiedCount == 1 && restore.FailedControls.SequenceEqual(new[] { "second" }) &&
        order.SequenceEqual(new[] { "second", "second", "first" }) && a == manual;
});
Assert("Restore exception does not skip other controls", () =>
{
    var tx = new CameraControlTransaction();
    var a = manual; var b = manual;
    tx.TryApply("first", () => a, s => { a = s; return true; }, target, 0, 100);
    tx.TryApply("second", () => b, s => { if (s == manual) throw new InvalidOperationException(); b = s; return true; }, target, 0, 100);
    var restore = tx.Restore();
    return restore.VerifiedCount == 1 && restore.FailedControls.SequenceEqual(new[] { "second" }) && a == manual;
});
if (OperatingSystem.IsWindows())
{
    Assert("Named gate rejects concurrent measuring thread and releases", () =>
    {
        string name = @"Local\AutoCamBrightness_Test_" + Guid.NewGuid().ToString("N");
        if (CameraMeasurementGate.TryAcquire(out var lease, name) != CameraGateStatus.Acquired) return false;
        CameraGateStatus observed = CameraGateStatus.Unavailable;
        var thread = new Thread(() => { observed = CameraMeasurementGate.TryAcquire(out var other, name); other?.Dispose(); });
        using (lease)
        {
            thread.Start();
            if (!thread.Join(5000) || observed != CameraGateStatus.Busy) return false;
        }
        var status = CameraMeasurementGate.TryAcquire(out var next, name);
        next?.Dispose();
        return status == CameraGateStatus.Acquired;
    });
    Assert("Abandoned gate declines measurement and releases ownership", () =>
    {
        string name = @"Local\AutoCamBrightness_Test_" + Guid.NewGuid().ToString("N");
        using var keepAlive = new Mutex(false, name);
        var thread = new Thread(() => { keepAlive.WaitOne(); });
        thread.Start();
        if (!thread.Join(5000)) return false;
        var first = CameraMeasurementGate.TryAcquire(out var lease, name);
        lease?.Dispose();
        var second = CameraMeasurementGate.TryAcquire(out var next, name);
        next?.Dispose();
        return first == CameraGateStatus.Abandoned && second == CameraGateStatus.Acquired;
    });
}

Assert("Expired deadline prevents camera mutation before journaling", () =>
{
    var tx = new CameraControlTransaction();
    int writes = 0;
    try
    {
        tx.TryApply("exposure", () => manual, _ => { writes++; return true; },
            target, 0, 100, new CameraDeadline(Environment.TickCount64 - 1).ThrowIfExpired);
        return false;
    }
    catch (OperationCanceledException)
    {
        return writes == 0 && tx.Restore().VerifiedCount == 0;
    }
});
Assert("Monotonic deadline expires", () =>
{
    var deadline = CameraDeadline.After(50);
    Thread.Sleep(100);
    return deadline.IsExpired;
});
ProcessStartInfo TestPeer(params string[] arguments)
{
    string exe = Environment.ProcessPath!;
    var start = new ProcessStartInfo(exe);
    if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add("--test-worker");
    foreach (string arg in arguments) start.ArgumentList.Add(arg);
    return start;
}
Assert("Worker round trip returns exact UTF8 data", () =>
{
    var result = BoundedWorkerProcess.Run(TestPeer(), "ölçüm-test", 10000);
    return result.Status == WorkerProcessStatus.Completed && result.ExitCode == 0 &&
        result.Output?.Trim() == "ölçüm-test";
});
Assert("Worker timeout discards late result without killing cleanup", () =>
{
    string marker = Path.Combine(Path.GetTempPath(), "AutoCamBrightness-test-" + Guid.NewGuid().ToString("N"));
    try
    {
        var clock = Stopwatch.StartNew();
        var result = BoundedWorkerProcess.Run(TestPeer("slow", marker), "late-result", 500);
        long elapsed = clock.ElapsedMilliseconds;
        bool cleaned = SpinWait.SpinUntil(() => File.Exists(marker), 10000);
        return result.Status == WorkerProcessStatus.TimedOut && result.Output is null &&
            elapsed < 3000 && cleaned && File.ReadAllText(marker) == "cleanup complete";
    }
    finally { if (File.Exists(marker)) File.Delete(marker); }
});
Assert("Oversized worker request rejected before launch", () =>
    BoundedWorkerProcess.Run(TestPeer(), new string('x', 256 * 1024 + 1), 10000).Status
        == WorkerProcessStatus.Failed);
Assert("Supported brightness levels normalized", () =>
    BrightnessPolicy.NormalizeLevels([100, 20, 20, -1, 101, 0]).SequenceEqual(new[] { 0, 20, 100 }));
Assert("Quantization chooses lower level on tie", () =>
    BrightnessPolicy.NearestLevel(35, [0, 30, 40, 100]) == 30);
Assert("Out of range requested value clamped to supported level", () =>
    BrightnessPolicy.NearestLevel(120, [10, 30, 90]) == 90);
Assert("Smooth transition contains supported levels and reaches final", () =>
{
    int[] levels = [0, 20, 40, 60, 80, 100];
    int[] steps = BrightnessPolicy.Transition(20, 93, levels, true);
    return steps.Last() == 100 && steps.All(levels.Contains) && steps.SequenceEqual(steps.Distinct().Order());
});
Assert("Invalid starting read never writes", () =>
{
    using var b = new FakeBrightness(-1, [0, 50, 100]);
    return !BrightnessPolicy.TryApply(b, 50, false, out _, out _, _ => { }) && b.Writes.Count == 0;
});
Assert("Already applied supported level avoids redundant writes", () =>
{
    using var b = new FakeBrightness(40, [20, 40, 60]);
    return BrightnessPolicy.TryApply(b, 42, true, out int applied, out _, _ => { }) &&
        applied == 40 && b.Writes.Count == 0;
});
Assert("Quantized brightness records actual verified level", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60]);
    return BrightnessPolicy.TryApply(b, 43, false, out int applied, out _, _ => { }) &&
        applied == 40 && b.Writes.SequenceEqual(new[] { 40 });
});
Assert("Driver success without changed brightness fails verification", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60]) { IgnoreWrites = true };
    return !BrightnessPolicy.TryApply(b, 60, false, out int applied, out string? error, _ => { }) &&
        applied == -1 && error is not null && b.Writes.Count == 1;
});
Assert("Write error stops transition without another write", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60, 80, 100]) { FailWrites = true };
    return !BrightnessPolicy.TryApply(b, 100, true, out _, out _, _ => { }) && b.Writes.Count == 1;
});
Assert("Readback polling permits transient driver lag", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60]) { StaleReads = 2 };
    return BrightnessPolicy.TryApply(b, 60, false, out int applied, out _, _ => { }) && applied == 60;
});
bool InTempDirectory(Func<string, bool> test)
{
    string dir = Path.Combine(Path.GetTempPath(), "AutoCamBrightness-storage-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try { return test(Path.Combine(dir, "sample.json")); }
    finally { Directory.Delete(dir, recursive: true); }
}
Assert("Atomic JSON create and replace round trip", () => InTempDirectory(path =>
{
    if (!AtomicJsonFile.TrySave(path, new TestDocument(1, "Türkçe"), null, out var rev, out _)) return false;
    var first = AtomicJsonFile.Read<TestDocument>(path);
    if (first?.Value != new TestDocument(1, "Türkçe") || first.Revision != rev) return false;
    return AtomicJsonFile.TrySave(path, new TestDocument(2, "next"), rev, out var rev2, out _) &&
        rev2 != rev && AtomicJsonFile.Read<TestDocument>(path)?.Value.Number == 2;
}));
Assert("Stale snapshot cannot overwrite a newer revision", () => InTempDirectory(path =>
{
    AtomicJsonFile.TrySave(path, new TestDocument(1, "old"), null, out var rev, out _);
    AtomicJsonFile.TrySave(path, new TestDocument(2, "new"), rev, out _, out _);
    return !AtomicJsonFile.TrySave(path, new TestDocument(3, "stale"), rev, out _, out _) &&
        AtomicJsonFile.Read<TestDocument>(path)?.Value.Number == 2;
}));
Assert("Missing revision cannot overwrite an existing file", () => InTempDirectory(path =>
{
    AtomicJsonFile.TrySave(path, new TestDocument(1, "new"), null, out _, out _);
    return !AtomicJsonFile.TrySave(path, new TestDocument(2, "stale"), null, out _, out _) &&
        AtomicJsonFile.Read<TestDocument>(path)?.Value.Number == 1;
}));
Assert("Malformed file is never replaced by defaults", () => InTempDirectory(path =>
{
    File.WriteAllText(path, "{broken");
    return !AtomicJsonFile.TrySave(path, new TestDocument(1, "default"), null, out _, out _) &&
        File.ReadAllText(path) == "{broken";
}));
Assert("External edit invalidates the loaded revision", () => InTempDirectory(path =>
{
    AtomicJsonFile.TrySave(path, new TestDocument(1, "old"), null, out var rev, out _);
    File.WriteAllText(path, "{\"Number\":8,\"Text\":\"external\"}");
    return !AtomicJsonFile.TrySave(path, new TestDocument(2, "stale"), rev, out _, out _) &&
        AtomicJsonFile.Read<TestDocument>(path)?.Value.Number == 8;
}));
Assert("Held sidecar lock blocks a competing save", () => InTempDirectory(path =>
{
    AtomicJsonFile.TrySave(path, new TestDocument(1, "old"), null, out var rev, out _);
    using var held = new FileStream(path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    return !AtomicJsonFile.TrySave(path, new TestDocument(2, "locked"), rev, out _, out _) &&
        AtomicJsonFile.Read<TestDocument>(path)?.Value.Number == 1;
}));
Assert("Competing writers with same revision have exactly one winner", () => InTempDirectory(path =>
{
    AtomicJsonFile.TrySave(path, new TestDocument(1, "old"), null, out var rev, out _);
    int winners = 0;
    Parallel.For(2, 12, n =>
    {
        if (AtomicJsonFile.TrySave(path, new TestDocument(n, "new"), rev, out _, out _))
            Interlocked.Increment(ref winners);
    });
    return winners == 1 && AtomicJsonFile.Read<TestDocument>(path)?.Value.Number > 1 &&
        Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length == 0;
}));
Assert("UTF8 BOM input remains readable", () => InTempDirectory(path =>
{
    File.WriteAllText(path, "{\"Number\":7,\"Text\":\"BOM\"}", new UTF8Encoding(true));
    return AtomicJsonFile.Read<TestDocument>(path)?.Value.Number == 7;
}));
Assert("Missing WMI output permits mandatory readback", () => BrightnessPolicy.CanVerifyWmiWrite(null));
Assert("WMI explicit success permits readback", () => BrightnessPolicy.CanVerifyWmiWrite(0u));
Assert("WMI explicit error or unexpected status type fails", () =>
    !BrightnessPolicy.CanVerifyWmiWrite(1u) && !BrightnessPolicy.CanVerifyWmiWrite("0"));
Assert("Smooth transition waits for readback before next write", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60, 80, 100]) { StaleReads = 2, RequirePriorReadback = true };
    return BrightnessPolicy.TryApply(b, 100, true, out int applied, out _, _ => { }) &&
        applied == 100 && b.Writes.SequenceEqual(new[] { 40, 60, 80, 100 });
});
Assert("Unverified intermediate step stops smooth transition", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60, 80, 100]) { IgnoreWrites = true };
    return !BrightnessPolicy.TryApply(b, 100, true, out int applied, out _, _ => { }) &&
        applied == -1 && b.Writes.SequenceEqual(new[] { 40 });
});
Assert("Verified smooth steps have a bounded pause", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60, 80, 100]);
    var delays = new List<int>();
    return BrightnessPolicy.TryApply(b, 100, true, out int applied, out _, delays.Add) &&
        applied == 100 && delays.SequenceEqual(new[] { 100, 100, 100 });
});
Assert("Deadline prevents next smooth write", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60, 80, 100]);
    bool expired = false;
    try
    {
        BrightnessPolicy.TryApply(b, 100, true, out _, out _, _ => expired = true,
            () => { if (expired) throw new OperationCanceledException(); });
        return false;
    }
    catch (OperationCanceledException) { return b.Writes.Count == 1; }
});
ProcessStartInfo CommandPeer(string argument)
{
    var start = new ProcessStartInfo(Environment.ProcessPath!);
    if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add(argument);
    return start;
}
Assert("Command drains full stderr without deadlock", () =>
    BoundedCommand.Run(CommandPeer("--test-command"), 10000, out string output) == 0 && output.Length == 150000);
Assert("Command deadline bounds stalled process", () =>
{
    var clock = Stopwatch.StartNew();
    return BoundedCommand.Run(CommandPeer("--test-command-slow"), 500, out _) == -1 &&
        clock.ElapsedMilliseconds < 3000;
});
Assert("Natural duration is direction dependent and bounded", () =>
    BrightnessPolicy.Duration(70, 40, BrightnessTransitionMode.Natural) == 20000 &&
    BrightnessPolicy.Duration(40, 70, BrightnessTransitionMode.Natural) == 13500 &&
    BrightnessPolicy.Duration(50, 51, BrightnessTransitionMode.Natural) == 5000);
Assert("Subtle duration stays bounded", () =>
    BrightnessPolicy.Duration(0, 100, BrightnessTransitionMode.Subtle) == 30000);
Assert("Natural plan monotonic and uses only supported levels", () =>
{
    int[] levels = [0, 20, 40, 60, 80, 100];
    var steps = BrightnessPolicy.Plan(100, 20, levels, BrightnessTransitionMode.Natural);
    return steps.Last().Level == 20 && steps.All(s => levels.Contains(s.Level)) &&
        steps.Select(s => s.Level).SequenceEqual(steps.Select(s => s.Level).Distinct().OrderDescending()) &&
        steps.Select(s => s.AtMs).SequenceEqual(steps.Select(s => s.AtMs).Order());
});
Assert("Natural plan uses fine steps on 101-level display", () =>
{
    var steps = BrightnessPolicy.Plan(56, 50, Enumerable.Range(0, 101).ToArray(), BrightnessTransitionMode.Natural);
    return steps.Select(s => s.Level).SequenceEqual(new[] { 55, 54, 53, 52, 51, 50 }) && steps.Last().AtMs <= 5000;
});
Assert("Manual intervention before first natural step prevents write", () =>
{
    using var b = new FakeBrightness(56, Enumerable.Range(0, 101).ToArray());
    return !BrightnessPolicy.TryApply(b, 50, BrightnessTransitionMode.Natural, out _, out _, _ => b.ExternalChange(57))
        && b.Writes.Count == 0;
});
Assert("Manual intervention between natural steps stops remaining writes", () =>
{
    using var b = new FakeBrightness(56, Enumerable.Range(0, 101).ToArray());
    return !BrightnessPolicy.TryApply(b, 50, BrightnessTransitionMode.Natural, out _, out _, _ =>
    { if (b.Writes.Count > 0) b.ExternalChange(57); }) && b.Writes.Count == 1;
});
Assert("Stale initial brightness prevents automatic write", () =>
{
    using var b = new FakeBrightness(56, Enumerable.Range(0, 101).ToArray());
    return !BrightnessPolicy.TryApply(b, 50, BrightnessTransitionMode.Natural, out _, out _, _ => { },
        expectedInitial: 55) && b.Writes.Count == 0;
});
Assert("AC normal profile ignores battery cap", () =>
    PowerPolicy.Decide(new(PowerSource.AC, false), BatteryBrightnessMode.Eco, 40, EnergySaverBrightnessMode.Pause) is { Allowed: true, Ceiling: 100 });
Assert("Battery eco applies configurable ceiling", () =>
    PowerPolicy.Decide(new(PowerSource.Battery, false), BatteryBrightnessMode.Eco, 40, EnergySaverBrightnessMode.Pause) is { Allowed: true, Ceiling: 40 });
Assert("Battery pause blocks measurement", () =>
    !PowerPolicy.Decide(new(PowerSource.Battery, false), BatteryBrightnessMode.Pause, 40, EnergySaverBrightnessMode.Normal).Allowed);
Assert("Energy saver pause wins even on AC", () =>
    !PowerPolicy.Decide(new(PowerSource.AC, true), BatteryBrightnessMode.Normal, 40, EnergySaverBrightnessMode.Pause).Allowed);
Assert("Dim only never raises user brightness", () =>
{
    var power = new PowerSnapshot(PowerSource.Battery, true);
    var decision = PowerPolicy.Decide(power, BatteryBrightnessMode.Eco, 40, EnergySaverBrightnessMode.DimOnly);
    return decision.Constraint(power, 24)?.Ceiling == 24 &&
        decision.Constraint(power, 56)?.Ceiling == 40 && decision.Constraint(power, null) is null;
});
Assert("Normal saver mode retains battery policy", () =>
    PowerPolicy.Decide(new(PowerSource.Battery, true), BatteryBrightnessMode.Eco, 40, EnergySaverBrightnessMode.Normal) is { Allowed: true, Ceiling: 40 });
Assert("Unknown power state fails closed", () =>
    !PowerPolicy.Decide(PowerPolicy.Decode(false, 1, 0), BatteryBrightnessMode.Normal, 40, EnergySaverBrightnessMode.Normal).Allowed &&
    !PowerPolicy.Decide(PowerPolicy.Decode(true, 255, 0), BatteryBrightnessMode.Normal, 40, EnergySaverBrightnessMode.Normal).Allowed &&
    !PowerPolicy.Decide(PowerPolicy.Decode(true, 1, 255), BatteryBrightnessMode.Normal, 40, EnergySaverBrightnessMode.Normal).Allowed);
Assert("Windows power status decoding", () =>
    PowerPolicy.Decode(true, 0, 1) == new PowerSnapshot(PowerSource.Battery, true) &&
    PowerPolicy.Decode(true, 1, 0) == new PowerSnapshot(PowerSource.AC, false));
Assert("Power change invalidates an in-flight constraint", () =>
{
    var constraint = new PowerConstraint(new(PowerSource.AC, false), 100);
    return PowerPolicy.IsUnchanged(constraint, new(PowerSource.AC, false)) &&
        !PowerPolicy.IsUnchanged(constraint, new(PowerSource.Battery, false)) &&
        !PowerPolicy.IsUnchanged(constraint, new(PowerSource.AC, true));
});
Assert("Power cap does not round upward to unsupported ceiling", () =>
{
    using var b = new FakeBrightness(20, [20, 30, 60, 100]);
    return BrightnessPolicy.TryApply(b, 95, BrightnessTransitionMode.Instant, out int applied, out _,
        maximumTarget: 40) && applied == 30 && b.Writes.SequenceEqual(new[] { 30 });
});
Assert("No supported level under power cap means no write", () =>
{
    using var b = new FakeBrightness(60, [50, 60, 100]);
    return !BrightnessPolicy.TryApply(b, 20, BrightnessTransitionMode.Instant, out _, out _, maximumTarget: 40)
        && b.Writes.Count == 0;
});
Assert("Power change during a transition prevents remaining writes", () =>
{
    using var b = new FakeBrightness(20, [20, 40, 60, 80, 100]);
    var constraint = new PowerConstraint(new(PowerSource.AC, false), 100);
    var actual = constraint.Expected;
    try
    {
        BrightnessPolicy.TryApply(b, 100, BrightnessTransitionMode.Fast, out _, out _,
            _ => actual = new(PowerSource.Battery, true),
            () => { if (!PowerPolicy.IsUnchanged(constraint, actual)) throw new PowerChangedException(); });
        return false;
    }
    catch (PowerChangedException) { return b.Writes.Count == 1; }
});
Assert("Only explicit task-not-found HRESULT means missing", () =>
    TaskQueryPolicy.LookupFailure(unchecked((int)0x80070002)).Presence == TaskPresence.Missing &&
    TaskQueryPolicy.LookupFailure(unchecked((int)0x80070005)).Presence == TaskPresence.Unknown &&
    TaskQueryPolicy.LookupFailure(unchecked((int)0x800706BA)).Presence == TaskPresence.Unknown);
const string taskXml = """
<Task xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task"><Actions><Exec><Command>C:\Test &amp; Tools\AutoCamBrightness.exe</Command><Arguments>--auto</Arguments></Exec></Actions></Task>
""";
Assert("Task XML parses escaped paths and enabled state", () =>
{
    var status = TaskQueryPolicy.Parse(true, taskXml);
    return status.Presence == TaskPresence.Enabled && status.Matches(@"C:\Test & Tools\AutoCamBrightness.exe", "--auto");
});
Assert("Disabled task is present, not missing", () =>
    TaskQueryPolicy.Parse(false, taskXml) is { Presence: TaskPresence.Disabled, Exists: true });
Assert("Wrong executable or trigger argument is not a match", () =>
{
    var status = TaskQueryPolicy.Parse(true, taskXml);
    return !status.Matches(@"C:\Other\AutoCamBrightness.exe", "--auto") &&
        !status.Matches(@"C:\Test & Tools\AutoCamBrightness.exe", "--periodic");
});
Assert("Unexpected multiple actions cannot match current executable", () =>
{
    string xml = taskXml.Replace("</Actions>", "<Exec><Command>other.exe</Command></Exec></Actions>");
    return !TaskQueryPolicy.Parse(true, xml).Matches(@"C:\Test & Tools\AutoCamBrightness.exe", "--auto");
});
Assert("Malformed or unrelated XML means unknown", () =>
    TaskQueryPolicy.Parse(true, "<broken").Presence == TaskPresence.Unknown &&
    TaskQueryPolicy.Parse(true, "<Other/>").Presence == TaskPresence.Unknown);
Assert("Unknown CLI action fails closed", () =>
    !CommandLine.TryParse(["--typo"], out _, out _));
Assert("Verbose alone cannot trigger measurement", () =>
    !CommandLine.TryParse(["--verbose"], out _, out _));
Assert("Conflicting CLI actions rejected", () =>
    !CommandLine.TryParse(["--dry-run", "--now"], out _, out _));
Assert("Flag cannot be consumed as option value", () =>
    !CommandLine.TryParse(["--reason", "--now"], out _, out _) &&
    !CommandLine.TryParse(["--lang", "--auto"], out _, out _));
Assert("CLI options validate language and reason", () =>
    !CommandLine.TryParse(["--auto", "--lang", "xx"], out _, out _) &&
    !CommandLine.TryParse(["--auto", "--reason", "bad\nline"], out _, out _));
Assert("Language alone opens GUI, not hardware adjustment", () =>
    CommandLine.TryParse(["--lang", "tr"], out var command, out _) &&
    command is { Action: "--gui", Language: "tr" });
Assert("Explicit dry run and verbosity remain supported", () =>
    CommandLine.TryParse(["--DRY-RUN", "--lang", "en", "--reason", "test run", "-v"], out var command, out _) &&
    command is { Action: "--dry-run", Language: "en", Reason: "test run", Verbose: true });
Assert("Pre-captured gain survives exposure side effect", () =>
{
    var tx = new CameraControlTransaction();
    var a = manual; var b = manual;
    tx.Capture("exposure", () => a, s => { a = s; b = target; return true; }, 0, 100);
    tx.Capture("gain", () => b, s => { b = s; return true; }, 0, 100);
    tx.ApplyCaptured("exposure", target);
    var restore = tx.Restore();
    return a == manual && b == manual && restore.VerifiedCount == 2 && restore.FailedControls.Count == 0;
});
Assert("Cross-coupled controls cannot falsely report restoration", () =>
{
    var tx = new CameraControlTransaction();
    var a = manual; var b = manual;
    tx.Capture("exposure", () => a, s => { a = s; b = target; return true; }, 0, 100);
    tx.Capture("gain", () => b, s => { b = s; a = target; return true; }, 0, 100);
    tx.ApplyCaptured("exposure", target);
    var restore = tx.Restore();
    return restore.FailedControls.Count > 0 && !(a == manual && b == manual);
});
Assert("Captured controls are not written without a mutation", () =>
{
    var tx = new CameraControlTransaction();
    int writes = 0;
    tx.Capture("gain", () => manual, _ => { writes++; return true; }, 0, 100);
    return tx.Restore().VerifiedCount == 0 && writes == 0;
});
Assert("Modern standard energy saver overrides legacy false", () =>
    PowerPolicy.ResolveSaver(false, true, 1) == true);
Assert("Modern high savings overrides legacy false", () =>
    PowerPolicy.ResolveSaver(false, true, 2) == true);
Assert("Modern off with legacy off allows normal policy", () =>
    PowerPolicy.ResolveSaver(false, true, 0) == false);
Assert("Modern unknown does not silently permit writes", () =>
    PowerPolicy.ResolveSaver(false, true, -1) is null &&
    PowerPolicy.ResolveSaver(false, true, 3) is null &&
    PowerPolicy.ResolveSaver(null, true, 0) is null);
Assert("Legacy on remains conservative when modern status differs", () =>
    PowerPolicy.ResolveSaver(true, true, 0) == true);
Assert("Older Windows retains legacy status", () =>
    PowerPolicy.ResolveSaver(false, false, -1) == false &&
    PowerPolicy.ResolveSaver(true, false, -1) == true);
Console.WriteLine($"Reliability regression suite: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

internal sealed class FakeBrightness(int current, int[] levels) : IBrightnessBackend
{
    public string Name => "fake";
    internal List<int> Writes { get; } = [];
    internal bool IgnoreWrites { get; init; }
    internal bool FailWrites { get; init; }
    internal bool RequirePriorReadback { get; init; }
    internal int StaleReads { get; set; }
    private int _value = current;
    private int _pending = current;
    internal void ExternalChange(int level) => _value = _pending = level;
    public bool TryRead(out BrightnessSnapshot? snapshot, out string? error)
    {
        if (Writes.Count > 0 && !IgnoreWrites && StaleReads-- <= 0) _value = _pending;
        snapshot = new(_value, levels);
        error = null;
        return true;
    }
    public bool TryWrite(int level, out string? error)
    {
        if (RequirePriorReadback && _value != _pending)
        {
            error = "Previous write not verified";
            return false;
        }
        Writes.Add(level);
        _pending = level;
        error = FailWrites ? "synthetic failure" : null;
        return !FailWrites;
    }
    public void Dispose() { }
}

internal sealed record TestDocument(int Number, string Text);
