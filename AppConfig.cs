using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoCamBrightness;

public enum CalibrationMode
{
    DirectSensorY = 0,
    EstimatedLux = 1
}

public sealed class SensorCalibrationPoint
{
    public double SensorY { get; set; }
    public int Brightness { get; set; }
    public string Note { get; set; } = "";

    public SensorCalibrationPoint() { }
    public SensorCalibrationPoint(double sensorY, int brightness, string note = "")
    {
        SensorY = sensorY;
        Brightness = brightness;
        Note = note;
    }
}

public sealed class LuxCurvePoint
{
    public double Lux { get; set; }
    public int Brightness { get; set; }

    public LuxCurvePoint() { }
    public LuxCurvePoint(double lux, int brightness)
    {
        Lux = lux;
        Brightness = brightness;
    }
}

public sealed class AppConfig
{
    // "auto" (detect OS display language), "en", or "tr"
    public string Language { get; set; } = "auto";
    public string CameraNameFilter { get; set; } = "";
    public CalibrationMode Mode { get; set; } = CalibrationMode.DirectSensorY;

    // Camera capture & stabilization settings
    public int WarmupFrames { get; set; } = 10;
    public int SampleFrames { get; set; } = 6;
    public bool WaitForStableExposure { get; set; } = true;
    public double StabilityThresholdY { get; set; } = 1.2;
    public bool UseFixedExposureIfSupported { get; set; } = true;
    public int FixedExposureLog2Sec { get; set; } = -5; // 2^-5 = 1/32 sec
    public bool LockBacklightAndWhiteBalance { get; set; } = true;
    public int PeripheryWeightPercent { get; set; } = 75; // % weight on upper/outer room area vs center

    // Lux estimation parameters (used for display & EstimatedLux mode)
    public double LuxCalibrationScaleK { get; set; } = 15.427;
    public double LuxCalibrationGamma { get; set; } = 0.2936;

    // Brightness limits & behavior
    public int MinBrightness { get; set; } = 10;
    public int MaxBrightness { get; set; } = 100;
    public int MinChangeThreshold { get; set; } = 2;
    public BatteryBrightnessMode BatteryMode { get; set; } = BatteryBrightnessMode.Eco;
    public int BatteryMaxBrightness { get; set; } = 40;
    public EnergySaverBrightnessMode EnergySaverMode { get; set; } = EnergySaverBrightnessMode.Pause;
    internal PowerDecision DecidePower(PowerSnapshot power) =>
        PowerPolicy.Decide(power, BatteryMode, BatteryMaxBrightness, EnergySaverMode);
    public bool SmoothTransition { get; set; } = true;
    public BrightnessTransitionMode TransitionMode { get; set; } = BrightnessTransitionMode.Natural;
    [JsonIgnore]
    public BrightnessTransitionMode EffectiveTransitionMode => SmoothTransition ? TransitionMode : BrightnessTransitionMode.Instant;
    public int WakeDelayMs { get; set; } = 1200;
    public int CooldownSeconds { get; set; } = 12;
    public bool EnableLogging { get; set; } = true;
    public bool FirstRunPromptShown { get; set; } = false;

    // Periodic re-measurement (separate scheduled task, no background process)
    public bool PeriodicEnabled { get; set; } = false;
    public int PeriodicIntervalMinutes { get; set; } = 5;
    public bool PeriodicPauseOnBattery { get; set; } = false;
    public int PeriodicSkipWhenIdleMinutes { get; set; } = 10; // 0 = never skip
    public bool RespectManualOverride { get; set; } = true;
    public int ManualOverridePauseMinutes { get; set; } = 30;

    // Direct camera Y (0..255) -> Screen Brightness (%) calibration table
    public List<SensorCalibrationPoint> SensorCurve { get; set; } = CreateDefaultSensorCurve();

    public static List<SensorCalibrationPoint> CreateDefaultSensorCurve() =>
    [
        new(0.0, 10, I18n.T("0 Lux (Dark)", "0 Lux (Karanlık)")),
        new(24.0, 40, I18n.T("~15-20 Lux (Dim Room)", "~15-20 Lux (Loş Oda)")),
        new(46.5, 70, I18n.T("44 Lux (Normal Indoor)", "44 Lux (Normal Oda)")),
        new(64.0, 100, I18n.T("80+ Lux (Bright)", "80+ Lux (Aydınlık)"))
    ];

    // Lux -> Screen Brightness (%) table (used when Mode == EstimatedLux)
    public List<LuxCurvePoint> LuxBrightnessCurve { get; set; } =
    [
        new(0, 10),
        new(44, 70),
        new(50, 70),
        new(80, 100)
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string AppDirectory => PackageHelper.DataDirectory;

    public static string ConfigPath => Path.Combine(AppDirectory, "config.json");

    private string? _revision;

    public static AppConfig LoadOrCreate()
    {
        var loaded = AtomicJsonFile.Read<AppConfig>(ConfigPath, JsonOptions);
        if (loaded is not null)
        {
            loaded.Value._revision = loaded.Revision;
            loaded.Value.Validate();
            return loaded.Value;
        }

        var def = new AppConfig();
        def.Validate();
        if (def.TrySave(out string? error)) return def;
        // Another process may have initialized the file while we waited.
        loaded = AtomicJsonFile.Read<AppConfig>(ConfigPath, JsonOptions);
        if (loaded is not null)
        {
            loaded.Value._revision = loaded.Revision;
            loaded.Value.Validate();
            return loaded.Value;
        }
        throw new IOException(error ?? "Cannot initialize configuration.");
    }

    public bool TrySave(out string? error)
    {
        Validate();
        if (!AtomicJsonFile.TrySave(ConfigPath, this, _revision, out var revision, out error, JsonOptions))
            return false;
        _revision = revision;
        return true;
    }

    // Deep snapshot for background camera/brightness work; no disk writes.
    public AppConfig Snapshot() =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)
        ?? throw new InvalidOperationException("Cannot copy configuration.");

    public void Validate()
    {
        Language = (Language ?? "auto").Trim().ToLowerInvariant();
        if (Language is not ("auto" or "en" or "tr"))
        {
            Language = "auto";
        }
        if (!Enum.IsDefined(Mode)) throw new JsonException("Unknown calibration mode.");
        if (SensorCurve?.Any(p => p is null) == true || LuxBrightnessCurve?.Any(p => p is null) == true)
            throw new JsonException("Calibration curves must not contain null entries.");
        I18n.ApplyLanguageSetting(Language);

        WarmupFrames = Math.Clamp(WarmupFrames, 2, 40);
        SampleFrames = Math.Clamp(SampleFrames, 1, 25);
        StabilityThresholdY = Math.Clamp(StabilityThresholdY, 0.2, 10.0);
        FixedExposureLog2Sec = Math.Clamp(FixedExposureLog2Sec, -11, -1);
        PeripheryWeightPercent = Math.Clamp(PeripheryWeightPercent, 0, 100);

        if (!Enum.IsDefined(TransitionMode)) throw new JsonException("Unknown brightness transition mode.");
        MinBrightness = Math.Clamp(MinBrightness, 0, 100);
        MaxBrightness = Math.Clamp(MaxBrightness, MinBrightness, 100);
        MinChangeThreshold = Math.Clamp(MinChangeThreshold, 0, 25);
        if (!Enum.IsDefined(BatteryMode) || !Enum.IsDefined(EnergySaverMode))
            throw new JsonException("Unknown power management mode.");
        BatteryMaxBrightness = Math.Clamp(BatteryMaxBrightness, 1, 100);
        WakeDelayMs = Math.Clamp(WakeDelayMs, 0, 15000);
        CooldownSeconds = Math.Clamp(CooldownSeconds, 0, 300);
        PeriodicIntervalMinutes = Math.Clamp(PeriodicIntervalMinutes, 1, 240);
        PeriodicSkipWhenIdleMinutes = Math.Clamp(PeriodicSkipWhenIdleMinutes, 0, 240);
        ManualOverridePauseMinutes = Math.Clamp(ManualOverridePauseMinutes, 1, 600);
        LuxCalibrationScaleK = Math.Clamp(LuxCalibrationScaleK, 1.0, 100.0);
        LuxCalibrationGamma = Math.Clamp(LuxCalibrationGamma, 0.1, 1.5);

        if (SensorCurve is null || SensorCurve.Count == 0)
        {
            SensorCurve =
            [
                new(0.0, MinBrightness, "0 Lux (Karanlık)"),
                new(46.5, 70, "44 Lux (Normal Oda)"),
                new(64.0, MaxBrightness, "Aydınlık")
            ];
        }
        else
        {
            foreach (var p in SensorCurve)
            {
                p.SensorY = Math.Round(Math.Clamp(p.SensorY, 0.0, 255.0), 1);
                p.Brightness = Math.Clamp(p.Brightness, 0, 100);
                p.Note ??= "";
            }
            SensorCurve = SensorCurve.OrderBy(p => p.SensorY).ToList();
        }

        if (LuxBrightnessCurve is null || LuxBrightnessCurve.Count == 0)
        {
            LuxBrightnessCurve =
            [
                new(0, MinBrightness),
                new(44, 70),
                new(50, 70),
                new(80, MaxBrightness)
            ];
        }
        else
        {
            foreach (var p in LuxBrightnessCurve)
            {
                p.Lux = Math.Round(Math.Max(0.0, p.Lux), 1);
                p.Brightness = Math.Clamp(p.Brightness, 0, 100);
            }
            LuxBrightnessCurve = LuxBrightnessCurve.OrderBy(p => p.Lux).ToList();
        }
    }

    public int EvaluateTargetBrightness(LightMeasurement measurement)
    {
        if (Mode == CalibrationMode.DirectSensorY)
        {
            return EvaluateDirectSensorY(measurement.EffectiveY);
        }
        return EvaluateLux(measurement.EstimatedLux);
    }

    public int EvaluateDirectSensorY(double sensorY)
    {
        double y = Math.Clamp(sensorY, 0.0, 255.0);
        var pts = SensorCurve;
        if (pts.Count == 0) return Math.Clamp(50, MinBrightness, MaxBrightness);

        double raw;
        if (y <= pts[0].SensorY)
        {
            raw = pts[0].Brightness;
        }
        else if (y >= pts[^1].SensorY)
        {
            raw = pts[^1].Brightness;
        }
        else
        {
            raw = pts[^1].Brightness;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                var a = pts[i];
                var b = pts[i + 1];
                if (y >= a.SensorY && y <= b.SensorY)
                {
                    double span = b.SensorY - a.SensorY;
                    double t = span > 1e-6 ? (y - a.SensorY) / span : 0.0;
                    raw = a.Brightness + t * (b.Brightness - a.Brightness);
                    break;
                }
            }
        }

        return Math.Clamp((int)Math.Round(raw), MinBrightness, MaxBrightness);
    }

    public int EvaluateLux(double estimatedLux)
    {
        double lx = Math.Max(0.0, estimatedLux);
        var pts = LuxBrightnessCurve;
        if (pts.Count == 0) return Math.Clamp(50, MinBrightness, MaxBrightness);

        double raw;
        if (lx <= pts[0].Lux)
        {
            raw = pts[0].Brightness;
        }
        else if (lx >= pts[^1].Lux)
        {
            raw = pts[^1].Brightness;
        }
        else
        {
            raw = pts[^1].Brightness;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                var a = pts[i];
                var b = pts[i + 1];
                if (lx >= a.Lux && lx <= b.Lux)
                {
                    double span = b.Lux - a.Lux;
                    double t = span > 1e-6 ? (lx - a.Lux) / span : 0.0;
                    raw = a.Brightness + t * (b.Brightness - a.Brightness);
                    break;
                }
            }
        }

        return Math.Clamp((int)Math.Round(raw), MinBrightness, MaxBrightness);
    }

    public static void RecalculateLuxCurveFit(
        double y1, double lux1,
        double y2, double lux2,
        out double scaleK,
        out double gamma)
    {
        // Solve y = K * lux^gamma from two positive calibration points (lux1 < lux2, y1 < y2)
        if (lux1 > 0.05 && lux2 > lux1 * 1.1 && y1 > 1.0 && y2 > y1 + 1.0)
        {
            gamma = Math.Log(y2 / y1) / Math.Log(lux2 / lux1);
            gamma = Math.Clamp(gamma, 0.12, 1.20);
            scaleK = y1 / Math.Pow(lux1, gamma);
            scaleK = Math.Clamp(scaleK, 1.0, 120.0);
        }
        else
        {
            scaleK = 15.427;
            gamma = 0.2936;
        }
    }
}
