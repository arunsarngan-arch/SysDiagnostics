using System.Diagnostics;
using System.IO;
using System.Text.Json;
using SysDiagnostics.Models;

namespace SysDiagnostics.Services;

public sealed class AppAdvisorBrain
{
    private sealed class KnowledgeBaseData
    {
        public List<string> EssentialPublishers { get; set; } = [];
        public List<string> EssentialKeywords { get; set; } = [];
        public List<string> SafeToStopKeywords { get; set; } = [];
    }

    private readonly KnowledgeBaseData _kb;

    public AppAdvisorBrain()
    {
        _kb = LoadKnowledgeBase();
    }

    private static KnowledgeBaseData LoadKnowledgeBase()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "AppKnowledgeBase.json");
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<KnowledgeBaseData>(json);
                if (parsed != null) return parsed;
            }
        }
        catch { }

        return new KnowledgeBaseData
        {
            EssentialPublishers = ["NVIDIA", "AMD", "Intel", "Realtek", "Lenovo", "Dell", "HP"],
            EssentialKeywords = ["Windows", "Security", "Driver", "Runtime", "SysDiagnostics", "Audio", "Chipset"],
            SafeToStopKeywords = ["Updater", "Helper", "Creative Cloud", "Steam", "Discord", "Spotify", "OneDrive", "Teams"]
        };
    }

    public (AppImportance Importance, string Note, bool AllowStop) Evaluate(string appName, string publisher, bool isRunning)
    {
        bool isEssential =
            _kb.EssentialKeywords.Any(k => appName.Contains(k, StringComparison.OrdinalIgnoreCase)) ||
            _kb.EssentialPublishers.Any(p => publisher.Contains(p, StringComparison.OrdinalIgnoreCase));

        if (isEssential)
        {
            return (AppImportance.Essential, "Essential — Keep Running", false);
        }

        bool isSafeToStop = _kb.SafeToStopKeywords.Any(k => appName.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (isSafeToStop)
        {
            return (AppImportance.SafeToStop, "Not Important — Safe to Stop", isRunning);
        }

        return (AppImportance.Caution, "User App — Stop if Unused", isRunning);
    }

    public static (bool Success, string Message) StopApp(InstalledAppInfo app)
    {
        if (app.Importance == AppImportance.Essential)
        {
            return (false, $"'{app.Name}' is marked Essential and cannot be stopped from here.");
        }

        if (app.MatchedProcessNames.Count == 0)
        {
            return (false, $"No active process found for '{app.Name}'.");
        }

        int stoppedCount = 0;
        int failedCount = 0;
        int currentPid = Environment.ProcessId;

        foreach (var procName in app.MatchedProcessNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var proc in Process.GetProcessesByName(procName))
            {
                try
                {
                    if (proc.Id == currentPid) continue;

                    if (proc.MainWindowHandle != IntPtr.Zero)
                    {
                        proc.CloseMainWindow();
                        if (proc.WaitForExit(1500))
                        {
                            stoppedCount++;
                            continue;
                        }
                    }

                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1500);
                    stoppedCount++;
                }
                catch
                {
                    failedCount++;
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        if (stoppedCount > 0)
        {
            app.IsRunning = false;
            app.RunningStatus = string.Empty;
            app.CanStop = false;
            return (true, $"Stopped {stoppedCount} process(es) for '{app.Name}'.");
        }

        return (false, failedCount > 0
            ? $"Could not stop '{app.Name}' (system/elevated permissions required)."
            : $"'{app.Name}' was already closed.");
    }
}
