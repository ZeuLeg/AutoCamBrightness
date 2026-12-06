namespace AutoCamBrightness;

internal sealed record CommandLine(string Action, string? Language, string? Reason, bool Verbose)
{
    internal static bool TryParse(string[] args, out CommandLine? result, out string? error)
    {
        result = null;
        error = null;
        string? action = null, language = null, reason = null;
        bool verbose = false;
        for (int i = 0; i < args.Length; i++)
        {
            string flag = args[i].ToLowerInvariant();
            if (flag is "--lang" or "--reason")
            {
                if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) ||
                    args[i].StartsWith('-') || args[i].Any(char.IsControl) || args[i].Length > 128)
                { error = $"Missing or invalid value for {flag}."; return false; }
                if (flag == "--lang")
                {
                    if (language is not null || args[i].ToLowerInvariant() is not ("en" or "tr" or "auto"))
                    { error = "Invalid or duplicate language."; return false; }
                    language = args[i].ToLowerInvariant();
                }
                else
                {
                    if (reason is not null) { error = "Duplicate reason."; return false; }
                    reason = args[i];
                }
                continue;
            }
            if (flag is "--verbose" or "-v") { verbose = true; continue; }
            string? canonical = flag switch
            {
                "--gui" or "--panel" => "--gui",
                "--help" or "-h" or "/?" => "--help",
                "--now" or "--auto" or "--periodic" or "--test" or "--dry-run" or
                "--install-task" or "--uninstall-task" or "--power-status" or
                "--brightness-status" or "--task-status" => flag,
                _ => null
            };
            if (canonical is null) { error = $"Unknown argument: {flag}"; return false; }
            if (action is not null) { error = "Specify exactly one action."; return false; }
            action = canonical;
        }
        if (action is null && (verbose || reason is not null))
        { error = "An explicit measurement action is required."; return false; }
        action ??= "--gui";
        if (reason is not null && action is not ("--now" or "--auto" or "--periodic" or "--test" or "--dry-run"))
        { error = "Reason requires a measurement action."; return false; }
        result = new(action, language, reason, verbose || action is "--test" or "--dry-run");
        return true;
    }
}
