using System.Runtime.InteropServices;

namespace AutoCamBrightness;

public sealed record LightMeasurement(
    string CameraName,
    int Width,
    int Height,
    bool UsedManualExposure,
    int? ExposureValue,
    double RawMeanY,
    double PeripheryMeanY,
    double CenterMeanY,
    double EffectiveY,
    double TemporalNoise,
    double DarkPixelRatio,
    double EstimatedLux,
    long ElapsedMs,
    int RestoredCameraControls = 0
);

public static unsafe class WebcamLightSensor
{
    private const uint MF_VERSION = 0x00020070;
    private const uint MFSTARTUP_LITE = 1;
    private const uint MF_SOURCE_READER_FIRST_VIDEO_STREAM = 0xFFFFFFFC;
    private const uint MF_SOURCE_READER_MEDIASOURCE = 0xFFFFFFFF;

    private const int CameraControl_Exposure = 4;
    private const int VideoProcAmp_WhiteBalance = 4;
    private const int VideoProcAmp_BacklightCompensation = 8;
    private const int VideoProcAmp_Gain = 9;
    private const int Flags_Auto = 0x0001;
    private const int Flags_Manual = 0x0002;

    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE = new("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");
    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID = new("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");
    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME = new("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");
    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_HW_SOURCE = new("de7046ba-54d6-4487-a2a4-ec7c0d1bd163");
    private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK = new("58f0aad8-22bf-4f8a-bb3d-d2c4978c6e2f");
    private static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");

    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_ARGB32 = new("00000015-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_YUY2 = new("32595559-0000-0010-8000-00AA00389B71");

    private static readonly Guid IID_IMFMediaSource = new("279a808d-aec7-40c8-9c6b-a6b492c78a66");
    private static readonly Guid IID_IAMCameraControl = new("C6E13370-30AC-11d0-A18C-00A0C9118956");
    private static readonly Guid IID_IAMVideoProcAmp = new("C6E13360-30AC-11d0-A18C-00A0C9118956");

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out IntPtr ppMFAttributes, uint cInitialSize);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IntPtr ppMFType);

    [DllImport("mf.dll", ExactSpelling = true)]
    private static extern int MFEnumDeviceSources(IntPtr pAttributes, out IntPtr pppSourceActivate, out uint pcSourceActivate);

    [DllImport("mfreadwrite.dll", ExactSpelling = true)]
    private static extern int MFCreateSourceReaderFromMediaSource(IntPtr pMediaSource, IntPtr pAttributes, out IntPtr ppSourceReader);

    public static List<string> ListCameraNames() => CameraWorker.ListNames();

    internal static List<string> ListCameraNamesInWorker(CameraDeadline deadline)
    {
        deadline.ThrowIfExpired();
        if (CameraMeasurementGate.TryAcquire(out var lease) != CameraGateStatus.Acquired) return [];
        using (lease) return EnumerateCameraNames(deadline);
    }

    private static List<string> EnumerateCameraNames(CameraDeadline deadline)
    {
        var names = new List<string>();
        if (MFStartup(MF_VERSION, MFSTARTUP_LITE) < 0)
        {
            return names;
        }

        IntPtr pEnumAttr = IntPtr.Zero;
        IntPtr ppDevices = IntPtr.Zero;
        uint count = 0;

        try
        {
            if (MFCreateAttributes(out pEnumAttr, 1) >= 0 &&
                AttrSetGUID(pEnumAttr, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID) >= 0 &&
                MFEnumDeviceSources(pEnumAttr, out ppDevices, out count) >= 0 &&
                ppDevices != IntPtr.Zero)
            {
                var devices = (IntPtr*)ppDevices;
                for (int i = 0; i < (int)count; i++)
                {
                    deadline.ThrowIfExpired();
                    string? name = GetFriendlyName(devices[i]);
                    if (!string.IsNullOrWhiteSpace(name) && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        names.Add(name);
                    }
                }
            }
        }
        finally
        {
            if (ppDevices != IntPtr.Zero)
            {
                var devices = (IntPtr*)ppDevices;
                for (int i = 0; i < (int)count; i++)
                {
                    IntPtr dev = devices[i];
                    SafeRelease(ref dev);
                }
                Marshal.FreeCoTaskMem(ppDevices);
            }
            SafeRelease(ref pEnumAttr);
            MFShutdown();
        }

        return names;
    }

    public static bool TryMeasure(AppConfig config, out LightMeasurement? measurement, out string? error)
    {
        var result = CameraWorker.Measure(config);
        measurement = result.Ok ? result.Measurement : null;
        error = result.Error;
        return result.Ok && measurement is not null;
    }

    internal static bool TryMeasureInWorker(AppConfig config, CameraDeadline deadline,
        out LightMeasurement? measurement, out string? error)
    {
        measurement = null;
        error = null;

        deadline.ThrowIfExpired();
        CameraGateStatus gateStatus = CameraMeasurementGate.TryAcquire(out var lease);
        if (gateStatus != CameraGateStatus.Acquired)
        {
            error = gateStatus switch
            {
                CameraGateStatus.Busy => I18n.T(
                    "Another AutoCamBrightness measurement is in progress; skipped.",
                    "Başka bir AutoCamBrightness ölçümü sürüyor; atlandı."),
                CameraGateStatus.Abandoned => I18n.T(
                    "Previous measurement ended unexpectedly. Check camera settings before retrying.",
                    "Önceki ölçüm beklenmedik biçimde sonlandı. Tekrar denemeden kamera ayarlarını kontrol edin."),
                _ => I18n.T("Could not acquire the camera measurement lock.",
                    "Kamera ölçüm kilidi alınamadı.")
            };
            return false;
        }

        using (lease)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                deadline.ThrowIfExpired();
                bool measured = TryMeasureOnce(config, deadline, out measurement, out error, out bool restoreFailed);
                if (restoreFailed)
                {
                    measurement = null;
                    return false; // Never retry with uncertain camera state.
                }
                deadline.ThrowIfExpired();
                if (measured) return true;
                if (attempt < 2) Thread.Sleep(700);
            }
            return false;
        }
    }

    private static bool TryMeasureOnce(AppConfig config, CameraDeadline deadline, out LightMeasurement? measurement,
        out string? error, out bool restoreFailed)
    {
        measurement = null;
        error = null;
        restoreFailed = false;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        int hr = MFStartup(MF_VERSION, MFSTARTUP_LITE);
        if (hr < 0)
        {
            error = I18n.T($"MFStartup failed (0x{hr:X8}).", $"MFStartup başarısız oldu (0x{hr:X8}).");
            return false;
        }

        IntPtr pEnumAttr = IntPtr.Zero;
        IntPtr ppDevices = IntPtr.Zero;
        uint deviceCount = 0;
        IntPtr pMediaSource = IntPtr.Zero;
        IntPtr pReaderAttr = IntPtr.Zero;
        IntPtr pSourceReader = IntPtr.Zero;
        IntPtr pCamControl = IntPtr.Zero;
        IntPtr pProcAmp = IntPtr.Zero;

        var controls = new CameraControlTransaction();
        int selectedIndex = -1;

        try
        {
            deadline.ThrowIfExpired();
            hr = MFCreateAttributes(out pEnumAttr, 1);
            if (hr < 0)
            {
                error = I18n.T($"MFCreateAttributes failed (0x{hr:X8}).", $"MFCreateAttributes başarısız (0x{hr:X8}).");
                return false;
            }

            hr = AttrSetGUID(pEnumAttr, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID);
            if (hr < 0)
            {
                error = I18n.T($"Failed to set VIDCAP attribute (0x{hr:X8}).", $"VIDCAP özniteliği ayarlanamadı (0x{hr:X8}).");
                return false;
            }

            deadline.ThrowIfExpired();
            hr = MFEnumDeviceSources(pEnumAttr, out ppDevices, out deviceCount);
            if (hr < 0 || deviceCount == 0 || ppDevices == IntPtr.Zero)
            {
                error = I18n.T("No active webcam device found on the system.", "Sistemde aktif bir webcam bulunamadı.");
                return false;
            }

            var devices = (IntPtr*)ppDevices;
            var cameras = new List<CameraCandidate>();
            for (int i = 0; i < (int)deviceCount; i++)
            {
                deadline.ThrowIfExpired();
                string name = GetFriendlyName(devices[i]) ?? $"Camera #{i}";
                bool? hardware = AttrGetUINT32(devices[i], MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_HW_SOURCE,
                    out uint hw) >= 0 ? hw != 0 : null;
                string? symbolicLink = GetAttributeString(devices[i], MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK);
                string? enumerator = CameraDeviceMetadata.GetEnumerator(symbolicLink);
                cameras.Add(new CameraCandidate(i, name, hardware, enumerator));
            }

            var selection = CameraSelection.Select(cameras, config.CameraNameFilter);
            if (selection.Camera is null)
            {
                error = selection.Status switch
                {
                    CameraSelectionStatus.FilterNotFound => I18n.T(
                        $"No camera matched filter ('{config.CameraNameFilter}').",
                        $"Filtreyle eşleşen kamera bulunamadı ('{config.CameraNameFilter}')."),
                    CameraSelectionStatus.AmbiguousFilter => I18n.T(
                        "Multiple cameras match the selected name. Choose a unique camera name in Advanced Settings.",
                        "Birden fazla kamera seçilen adla eşleşiyor. Gelişmiş Ayarlar'da benzersiz bir kamera adı seçin."),
                    CameraSelectionStatus.MultipleAutomaticCameras => I18n.T(
                        "Multiple physical cameras found. Select a camera explicitly in Advanced Settings.",
                        "Birden fazla fiziksel kamera bulundu. Gelişmiş Ayarlar'da kamerayı açıkça seçin."),
                    _ => I18n.T(
                        "No suitable physical camera could be identified safely. Select a camera explicitly in Advanced Settings.",
                        "Uygun fiziksel kamera güvenle belirlenemedi. Gelişmiş Ayarlar'da kamerayı açıkça seçin.")
                };
                return false;
            }

            selectedIndex = selection.Camera.Index;
            string selectedName = selection.Camera.Name;

            deadline.ThrowIfExpired();
            hr = ActivateMediaSource(devices[selectedIndex], out pMediaSource);
            if (hr < 0 || pMediaSource == IntPtr.Zero)
            {
                if (hr == unchecked((int)0x80070005))
                {
                    error = I18n.T(
                        "Camera access denied (0x80070005). Please enable 'Let desktop apps access your camera' in Windows Settings > Privacy & security > Camera.",
                        "Kamera erişimi reddedildi (0x80070005). Lütfen Windows Ayarlar > Gizlilik ve Güvenlik > Kamera menüsünden masaüstü uygulamalarının kameraya erişimine izin verin.");
                }
                else
                {
                    error = I18n.T(
                        $"Could not open webcam or it is currently in use by another app (0x{hr:X8}).",
                        $"Kamera açılamadı veya başka bir uygulama tarafından kullanılıyor (0x{hr:X8}).");
                }
                return false;
            }

            hr = MFCreateAttributes(out pReaderAttr, 1);
            if (hr >= 0)
            {
                AttrSetUINT32(pReaderAttr, MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1);
            }

            deadline.ThrowIfExpired();
            hr = MFCreateSourceReaderFromMediaSource(pMediaSource, pReaderAttr, out pSourceReader);
            if (hr < 0 || pSourceReader == IntPtr.Zero)
            {
                error = I18n.T($"Failed to create IMFSourceReader (0x{hr:X8}).", $"IMFSourceReader oluşturulamadı (0x{hr:X8}).");
                return false;
            }

            deadline.ThrowIfExpired();
            ConfigureOptimalVideoFormat(pSourceReader, out int width, out int height, out Guid activeSubtype);
            deadline.ThrowIfExpired();
            if (width <= 0 || height <= 0)
            {
                error = I18n.T("Could not read webcam video resolution.", "Kamera görüntü çözünürlüğü okunamadı.");
                return false;
            }

            // Never change a camera property unless its current mode/value
            // were successfully read and can be restored.
            bool usedManualExposure = false;
            int? reportedExposure = null;

            if (ReaderGetService(pSourceReader, IID_IAMCameraControl, out pCamControl) >= 0 && pCamControl != IntPtr.Zero)
            {
                if (ControlGet(pCamControl, CameraControl_Exposure, out int exp, out _) >= 0)
                    reportedExposure = exp;

                if (config.UseFixedExposureIfSupported)
                {
                    var status = TryConfigureControl(controls, deadline, pCamControl, CameraControl_Exposure,
                        "Exposure", config.FixedExposureLog2Sec, out int targetExp);
                    if (status == CameraControlApplyStatus.Failed)
                    {
                        error = ControlApplyError("Exposure");
                        return false;
                    }
                    if (status == CameraControlApplyStatus.Applied)
                    {
                        usedManualExposure = true;
                        reportedExposure = targetExp;
                    }
                }
            }

            if (ReaderGetService(pSourceReader, IID_IAMVideoProcAmp, out pProcAmp) >= 0 &&
                pProcAmp != IntPtr.Zero)
            {
                if (usedManualExposure && TryConfigureControl(controls, deadline, pProcAmp,
                        VideoProcAmp_Gain, "Gain", null, out _) == CameraControlApplyStatus.Failed)
                {
                    error = ControlApplyError("Gain");
                    return false;
                }

                if (config.LockBacklightAndWhiteBalance)
                {
                    if (TryConfigureControl(controls, deadline, pProcAmp, VideoProcAmp_BacklightCompensation,
                            "Backlight", 0, out _) == CameraControlApplyStatus.Failed)
                    {
                        error = ControlApplyError("Backlight");
                        return false;
                    }
                    if (TryConfigureControl(controls, deadline, pProcAmp, VideoProcAmp_WhiteBalance,
                            "White balance", null, out _) == CameraControlApplyStatus.Failed)
                    {
                        error = ControlApplyError("White balance");
                        return false;
                    }
                }
            }

            int maxSettleExtra = config.WaitForStableExposure ? 16 : 0;
            int totalToRead = config.WarmupFrames + config.SampleFrames;
            int collected = 0;
            int validFramesSeen = 0;
            int settleCount = 0;
            bool settled = !config.WaitForStableExposure;
            double? prevWarmupMeanY = null;
            int maxReadAttempts = totalToRead + maxSettleExtra + 24;

            double sumRawY = 0;
            double sumPeripheryY = 0;
            double sumCenterY = 0;
            double sumDarkRatio = 0;
            double sumTemporalNoise = 0;
            int noisePairs = 0;
            byte[]? prevGrid = null;

            for (int iter = 0; iter < maxReadAttempts && collected < config.SampleFrames; iter++)
            {
                deadline.ThrowIfExpired();
                hr = ReaderReadSample(
                    pSourceReader,
                    MF_SOURCE_READER_FIRST_VIDEO_STREAM,
                    0,
                    out _,
                    out uint streamFlags,
                    out _,
                    out IntPtr pSample);

                if (hr < 0)
                {
                    SafeRelease(ref pSample);
                    error = I18n.T($"Failed to read frame from webcam (0x{hr:X8}).", $"Kameradan kare okunamadı (0x{hr:X8}).");
                    return false;
                }

                if (pSample == IntPtr.Zero)
                {
                    deadline.ThrowIfExpired();
                    if ((streamFlags & 0x00000001) != 0)
                    {
                        error = I18n.T("Webcam reported a stream error.", "Kamera akış hatası bildirdi.");
                        return false;
                    }
                    Thread.Sleep(15);
                    continue;
                }

                try
                {
                    deadline.ThrowIfExpired();
                    if (!AnalyzeSampleFrame(
                            pSample,
                            width,
                            height,
                            activeSubtype,
                            ref prevGrid,
                            out double frameMeanY,
                            out double framePeripheryY,
                            out double frameCenterY,
                            out double frameDarkRatio,
                            out double? frameNoise))
                    {
                        continue;
                    }

                    validFramesSeen++;

                    if (validFramesSeen <= config.WarmupFrames)
                    {
                        prevWarmupMeanY = frameMeanY;
                        continue;
                    }

                    if (!settled && validFramesSeen <= config.WarmupFrames + maxSettleExtra)
                    {
                        if (prevWarmupMeanY.HasValue && Math.Abs(frameMeanY - prevWarmupMeanY.Value) <= config.StabilityThresholdY)
                        {
                            settleCount++;
                            if (settleCount >= 2)
                            {
                                settled = true;
                            }
                        }
                        else
                        {
                            settleCount = 0;
                        }
                        prevWarmupMeanY = frameMeanY;
                        if (!settled)
                        {
                            continue;
                        }
                    }

                    sumRawY += frameMeanY;
                    sumPeripheryY += framePeripheryY;
                    sumCenterY += frameCenterY;
                    sumDarkRatio += frameDarkRatio;
                    if (frameNoise.HasValue)
                    {
                        sumTemporalNoise += frameNoise.Value;
                        noisePairs++;
                    }
                    collected++;
                }
                finally
                {
                    SafeRelease(ref pSample);
                }
            }

            deadline.ThrowIfExpired();
            if (collected == 0)
            {
                error = I18n.T("Could not capture any valid video frame from webcam.", "Kameradan geçerli görüntü karesi alınamadı.");
                return false;
            }

            // Re-read exposure if in auto mode in case camera updated AE value
            if (!usedManualExposure && pCamControl != IntPtr.Zero)
            {
                if (ControlGet(pCamControl, CameraControl_Exposure, out int curExp, out _) >= 0)
                {
                    reportedExposure = curExp;
                }
            }

            double avgRawY = sumRawY / collected;
            double avgPeripheryY = sumPeripheryY / collected;
            double avgCenterY = sumCenterY / collected;
            double avgDarkRatio = sumDarkRatio / collected;
            double avgNoise = noisePairs > 0 ? sumTemporalNoise / noisePairs : 0.0;

            double estimatedLux = ComputeEstimatedLux(
                avgPeripheryY,
                avgCenterY,
                avgDarkRatio,
                avgNoise,
                usedManualExposure,
                reportedExposure,
                config.PeripheryWeightPercent,
                config.LuxCalibrationScaleK,
                config.LuxCalibrationGamma,
                out double effectiveY);

            sw.Stop();
            measurement = new LightMeasurement(
                selectedName,
                width,
                height,
                usedManualExposure,
                reportedExposure,
                Math.Round(avgRawY, 2),
                Math.Round(avgPeripheryY, 2),
                Math.Round(avgCenterY, 2),
                Math.Round(effectiveY, 2),
                Math.Round(avgNoise, 2),
                Math.Round(avgDarkRatio, 3),
                Math.Round(estimatedLux, 1),
                sw.ElapsedMilliseconds);

            return true;
        }
        finally
        {
            // Keep the measurement lock until all restore attempts and COM
            // cleanup complete. Report unverified restoration as a failed measurement.
            var restore = controls.Restore();
            if (restore.FailedControls.Count != 0)
            {
                restoreFailed = true;
                measurement = null;
                string names = string.Join(", ", restore.FailedControls);
                string restoreError = I18n.T(
                    $"Camera settings could not be verified as restored ({names}). Check camera settings.",
                    $"Kamera ayarlarının geri yüklendiği doğrulanamadı ({names}). Kamera ayarlarını kontrol edin.");
                error = string.IsNullOrEmpty(error) ? restoreError : error + " " + restoreError;
            }
            else if (measurement is not null)
            {
                measurement = measurement with { RestoredCameraControls = restore.VerifiedCount };
            }

            SafeRelease(ref pProcAmp);
            SafeRelease(ref pCamControl);
            SafeRelease(ref pSourceReader);
            SafeRelease(ref pReaderAttr);

            if (pMediaSource != IntPtr.Zero)
            {
                MediaSourceShutdown(pMediaSource);
                SafeRelease(ref pMediaSource);
            }

            if (ppDevices != IntPtr.Zero)
            {
                var devices = (IntPtr*)ppDevices;
                for (int i = 0; i < (int)deviceCount; i++)
                {
                    if (devices[i] != IntPtr.Zero)
                    {
                        if (i == selectedIndex)
                        {
                            ActivateShutdownObject(devices[i]);
                        }
                        IntPtr dev = devices[i];
                        SafeRelease(ref dev);
                    }
                }
                Marshal.FreeCoTaskMem(ppDevices);
            }

            SafeRelease(ref pEnumAttr);
            MFShutdown();
        }
    }

    private static string ControlApplyError(string name) => I18n.T(
        $"Camera control could not be applied and verified ({name}).",
        $"Kamera ayarı uygulanıp doğrulanamadı ({name}).");

    private static CameraControlApplyStatus TryConfigureControl(CameraControlTransaction controls,
        CameraDeadline deadline, IntPtr control, int property, string name, int? requested, out int target)
    {
        target = 0;
        deadline.ThrowIfExpired();
        if (ControlGetRange(control, property, out int min, out int max, out int step,
                out int def, out int caps) < 0 || min > max || (caps & Flags_Manual) == 0)
            return CameraControlApplyStatus.Unavailable;

        // Align requested values to the step advertised by the driver.
        long value = Math.Clamp(requested ?? def, min, max);
        if (step > 0)
            value = min + ((value - min) / step) * step;
        target = (int)value;

        CameraControlState? Read() => ControlGet(control, property, out int val, out int flags) >= 0
            ? new CameraControlState(val, flags) : null;
        bool Write(CameraControlState state) => ControlSet(control, property, state.Value, state.Mode) >= 0;

        return controls.TryApply(name, Read, Write, new CameraControlState(target, Flags_Manual), min, max, deadline.ThrowIfExpired);
    }

    private static double ComputeEstimatedLux(
        double peripheryY,
        double centerY,
        double darkRatio,
        double temporalNoise,
        bool usedManualExposure,
        int? reportedExposure,
        int peripheryWeightPercent,
        double scaleK,
        double gamma,
        out double effectiveY)
    {
        double basePeripheryWeight = Math.Clamp(peripheryWeightPercent / 100.0, 0.0, 1.0);
        // Mitigate laptop screen reflection off user's face in dark rooms
        double peripheryWeight = (peripheryY < 28.0 && centerY > peripheryY * 1.9)
            ? Math.Max(basePeripheryWeight, 0.85)
            : basePeripheryWeight;
        effectiveY = peripheryWeight * peripheryY + (1.0 - peripheryWeight) * centerY;

        double sensorY = effectiveY;
        if (!usedManualExposure)
        {
            // Auto-Exposure fallback: compensate for AGC noise boost & shadow ratio
            double noisePenalty = Math.Clamp((temporalNoise - 1.8) * 5.2, 0.0, 48.0);
            sensorY = Math.Max(0.0, effectiveY * (1.0 - 0.35 * darkRatio) - noisePenalty * 1.3);

            if (reportedExposure.HasValue && reportedExposure.Value <= -1 && reportedExposure.Value >= -11)
            {
                int expDiff = -5 - reportedExposure.Value;
                double expFactor = Math.Pow(1.32, Math.Clamp(expDiff, -4, 4));
                sensorY *= expFactor;
            }
        }

        if (sensorY <= 0.5)
        {
            return 0.0;
        }

        // Inverse of calibrated CMOS response: EffectiveY = scaleK * (Lux ^ gamma)
        double estLux = Math.Pow(sensorY / scaleK, 1.0 / gamma);
        return Math.Clamp(estLux, 0.0, 10000.0);
    }

    private static bool AnalyzeSampleFrame(
        IntPtr pSample,
        int width,
        int height,
        Guid subtype,
        ref byte[]? prevGrid,
        out double meanY,
        out double peripheryY,
        out double centerY,
        out double darkRatio,
        out double? temporalNoise)
    {
        meanY = peripheryY = centerY = darkRatio = 0;
        temporalNoise = null;

        if (SampleConvertToContiguousBuffer(pSample, out IntPtr pBuffer) < 0 || pBuffer == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (BufferLock(pBuffer, out byte* pData, out _, out uint currentLen) < 0 || pData == null || currentLen == 0)
            {
                return false;
            }

            try
            {
                int stepX = Math.Max(2, width / 96);
                int stepY = Math.Max(2, height / 72);
                int gridW = (width + stepX - 1) / stepX;
                int gridH = (height + stepY - 1) / stepY;
                int gridCount = gridW * gridH;

                byte[] curGrid = new byte[gridCount];

                bool isRgb32 = subtype == MFVideoFormat_RGB32 || subtype == MFVideoFormat_ARGB32;
                bool isYuy2 = subtype == MFVideoFormat_YUY2;
                bool isNv12 = subtype == MFVideoFormat_NV12;

                int rowStride;
                if (isRgb32)
                {
                    rowStride = (int)(currentLen / (uint)height);
                    if (rowStride < width * 4) return false;
                }
                else if (isYuy2)
                {
                    rowStride = (int)(currentLen / (uint)height);
                    if (rowStride < width * 2) return false;
                }
                else if (isNv12)
                {
                    // NV12 total size = stride * height * 3 / 2
                    rowStride = (int)((currentLen * 2) / (uint)(height * 3));
                    if (rowStride < width) rowStride = width;
                    if ((uint)(rowStride * height) > currentLen) return false;
                }
                else
                {
                    return false;
                }

                long sumAll = 0;
                long sumPeriphery = 0, cntPeriphery = 0;
                long sumCenter = 0, cntCenter = 0;
                int darkCount = 0;
                int idx = 0;

                int xLeft = (int)(width * 0.22);
                int xRight = (int)(width * 0.78);
                int yUpper = (int)(height * 0.35);

                for (int y = 0; y < height; y += stepY)
                {
                    byte* row = pData + (y * rowStride);
                    for (int x = 0; x < width; x += stepX)
                    {
                        byte lum;
                        if (isRgb32)
                        {
                            int off = x * 4;
                            int b = row[off];
                            int g = row[off + 1];
                            int r = row[off + 2];
                            lum = (byte)((77 * r + 150 * g + 29 * b) >> 8);
                        }
                        else if (isYuy2)
                        {
                            // Y0 U Y1 V -> Y is at x * 2; expand video range 16..235 to 0..255
                            int yRaw = row[x * 2];
                            lum = (byte)Math.Clamp(((yRaw - 16) * 255) / 219, 0, 255);
                        }
                        else
                        {
                            int yRaw = row[x];
                            lum = (byte)Math.Clamp(((yRaw - 16) * 255) / 219, 0, 255);
                        }

                        curGrid[idx++] = lum;
                        sumAll += lum;

                        if (lum < 22)
                        {
                            darkCount++;
                        }

                        if (y < yUpper || x < xLeft || x > xRight)
                        {
                            sumPeriphery += lum;
                            cntPeriphery++;
                        }
                        else
                        {
                            sumCenter += lum;
                            cntCenter++;
                        }
                    }
                }

                if (idx == 0) return false;

                meanY = (double)sumAll / idx;
                peripheryY = cntPeriphery > 0 ? (double)sumPeriphery / cntPeriphery : meanY;
                centerY = cntCenter > 0 ? (double)sumCenter / cntCenter : meanY;
                darkRatio = (double)darkCount / idx;

                if (prevGrid is not null && prevGrid.Length == idx)
                {
                    long diffSum = 0;
                    for (int i = 0; i < idx; i++)
                    {
                        diffSum += Math.Abs(curGrid[i] - prevGrid[i]);
                    }
                    temporalNoise = (double)diffSum / idx;
                }

                prevGrid = curGrid;
                return true;
            }
            finally
            {
                BufferUnlock(pBuffer);
            }
        }
        finally
        {
            SafeRelease(ref pBuffer);
        }
    }

    private static void ConfigureOptimalVideoFormat(IntPtr pReader, out int width, out int height, out Guid activeSubtype)
    {
        width = 0;
        height = 0;
        activeSubtype = Guid.Empty;

        int bestNativeIdx = -1;
        int bestScore = int.MaxValue;
        uint bestW = 0, bestH = 0;

        for (uint i = 0; i < 64; i++)
        {
            if (ReaderGetNativeMediaType(pReader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, i, out IntPtr pNative) < 0 || pNative == IntPtr.Zero)
            {
                break;
            }

            try
            {
                if (AttrGetUINT64(pNative, MF_MT_FRAME_SIZE, out ulong frameSize) >= 0 &&
                    AttrGetGUID(pNative, MF_MT_SUBTYPE, out Guid sub) >= 0)
                {
                    uint w = (uint)(frameSize >> 32);
                    uint h = (uint)(frameSize & 0xFFFFFFFF);
                    if (w < 160 || h < 120) continue;

                    // Prefer 320x240 .. 640x480 and uncompressed NV12/YUY2 over MJPG for instant startup
                    int resPenalty = (w <= 640 && h <= 480)
                        ? (int)Math.Abs((int)(w * h) - (320 * 240)) / 100
                        : 10000 + (int)(w * h) / 1000;

                    int fmtBonus = (sub == MFVideoFormat_NV12 || sub == MFVideoFormat_YUY2) ? 0
                        : (sub == MFVideoFormat_RGB32 ? 50 : 500);

                    int totalCost = resPenalty + fmtBonus;
                    if (totalCost < bestScore)
                    {
                        bestScore = totalCost;
                        bestNativeIdx = (int)i;
                        bestW = w;
                        bestH = h;
                    }
                }
            }
            finally
            {
                SafeRelease(ref pNative);
            }
        }

        // First set preferred low-res native stream if found
        if (bestNativeIdx >= 0 &&
            ReaderGetNativeMediaType(pReader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, (uint)bestNativeIdx, out IntPtr pChosenNative) >= 0 &&
            pChosenNative != IntPtr.Zero)
        {
            try
            {
                ReaderSetCurrentMediaType(pReader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, pChosenNative);
            }
            finally
            {
                SafeRelease(ref pChosenNative);
            }
        }

        // Request RGB32 output via Video Processor (handles MJPG, NV12, YUY2, I420 uniformly)
        if (MFCreateMediaType(out IntPtr pRgbType) >= 0 && pRgbType != IntPtr.Zero)
        {
            try
            {
                AttrSetGUID(pRgbType, MF_MT_MAJOR_TYPE, MFMediaType_Video);
                AttrSetGUID(pRgbType, MF_MT_SUBTYPE, MFVideoFormat_RGB32);
                if (bestW > 0 && bestH > 0)
                {
                    ulong packed = ((ulong)bestW << 32) | bestH;
                    AttrSetUINT64(pRgbType, MF_MT_FRAME_SIZE, packed);
                }

                if (ReaderSetCurrentMediaType(pReader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, pRgbType) < 0 && bestW > 0)
                {
                    // Retry RGB32 without forcing frame size
                    if (MFCreateMediaType(out IntPtr pRgbAny) >= 0 && pRgbAny != IntPtr.Zero)
                    {
                        try
                        {
                            AttrSetGUID(pRgbAny, MF_MT_MAJOR_TYPE, MFMediaType_Video);
                            AttrSetGUID(pRgbAny, MF_MT_SUBTYPE, MFVideoFormat_RGB32);
                            ReaderSetCurrentMediaType(pReader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, pRgbAny);
                        }
                        finally
                        {
                            SafeRelease(ref pRgbAny);
                        }
                    }
                }
            }
            finally
            {
                SafeRelease(ref pRgbType);
            }
        }

        // Read back negotiated media type
        if (ReaderGetCurrentMediaType(pReader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out IntPtr pCurrent) >= 0 && pCurrent != IntPtr.Zero)
        {
            try
            {
                if (AttrGetUINT64(pCurrent, MF_MT_FRAME_SIZE, out ulong fs) >= 0)
                {
                    width = (int)(fs >> 32);
                    height = (int)(fs & 0xFFFFFFFF);
                }
                AttrGetGUID(pCurrent, MF_MT_SUBTYPE, out activeSubtype);
            }
            finally
            {
                SafeRelease(ref pCurrent);
            }
        }
    }

    private static string? GetFriendlyName(IntPtr pActivate) =>
        GetAttributeString(pActivate, MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME);

    private static string? GetAttributeString(IntPtr pActivate, Guid key)
    {
        IntPtr pStr = IntPtr.Zero;
        uint cch = 0;
        var vtbl = *(IntPtr**)pActivate;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, uint*, int>)vtbl[13];
        int hr = fn(pActivate, &key, &pStr, &cch);
        try
        {
            return hr >= 0 && pStr != IntPtr.Zero ? Marshal.PtrToStringUni(pStr) : null;
        }
        finally
        {
            if (pStr != IntPtr.Zero) Marshal.FreeCoTaskMem(pStr);
        }
    }

    // --- Direct COM vtable wrappers ---

    private static void SafeRelease(ref IntPtr pUnk)
    {
        if (pUnk != IntPtr.Zero)
        {
            var vtbl = *(IntPtr**)pUnk;
            var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2];
            release(pUnk);
            pUnk = IntPtr.Zero;
        }
    }

    private static int AttrGetUINT32(IntPtr pAttr, Guid key, out uint val)
    {
        uint tmp = 0;
        var vtbl = *(IntPtr**)pAttr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)vtbl[7];
        int hr = fn(pAttr, &key, &tmp);
        val = tmp;
        return hr;
    }

    private static int AttrGetUINT64(IntPtr pAttr, Guid key, out ulong val)
    {
        ulong tmp = 0;
        var vtbl = *(IntPtr**)pAttr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong*, int>)vtbl[8];
        int hr = fn(pAttr, &key, &tmp);
        val = tmp;
        return hr;
    }

    private static int AttrGetGUID(IntPtr pAttr, Guid key, out Guid val)
    {
        Guid tmp = Guid.Empty;
        var vtbl = *(IntPtr**)pAttr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)vtbl[10];
        int hr = fn(pAttr, &key, &tmp);
        val = tmp;
        return hr;
    }

    private static int AttrSetUINT32(IntPtr pAttr, Guid key, uint val)
    {
        var vtbl = *(IntPtr**)pAttr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)vtbl[21];
        return fn(pAttr, &key, val);
    }

    private static int AttrSetUINT64(IntPtr pAttr, Guid key, ulong val)
    {
        var vtbl = *(IntPtr**)pAttr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)vtbl[22];
        return fn(pAttr, &key, val);
    }

    private static int AttrSetGUID(IntPtr pAttr, Guid key, Guid val)
    {
        var vtbl = *(IntPtr**)pAttr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)vtbl[24];
        return fn(pAttr, &key, &val);
    }

    private static int ActivateMediaSource(IntPtr pActivate, out IntPtr pMediaSource)
    {
        Guid iid = IID_IMFMediaSource;
        IntPtr ppv = IntPtr.Zero;
        var vtbl = *(IntPtr**)pActivate;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)vtbl[33];
        int hr = fn(pActivate, &iid, &ppv);
        pMediaSource = ppv;
        return hr;
    }

    private static int ActivateShutdownObject(IntPtr pActivate)
    {
        var vtbl = *(IntPtr**)pActivate;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[34];
        return fn(pActivate);
    }

    private static int MediaSourceShutdown(IntPtr pMediaSource)
    {
        var vtbl = *(IntPtr**)pMediaSource;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[12];
        return fn(pMediaSource);
    }

    private static int ReaderGetNativeMediaType(IntPtr pReader, uint streamIndex, uint mediaTypeIndex, out IntPtr ppMediaType)
    {
        IntPtr tmp = IntPtr.Zero;
        var vtbl = *(IntPtr**)pReader;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, int>)vtbl[5];
        int hr = fn(pReader, streamIndex, mediaTypeIndex, &tmp);
        ppMediaType = tmp;
        return hr;
    }

    private static int ReaderGetCurrentMediaType(IntPtr pReader, uint streamIndex, out IntPtr ppMediaType)
    {
        IntPtr tmp = IntPtr.Zero;
        var vtbl = *(IntPtr**)pReader;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)vtbl[6];
        int hr = fn(pReader, streamIndex, &tmp);
        ppMediaType = tmp;
        return hr;
    }

    private static int ReaderSetCurrentMediaType(IntPtr pReader, uint streamIndex, IntPtr pMediaType)
    {
        var vtbl = *(IntPtr**)pReader;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)vtbl[7];
        return fn(pReader, streamIndex, IntPtr.Zero, pMediaType);
    }

    private static int ReaderReadSample(
        IntPtr pReader,
        uint streamIndex,
        uint controlFlags,
        out uint actualStreamIndex,
        out uint streamFlags,
        out long timestamp,
        out IntPtr ppSample)
    {
        uint aIdx = 0, sFlags = 0;
        long ts = 0;
        IntPtr samp = IntPtr.Zero;
        var vtbl = *(IntPtr**)pReader;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)vtbl[9];
        int hr = fn(pReader, streamIndex, controlFlags, &aIdx, &sFlags, &ts, &samp);
        actualStreamIndex = aIdx;
        streamFlags = sFlags;
        timestamp = ts;
        ppSample = samp;
        return hr;
    }

    private static int ReaderGetService(IntPtr pReader, Guid riid, out IntPtr ppvObject)
    {
        Guid empty = Guid.Empty;
        IntPtr tmp = IntPtr.Zero;
        var vtbl = *(IntPtr**)pReader;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, Guid*, IntPtr*, int>)vtbl[11];
        int hr = fn(pReader, MF_SOURCE_READER_MEDIASOURCE, &empty, &riid, &tmp);
        ppvObject = tmp;
        return hr;
    }

    private static int SampleConvertToContiguousBuffer(IntPtr pSample, out IntPtr ppBuffer)
    {
        IntPtr tmp = IntPtr.Zero;
        var vtbl = *(IntPtr**)pSample;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)vtbl[41];
        int hr = fn(pSample, &tmp);
        ppBuffer = tmp;
        return hr;
    }

    private static int BufferLock(IntPtr pBuffer, out byte* ppbBuffer, out uint maxLen, out uint curLen)
    {
        byte* ptr = null;
        uint m = 0, c = 0;
        var vtbl = *(IntPtr**)pBuffer;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)vtbl[3];
        int hr = fn(pBuffer, &ptr, &m, &c);
        ppbBuffer = ptr;
        maxLen = m;
        curLen = c;
        return hr;
    }

    private static int BufferUnlock(IntPtr pBuffer)
    {
        var vtbl = *(IntPtr**)pBuffer;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[4];
        return fn(pBuffer);
    }

    private static int ControlGetRange(IntPtr pCtrl, int prop, out int min, out int max, out int step, out int def, out int caps)
    {
        int mn = 0, mx = 0, st = 0, df = 0, cp = 0;
        var vtbl = *(IntPtr**)pCtrl;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int, int*, int*, int*, int*, int*, int>)vtbl[3];
        int hr = fn(pCtrl, prop, &mn, &mx, &st, &df, &cp);
        min = mn; max = mx; step = st; def = df; caps = cp;
        return hr;
    }

    private static int ControlSet(IntPtr pCtrl, int prop, int val, int flags)
    {
        var vtbl = *(IntPtr**)pCtrl;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int, int, int, int>)vtbl[4];
        return fn(pCtrl, prop, val, flags);
    }

    private static int ControlGet(IntPtr pCtrl, int prop, out int val, out int flags)
    {
        int v = 0, f = 0;
        var vtbl = *(IntPtr**)pCtrl;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int, int*, int*, int>)vtbl[5];
        int hr = fn(pCtrl, prop, &v, &f);
        val = v; flags = f;
        return hr;
    }
}
