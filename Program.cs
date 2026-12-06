using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AutoCamBrightness;

/// <summary>Small persisted runtime state (cooldown + manual override tracking).</summary>
internal sealed class RunState
{
    public long LastRunUnixMs { get; set; }
    public int LastAppliedBrightness { get; set; } = -1;
    public long ManualOverrideUntilUnixMs { get; set; }

    private static string FilePath => Path.Combine(AppConfig.AppDirectory, "state.json");
    private string? _revision;

    public static RunState Load()
    {
        var snapshot = AtomicJsonFile.Read<RunState>(FilePath);
        if (snapshot is null) return new RunState();
        var state = snapshot.Value;
        if (state.LastAppliedBrightness is < -1 or > 100 ||
            state.LastRunUnixMs < 0 || state.ManualOverrideUntilUnixMs < 0)
            throw new JsonException("Invalid runtime state.");
        state._revision = snapshot.Revision;
        return state;
    }

    public bool TrySave(out string? error)
    {
        if (!AtomicJsonFile.TrySave(FilePath, this, _revision, out var revision, out error))
            return false;
        _revision = revision;
        return true;
    }

}

internal static class Program
{
    private const int ATTACH_PARENT_PROCESS = -1;
    private const int ManualChangeTolerance = 3;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    private static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == CameraWorker.Argument)
            return CameraWorker.Run();
        if (args.Length == 1 && args[0] == BrightnessWorker.Argument)
            return BrightnessWorker.Run();
        if (args.Length == 1 && args[0] == TaskQueryWorker.Argument)
            return TaskQueryWorker.Run();

        if (!CommandLine.TryParse(args, out var parsed, out string? argumentError))
        {
            AttachParentConsoleIfNeeded();
            Console.WriteLine(argumentError);
            PrintHelp();
            return 2;
        }
        var command = parsed!;
        string? languageOverride = command.Language;

        AppConfig config;
        try { config = AppConfig.LoadOrCreate(); }
        catch (Exception ex) when (AtomicJsonFile.IsStorageError(ex))
        {
            I18n.ApplyLanguageSetting(languageOverride);
            return ReportStorageFailure(args, "config.json", ex.Message);
        }
        if (languageOverride is not null)
            I18n.ApplyLanguageSetting(languageOverride);

        bool Has(string flag) => command.Action == flag;

        if (Has("--task-status"))
        {
            AttachParentConsoleIfNeeded();
            bool known = true;
            foreach (string name in new[] { TaskSchedulerHelper.MainTaskName, TaskSchedulerHelper.PeriodicTaskName })
            {
                var status = TaskSchedulerHelper.QueryTask(name);
                known &= status.Presence != TaskPresence.Unknown;
                Console.WriteLine($"{name}: {status.Presence}; {status.Error}");
            }
            return known ? 0 : 1;
        }
        if (Has("--power-status"))
        {
            AttachParentConsoleIfNeeded();
            var statusPower = PowerPolicy.Read();
            var statusDecision = config.DecidePower(statusPower);
            Console.WriteLine($"Source={statusPower.Source}; Saver={statusPower.Saver}; Allowed={statusDecision.Allowed}; Ceiling={statusDecision.Ceiling}; DimOnly={statusDecision.DimOnly}; Reason={statusDecision.Reason}");
            return 0;
        }

        if (Has("--brightness-status"))
        {
            AttachParentConsoleIfNeeded();
            if (!BrightnessController.TryGetBrightnessStatus(out int brightness, out string? backend,
                    out int[] levels, out string? statusError))
            {
                Console.WriteLine(statusError);
                return 3;
            }
            Console.WriteLine($"Backend={backend}; Current={brightness}; SupportedLevels={levels.Length}");
            return 0;
        }

        if (Has("--help") || Has("-h") || Has("/?"))
        {
            AttachParentConsoleIfNeeded();
            PrintHelp();
            return 0;
        }

        if (Has("--install-task"))
        {
            AttachParentConsoleIfNeeded();
            return InstallTasks(config);
        }

        if (Has("--uninstall-task"))
        {
            AttachParentConsoleIfNeeded();
            return UninstallTasks();
        }

        if (Has("--gui"))
        {
            System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.SystemAware);
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            System.Windows.Forms.Application.Run(new GuiForm(config));
            return 0;
        }

        bool isPeriodic = Has("--periodic");
        bool isAuto = isPeriodic || Has("--auto");
        bool isDryRun = Has("--dry-run");
        bool isVerbose = command.Verbose;
        string triggerReason = command.Reason ??
            (isPeriodic ? "periodic" : isAuto ? "auto" : Has("--now") ? "hotkey-now" : "manual");

        if (isVerbose)
        {
            AttachParentConsoleIfNeeded();
        }

        if (CameraMeasurementGate.TryAcquire(out var operationLease, CameraMeasurementGate.OperationMutexName) != CameraGateStatus.Acquired)
        {
            WriteVerbose(isVerbose, I18n.T(
                "Another AutoCamBrightness instance is already running; exiting.",
                "Başka bir AutoCamBrightness örneği şu anda çalışıyor, çıkılıyor."));
            return 0;
        }

        using var operation = operationLease;
        RunState state;
        try { state = isDryRun ? new RunState() : RunState.Load(); }
        catch (Exception ex) when (AtomicJsonFile.IsStorageError(ex))
        {
            return ReportStorageFailure(args, "state.json", ex.Message);
        }

        if (isAuto && config.CooldownSeconds > 0)
        {
            long elapsed = NowMs - state.LastRunUnixMs;
            if (elapsed >= 0 && elapsed < config.CooldownSeconds * 1000L)
            {
                Log(config, $"[SKIP] Cooldown ({config.CooldownSeconds}s) | Trigger={triggerReason}");
                return 0;
            }
        }

        if (!isDryRun && isAuto && !PassesAutomaticGuards(config, state, isPeriodic))
        {
            return 0;
        }

        if (isAuto && !isPeriodic && config.WakeDelayMs > 0)
        {
            Thread.Sleep(config.WakeDelayMs);
        }

        var power = PowerPolicy.Read();
        var decision = config.DecidePower(power);
        if (!isDryRun && (!decision.Allowed ||
            (isPeriodic && config.PeriodicPauseOnBattery && power.Source == PowerSource.Battery)))
        {
            string reason = decision.Allowed ? "Periodic measurement paused on battery" : decision.Reason;
            string skip = $"[SKIP] Power policy: {reason} | Trigger={triggerReason}";
            WriteVerbose(isVerbose, skip);
            Log(config, skip);
            return 0;
        }

        // Snapshot brightness before opening the camera. A manual change during
        // capture must not become the new baseline for an automatic write.
        if (!isDryRun && isAuto && !PassesAutomaticGuards(config, state, isPeriodic))
            return 0;
        int beforeCapture = -1;
        if (!isDryRun && !BrightnessController.TryGetBrightness(out beforeCapture, out _))
        {
            WriteVerbose(isVerbose, "[SKIP] Cannot read brightness before measurement.");
            return 3;
        }
        if (!WebcamLightSensor.TryMeasure(config, out var measurement, out string? camError) || measurement is null)
        {
            string msg = I18n.T(
                $"[ERR] Webcam measurement failed ({triggerReason}): {camError}",
                $"[ERR] Webcam ölçümü başarısız ({triggerReason}): {camError}");
            WriteVerbose(isVerbose, msg);
            Log(config, msg);
            return 2;
        }

        int targetBrightness = config.EvaluateTargetBrightness(measurement);
        bool gotCurrent = BrightnessController.TryGetBrightness(out int currentBrightness, out string? getErr);

        WriteVerbose(isVerbose, I18n.T(
            $"Camera            : {measurement.CameraName} ({measurement.Width}x{measurement.Height})",
            $"Kamera            : {measurement.CameraName} ({measurement.Width}x{measurement.Height})"));
        WriteVerbose(isVerbose, I18n.T(
            $"Exposure Mode     : {(measurement.UsedManualExposure ? $"Fixed Manual ({measurement.ExposureValue})" : $"Auto AE ({measurement.ExposureValue?.ToString() ?? "N/A"})")}",
            $"Pozlama Modu      : {(measurement.UsedManualExposure ? $"Sabit Manuel ({measurement.ExposureValue})" : $"Otomatik AE ({measurement.ExposureValue?.ToString() ?? "N/A"})")}"));
        WriteVerbose(isVerbose, I18n.T(
            $"Raw Luminance Y   : Avg={measurement.RawMeanY:F1} | Periphery={measurement.PeripheryMeanY:F1} | Center={measurement.CenterMeanY:F1} | Effective={measurement.EffectiveY:F1} (0..255)",
            $"Ham Parlaklık Y   : Ort={measurement.RawMeanY:F1} | Çevre={measurement.PeripheryMeanY:F1} | Merkez={measurement.CenterMeanY:F1} | Efektif={measurement.EffectiveY:F1} (0..255)"));
        WriteVerbose(isVerbose, I18n.T(
            $"Noise / Shadows   : Noise={measurement.TemporalNoise:F2} | DarkPixels={measurement.DarkPixelRatio:P0}",
            $"Gürültü / Karanlık: Noise={measurement.TemporalNoise:F2} | KoyuPiksel={measurement.DarkPixelRatio:P0}"));
        WriteVerbose(isVerbose, I18n.T(
            $"Estimated Light   : ~{measurement.EstimatedLux:F1} Lux  ({measurement.ElapsedMs} ms)",
            $"Tahmini Işık      : ~{measurement.EstimatedLux:F1} Lux  ({measurement.ElapsedMs} ms)"));
        WriteVerbose(isVerbose, I18n.T(
            $"Current Brightness: {(gotCurrent ? $"{currentBrightness}%" : $"Unavailable ({getErr})")}",
            $"Mevcut Parlaklık  : {(gotCurrent ? $"%{currentBrightness}" : $"Okunamadı ({getErr})")}"));
        WriteVerbose(isVerbose, I18n.T(
            $"Target Brightness : {targetBrightness}%",
            $"Hedef Parlaklık   : %{targetBrightness}"));

        WriteVerbose(isVerbose, I18n.T(
            $"Camera controls restored and verified: {measurement.RestoredCameraControls}",
            $"Geri yüklenip doğrulanan kamera ayarı: {measurement.RestoredCameraControls}"));

        if (isDryRun)
        {
            WriteVerbose(isVerbose, I18n.T(
                "[DRY-RUN] Screen brightness was not modified.",
                "[DRY-RUN] Ekran parlaklığı değiştirilmedi."));
            return 0;
        }

        if (!gotCurrent)
        {
            WriteVerbose(isVerbose, "[SKIP] Current brightness unavailable; automatic write cancelled.");
            return 3;
        }
        if (beforeCapture != currentBrightness || (isAuto && IsSessionLocked()))
        {
            WriteVerbose(isVerbose, "[SKIP] Brightness or session changed during measurement.");
            return 0;
        }
        var constraint = decision.Constraint(power, currentBrightness);
        if (constraint is null || !PowerPolicy.IsUnchanged(constraint, PowerPolicy.Read()))
        {
            WriteVerbose(isVerbose, "[SKIP] Power status changed during measurement.");
            return 0;
        }
        targetBrightness = Math.Min(targetBrightness, constraint.Ceiling);
        if (currentBrightness <= constraint.Ceiling &&
            Math.Abs(targetBrightness - currentBrightness) < config.MinChangeThreshold)
        {
            if (!isAuto) state.ManualOverrideUntilUnixMs = 0;
            if (!RecordApplied(state, currentBrightness, out string? stateError))
                return ReportStorageFailure(args, "state.json", stateError ?? "");
            WriteVerbose(isVerbose, I18n.T(
                $"Brightness difference is below threshold ({currentBrightness}% -> {targetBrightness}%), unchanged.",
                $"Parlaklık farkı eşik değerinden küçük (%{currentBrightness} -> %{targetBrightness}), değiştirilmedi."));
            Log(config, $"[OK-NOCHANGE] Trigger={triggerReason} | EffectiveY={measurement.EffectiveY:F1} (~{measurement.EstimatedLux:F1} Lux) | Current={currentBrightness}% (Target={targetBrightness}%) | Elapsed={measurement.ElapsedMs}ms");
            return 0;
        }

        if (!BrightnessController.TrySetAutomaticBrightness(
                targetBrightness,
                currentBrightness,
                config.EffectiveTransitionMode, constraint,
                out int appliedBrightness, out string? setErr))
        {
            string errMsg = $"[ERR] SetBrightness failed ({triggerReason}): {setErr} | Target={targetBrightness}%";
            WriteVerbose(isVerbose, errMsg);
            Log(config, errMsg);
            return 3;
        }

        if (!isAuto) state.ManualOverrideUntilUnixMs = 0;
        if (!RecordApplied(state, appliedBrightness, out string? saveError))
        {
            string message = I18n.T("Brightness was verified, but runtime state could not be saved.",
                "Parlaklık doğrulandı, ancak çalışma durumu kaydedilemedi.");
            Log(config, $"[ERR] {message} {saveError}");
            WriteVerbose(isVerbose, message);
            return ReportStorageFailure(args, "state.json", message + " " + saveError);
        }
        string fromStr = gotCurrent ? $"{currentBrightness}%" : "?";
        WriteVerbose(isVerbose, I18n.T(
            $"Success: Screen brightness verified {fromStr} -> {appliedBrightness}% (requested {targetBrightness}%).",
            $"Başarılı: Ekran parlaklığı {fromStr} -> %{appliedBrightness} olarak doğrulandı (hedef %{targetBrightness})."));
        Log(config, $"[OK] Trigger={triggerReason} | Camera='{measurement.CameraName}' | EffectiveY={measurement.EffectiveY:F1} (~{measurement.EstimatedLux:F1} Lux) | Brightness: {fromStr} -> {appliedBrightness}% | Requested={targetBrightness}% | Elapsed={measurement.ElapsedMs}ms");
        return 0;
    }

    /// <summary>
    /// Periodic runs are skipped when the session is locked, the user is idle,
    /// or the user has manually changed brightness since our last adjustment.
    /// </summary>
    private static bool PassesAutomaticGuards(AppConfig config, RunState state, bool isPeriodic)
    {
        if (IsSessionLocked())
        {
            Log(config, "[SKIP] Automatic: session locked");
            return false;
        }

        if (isPeriodic && config.PeriodicSkipWhenIdleMinutes > 0)
        {
            double idleMin = GetIdleTime().TotalMinutes;
            if (idleMin >= config.PeriodicSkipWhenIdleMinutes)
            {
                Log(config, $"[SKIP] Automatic: user idle {idleMin:F0} min");
                return false;
            }
        }

        if (!config.RespectManualOverride)
        {
            return true;
        }

        if (state.ManualOverrideUntilUnixMs > NowMs)
        {
            Log(config, "[SKIP] Automatic: manual brightness override pause active");
            return false;
        }

        if (state.LastAppliedBrightness < 0) return true;
        if (!BrightnessController.TryGetBrightness(out int cur, out _))
        {
            Log(config, "[SKIP] Automatic: cannot verify manual override");
            return false;
        }
        if (Math.Abs(cur - state.LastAppliedBrightness) > ManualChangeTolerance)
        {
            state.ManualOverrideUntilUnixMs = NowMs + config.ManualOverridePauseMinutes * 60_000L;
            state.LastAppliedBrightness = cur;
            if (!state.TrySave(out string? stateError))
                Log(config, $"[ERR] State save failed: {stateError}");
            Log(config, $"[SKIP] Automatic: manual change detected ({cur}%), pausing {config.ManualOverridePauseMinutes} min");
            return false;
        }

        return true;
    }

    private static bool IsSessionLocked()
    {
        IntPtr h = OpenInputDesktop(0, false, 0x0100 /* DESKTOP_SWITCHDESKTOP */);
        if (h == IntPtr.Zero)
        {
            return true;
        }
        CloseDesktop(h);
        return false;
    }

    private static TimeSpan GetIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }
        uint idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(idleMs);
    }

    private static bool RecordApplied(RunState state, int brightness, out string? error)
    {
        state.LastRunUnixMs = NowMs;
        state.LastAppliedBrightness = brightness;
        return state.TrySave(out error);
    }

    internal static bool RecordAppliedBrightness(int brightness, out string? error, int manualPauseMinutes = 0)
    {
        try
        {
            var state = RunState.Load();
            state.ManualOverrideUntilUnixMs = manualPauseMinutes > 0 ? NowMs + manualPauseMinutes * 60_000L : 0;
            return RecordApplied(state, brightness, out error);
        }
        catch (Exception ex) when (AtomicJsonFile.IsStorageError(ex))
        {
            error = ex.Message;
            return false;
        }
    }

    private static int ReportStorageFailure(string[] args, string file, string error)
    {
        string message = I18n.T(
            $"{file}: safe storage operation failed. Existing file preserved. {error}",
            $"{file}: güvenli dosya işlemi başarısız. Mevcut dosya korundu. {error}");
        if (args.Length == 0 || args.Any(a => a is "--gui" or "--panel"))
            System.Windows.Forms.MessageBox.Show(message, "AutoCamBrightness",
                System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        else
        {
            AttachParentConsoleIfNeeded();
            WriteVerbose(true, message);
            System.Diagnostics.Trace.TraceError(message);
        }
        return 4;
    }

    private static int InstallTasks(AppConfig config)
    {
        bool ok = TaskSchedulerHelper.InstallMainTask(out string? err);
        Console.WriteLine(ok
            ? I18n.T($"Startup/wake task registered: {TaskSchedulerHelper.MainTaskName}", $"Açılış/uyanış görevi tanımlandı: {TaskSchedulerHelper.MainTaskName}")
            : I18n.T($"Failed to register startup/wake task: {err}", $"Açılış/uyanış görevi tanımlanamadı: {err}"));

        if (!ok) return 1;
        bool ok2 = TaskSchedulerHelper.ApplyPeriodicTask(config, out string? err2);
        if (config.PeriodicEnabled || !ok2)
        {
            Console.WriteLine(ok2
                ? I18n.T($"Periodic task registered: every {config.PeriodicIntervalMinutes} min", $"Periyodik görev tanımlandı: her {config.PeriodicIntervalMinutes} dakikada bir")
                : I18n.T($"Failed to register periodic task: {err2}", $"Periyodik görev tanımlanamadı: {err2}"));
        }
        Console.WriteLine(I18n.T($"Executable: {Environment.ProcessPath}", $"Çalıştırılacak dosya: {Environment.ProcessPath}"));
        return ok && ok2 ? 0 : 1;
    }

    private static int UninstallTasks()
    {
        bool ok = true;
        foreach (string name in new[] { TaskSchedulerHelper.MainTaskName, TaskSchedulerHelper.PeriodicTaskName })
        {
            if (TaskSchedulerHelper.DeleteTask(name, out string? error))
                Console.WriteLine(I18n.T($"Task absent: {name}", $"Görev mevcut değil: {name}"));
            else
            {
                ok = false;
                Console.WriteLine(I18n.T($"Task removal failed: {name}: {error}", $"Görev kaldırılamadı: {name}: {error}"));
            }
        }
        return ok ? 0 : 1;
    }

    private static void AttachParentConsoleIfNeeded()
    {
        try
        {
            if (!Console.IsOutputRedirected)
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
            }
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // Ignore console attach issues
        }
    }

    private static void PrintHelp()
    {
        if (I18n.IsTr)
        {
            Console.WriteLine("AutoCamBrightness — Dahili Webcam ile Otomatik Ekran Parlaklığı");
            Console.WriteLine("Kullanım:");
            Console.WriteLine("  AutoCamBrightness.exe                 Kontrol ve Kalibrasyon arayüzünü açar");
            Console.WriteLine("  AutoCamBrightness.exe --now           Penceresiz anlık ölçüm ve parlaklık ayarı");
            Console.WriteLine("  AutoCamBrightness.exe --auto          Açılış/uyanış modu (gecikme + cooldown)");
            Console.WriteLine("  AutoCamBrightness.exe --periodic      Periyodik mod (kilit/boşta/manuel ayar korumalı)");
            Console.WriteLine("  AutoCamBrightness.exe --test          Detaylı konsol çıktısıyla ölçüm ve ayar");
            Console.WriteLine("  AutoCamBrightness.exe --dry-run       Parlaklığı değiştirmeden sadece ölçüm");
            Console.WriteLine("  AutoCamBrightness.exe --brightness-status  Ekran parlaklığını ve yöntemi oku");
            Console.WriteLine("  AutoCamBrightness.exe --power-status       Güç politikasını oku");
            Console.WriteLine("  AutoCamBrightness.exe --task-status        Görev durumlarını oku");
            Console.WriteLine("  AutoCamBrightness.exe --install-task  Görev Zamanlayıcı görevlerini kurar/günceller");
            Console.WriteLine("  AutoCamBrightness.exe --uninstall-task Tüm görevleri kaldırır");
            Console.WriteLine("  AutoCamBrightness.exe --lang en       Dili geçici olarak seçer (en | tr | auto)");
        }
        else
        {
            Console.WriteLine("AutoCamBrightness — Webcam-Based Ambient Screen Brightness for Windows");
            Console.WriteLine("Usage:");
            Console.WriteLine("  AutoCamBrightness.exe                 Open Control & Calibration GUI");
            Console.WriteLine("  AutoCamBrightness.exe --now           Silent one-shot measurement & adjustment");
            Console.WriteLine("  AutoCamBrightness.exe --auto          Startup/wake mode (wake delay + cooldown)");
            Console.WriteLine("  AutoCamBrightness.exe --periodic      Periodic mode (skips when locked/idle/manually overridden)");
            Console.WriteLine("  AutoCamBrightness.exe --test          Measure & adjust with verbose output");
            Console.WriteLine("  AutoCamBrightness.exe --dry-run       Measure only, do not change brightness");
            Console.WriteLine("  AutoCamBrightness.exe --brightness-status  Read brightness and backend without writing");
            Console.WriteLine("  AutoCamBrightness.exe --power-status       Read power policy");
            Console.WriteLine("  AutoCamBrightness.exe --task-status        Read scheduled task status");
            Console.WriteLine("  AutoCamBrightness.exe --install-task  Register/update Task Scheduler tasks");
            Console.WriteLine("  AutoCamBrightness.exe --uninstall-task Remove all scheduled tasks");
            Console.WriteLine("  AutoCamBrightness.exe --lang en       Override language (en | tr | auto)");
        }
    }

    private static string LogPath => Path.Combine(AppConfig.AppDirectory, "last_runs.log");

    private static void WriteVerbose(bool enabled, string text)
    {
        if (!enabled) return;
        try
        {
            Console.WriteLine(text);
        }
        catch
        {
            // Ignore if no stdout attached
        }
    }

    internal static void WriteLogEntry(AppConfig config, string line) => Log(config, line);

    private static void Log(AppConfig config, string line)
    {
        if (!config.EnableLogging) return;
        try
        {
            var fileInfo = new FileInfo(LogPath);
            if (fileInfo.Exists && fileInfo.Length > 65536)
            {
                string[] tail = File.ReadAllLines(LogPath).TakeLast(150).ToArray();
                File.WriteAllLines(LogPath, tail, Encoding.UTF8);
            }

            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}", Encoding.UTF8);
        }
        catch
        {
            // Ignore logging errors
        }
    }
}
