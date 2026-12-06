using System.Xml.Linq;

namespace AutoCamBrightness;

internal enum TaskPresence { Unknown, Missing, Disabled, Enabled }
internal sealed record TaskQueryResult(TaskPresence Presence, string? Command = null, string? Arguments = null, string? Error = null)
{
    internal bool Exists => Presence is TaskPresence.Enabled or TaskPresence.Disabled;
    internal bool Matches(string command, string arguments) =>
        Exists && string.Equals(Command?.Trim('"'), command, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Arguments?.Trim(), arguments, StringComparison.Ordinal);
}
internal static class TaskQueryPolicy
{
    internal static TaskQueryResult LookupFailure(int hresult) => hresult == unchecked((int)0x80070002)
        ? new(TaskPresence.Missing)
        : new(TaskPresence.Unknown, Error: $"Task lookup failed (0x{hresult:X8}).");

    internal static TaskQueryResult Parse(bool enabled, string xml)
    {
        try
        {
            var root = XDocument.Parse(xml).Root;
            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            if (root?.Name != ns + "Task") return new(TaskPresence.Unknown, Error: "Unexpected task XML.");
            var actions = root.Element(ns + "Actions")?.Elements().ToArray();
            if (actions is not { Length: 1 } || actions[0].Name != ns + "Exec")
                return new(enabled ? TaskPresence.Enabled : TaskPresence.Disabled, Error: "Unexpected task action.");
            return new(enabled ? TaskPresence.Enabled : TaskPresence.Disabled,
                actions[0].Element(ns + "Command")?.Value,
                actions[0].Element(ns + "Arguments")?.Value ?? "");
        }
        catch (System.Xml.XmlException)
        {
            return new(TaskPresence.Unknown, Error: "Invalid task XML.");
        }
    }
}
