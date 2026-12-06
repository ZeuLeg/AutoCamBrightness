namespace AutoCamBrightness;

// TickCount64 is system uptime: the same monotonic time base in both processes.
internal readonly record struct CameraDeadline(long ExpiresAt)
{
    internal bool IsExpired => Environment.TickCount64 >= ExpiresAt;
    internal void ThrowIfExpired()
    {
        if (IsExpired) throw new OperationCanceledException("Camera measurement deadline expired.");
    }

    internal static CameraDeadline After(int milliseconds) =>
        new(Environment.TickCount64 + milliseconds);
}
