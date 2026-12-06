using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace AutoCamBrightness;

/// <summary>
/// Registers per-user Windows Task Scheduler tasks via schtasks.exe (no admin rights needed).
/// </summary>
public static class TaskSchedulerHelper
{
    public const string MainTaskName = "AutoCamBrightness";
    public const string PeriodicTaskName = "AutoCamBrightness-Periodic";

    private static string Esc(string s) => SecurityElement.Escape(s) ?? s;

    private static string ExePath =>
        PackageHelper.IsPackaged ? PackageHelper.AliasExePath :
            Path.Combine(AppContext.BaseDirectory, "AutoCamBrightness.exe");

    private static bool HasLaunchTarget(out string? error)
    {
        if (File.Exists(ExePath)) { error = null; return true; }
        error = "Application executable or execution alias is unavailable. Launch the published app and enable its alias before registering tasks.";
        return false;
    }

    internal static TaskQueryResult QueryTask(string name) => TaskQueryWorker.Query(name);

    private static string TaskArguments(string name) => name == MainTaskName ? "--auto" : "--periodic";

    internal static bool PointsToCurrentExe(string name, TaskQueryResult status) =>
        status.Matches(ExePath, TaskArguments(name));

    public static bool InstallMainTask(out string? error)
    {
        if (!HasLaunchTarget(out error)) return false;
        string user = Esc(WindowsIdentity.GetCurrent().Name);
        string Evt(string provider, int id) =>
            "<EventTrigger><Enabled>true</Enabled><Subscription>" +
            Esc($"<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">*[System[Provider[@Name='{provider}'] and EventID={id}]]</Select></Query></QueryList>") +
            "</Subscription></EventTrigger>";

        string triggers =
            $"<LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT2S</Delay></LogonTrigger>" +
            Evt("Microsoft-Windows-Power-Troubleshooter", 1) +
            Evt("Microsoft-Windows-Kernel-Power", 107) +
            Evt("Microsoft-Windows-Kernel-Power", 507);

        string desc = I18n.T(
            "Adjusts laptop display brightness from webcam ambient light at logon and on wake from Sleep / Modern Standby / Hibernate.",
            "Oturum açılışında ve Uyku / Modern Standby / Hazırda Bekleme'den uyanışta webcam ile ortam ışığını ölçüp ekran parlaklığını ayarlar.");

        return CreateTask(MainTaskName, BuildXml(desc, triggers, "--auto", disallowOnBattery: false), out error);
    }

    /// <summary>Creates, updates, or removes the periodic task according to config.</summary>
    public static bool ApplyPeriodicTask(AppConfig cfg, out string? error)
    {
        error = null;
        if (!cfg.PeriodicEnabled)
        {
            return DeleteTask(PeriodicTaskName, out error);
        }

        if (!HasLaunchTarget(out error)) return false;
        string start = DateTime.Now.AddMinutes(1).ToString("yyyy-MM-dd'T'HH:mm:ss");
        string triggers =
            "<TimeTrigger>" +
            $"<Repetition><Interval>PT{cfg.PeriodicIntervalMinutes}M</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>" +
            $"<StartBoundary>{start}</StartBoundary><Enabled>true</Enabled>" +
            "</TimeTrigger>";

        string desc = I18n.T(
            $"Re-measures ambient light every {cfg.PeriodicIntervalMinutes} min and adjusts display brightness.",
            $"Her {cfg.PeriodicIntervalMinutes} dakikada bir ortam ışığını yeniden ölçüp ekran parlaklığını ayarlar.");

        return CreateTask(PeriodicTaskName, BuildXml(desc, triggers, "--periodic", cfg.PeriodicPauseOnBattery), out error);
    }

    public static bool DeleteTask(string name, out string? error)
    {
        var before = QueryTask(name);
        if (before.Presence == TaskPresence.Missing) { error = null; return true; }
        if (!before.Exists) { error = before.Error ?? "Task status unknown."; return false; }
        int code = RunSchtasks($"/Delete /TN \"{name}\" /F", out string output);
        if (code != 0) { error = output.Trim(); return false; }
        var after = QueryTask(name);
        error = after.Presence == TaskPresence.Missing ? null : after.Error ?? "Task removal not verified.";
        return error is null;
    }

    public static bool CreateHotkeyShortcut(string hotkey, out string? shortcutPath, out string? error)
    {
        shortcutPath = null;
        if (!HasLaunchTarget(out error)) return false;
        try
        {
            string exe = ExePath;
            string workDir = PackageHelper.IsPackaged
            ? PackageHelper.DataDirectory
            : (Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory);
            string programsDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string fileName = I18n.IsTr
                ? "Parlaklığı Otomatik Ayarla (Anlık).lnk"
                : "AutoCamBrightness (Instant).lnk";
            string fullPath = Path.Combine(programsDir, fileName);

            Type? wshType = Type.GetTypeFromProgID("WScript.Shell");
            if (wshType is null)
            {
                error = "WScript.Shell unavailable.";
                return false;
            }

            dynamic wsh = Activator.CreateInstance(wshType)!;
            dynamic sc = wsh.CreateShortcut(fullPath);
            sc.TargetPath = exe;
            sc.Arguments = "--now";
            sc.WorkingDirectory = workDir;
            sc.Description = I18n.T(
                "Silently measures ambient light via webcam and adjusts display brightness",
                "Webcam ile ortam ışığını ölçerek ekran parlaklığını penceresiz ayarlar");
            sc.Hotkey = hotkey;
            sc.IconLocation = Path.Combine(Environment.SystemDirectory, "imageres.dll") + ",109";
            sc.Save();

            shortcutPath = fullPath;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool CreateTask(string name, string xml, out string? error)
    {
        var before = QueryTask(name);
        if (before.Presence == TaskPresence.Unknown)
        {
            error = before.Error ?? "Task status unknown.";
            return false;
        }
        string tmp = Path.Combine(Path.GetTempPath(), $"{name}-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            int code = RunSchtasks($"/Create /TN \"{name}\" /XML \"{tmp}\" /F", out string output);
            if (code != 0) { error = output.Trim(); return false; }
            var after = QueryTask(name);
            if (after.Presence == TaskPresence.Enabled && PointsToCurrentExe(name, after))
            { error = null; return true; }
            error = after.Error ?? "Task registration not verified.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    private static string BuildXml(string description, string triggersXml, string arguments, bool disallowOnBattery)
    {
        string sid = WindowsIdentity.GetCurrent().User!.Value;
        string exe = ExePath;
        string workDir = PackageHelper.IsPackaged
            ? PackageHelper.DataDirectory
            : (Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory);
        string battery = disallowOnBattery ? "true" : "false";

        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>{Esc(description)}</Description></RegistrationInfo>
  <Triggers>{triggersXml}</Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{sid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>{battery}</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT2M</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{Esc(exe)}</Command>
      <Arguments>{arguments}</Arguments>
      <WorkingDirectory>{Esc(workDir)}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
""";
    }

    private static int RunSchtasks(string args, out string output) =>
        BoundedCommand.Run(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args),
            5000, out output);
}
