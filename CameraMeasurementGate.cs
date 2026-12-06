namespace AutoCamBrightness;

internal enum CameraGateStatus { Acquired, Busy, Abandoned, Unavailable }

// Same Windows session, regardless of GUI, CLI or executable path.
// A named mutex is thread-affine; acquire and dispose on the measuring thread.
internal sealed class CameraMeasurementGate : IDisposable
{
    internal const string MutexName = @"Local\AutoCamBrightness_CameraMeasurement";
    internal const string OperationMutexName = @"Local\AutoCamBrightness_SingleInstance";
    private Mutex? _mutex;

    private CameraMeasurementGate(Mutex mutex) => _mutex = mutex;

    internal static CameraGateStatus TryAcquire(out CameraMeasurementGate? lease, string name = MutexName)
    {
        lease = null;
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(false, name);
            if (!mutex.WaitOne(0)) return CameraGateStatus.Busy;
            lease = new CameraMeasurementGate(mutex);
            mutex = null;
            return CameraGateStatus.Acquired;
        }
        catch (AbandonedMutexException)
        {
            // WaitOne grants ownership on abandonment. Release it, but do not
            // trust camera settings left behind by the previous process.
            mutex!.ReleaseMutex();
            return CameraGateStatus.Abandoned;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return CameraGateStatus.Unavailable;
        }
        finally
        {
            mutex?.Dispose();
        }
    }

    public void Dispose()
    {
        var mutex = _mutex;
        if (mutex is null) return;
        mutex.ReleaseMutex();
        _mutex = null;
        mutex.Dispose();
    }
}
