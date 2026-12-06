using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AutoCamBrightness;

internal sealed record JsonFileSnapshot<T>(T Value, string? Revision) where T : class;

// A revision describes the exact bytes read, not just a timestamp.
// A missing file has a null revision. All cooperating writers serialize
// compare-and-replace operations through a persistent sidecar lock file.
internal static class AtomicJsonFile
{
    internal static bool IsStorageError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException;

    internal static JsonFileSnapshot<T>? Read<T>(string path, JsonSerializerOptions? options = null)
        where T : class
    {
        byte[] bytes;
        try
        {
            // Share deletion so Windows can atomically replace the file while
            // a reader retains the old, complete snapshot.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            bytes = memory.ToArray();
        }
        catch (FileNotFoundException) { return null; }

        var json = Encoding.UTF8.GetString(bytes);
        if (json.StartsWith('\uFEFF')) json = json[1..];
        T value = JsonSerializer.Deserialize<T>(json, options)
            ?? throw new JsonException("JSON document must contain an object.");
        return new(value, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    internal static bool TrySave<T>(string path, T value, string? expectedRevision,
        out string? revision, out string? error, JsonSerializerOptions? options = null) where T : class
    {
        revision = null;
        error = null;
        string? temp = null;
        try
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, options);
            using var gate = AcquireLock(path + ".lock");
            var current = Read<T>(path, options);
            if (!StringComparer.Ordinal.Equals(current?.Revision, expectedRevision))
            {
                error = "File changed since it was loaded. Reopen the application before saving.";
                return false;
            }
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            // Same directory / volume; no delete-then-move window.
            // A creation race fails instead of overwriting a new file.
            if (current is null) File.Move(temp, path, overwrite: false);
            else File.Replace(temp, path, null);
            revision = Convert.ToHexString(SHA256.HashData(bytes));
            return true;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            error = $"Cannot safely save {Path.GetFileName(path)}: {ex.Message}";
            return false;
        }
        finally
        {
            if (temp is not null)
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (IsStorageError(ex)) { }
            }
        }
    }

    private static FileStream AcquireLock(string path)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (clock.ElapsedMilliseconds < 1000)
            { Thread.Sleep(25); }
        }
    }
}
