using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SysDiagnostics.Models;

namespace SysDiagnostics.Services;

public sealed class SoftwareAuditService
{
    private readonly AppAdvisorBrain _advisorBrain = new();

    public List<InstalledAppInfo> GetInstalledApps()
    {
        var runningSnapshot = CaptureRunningProcesses();
        var apps = new Dictionary<string, InstalledAppInfo>(StringComparer.OrdinalIgnoreCase);

        ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "Installer / Machine", apps, runningSnapshot);
        ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", "Installer / 32-bit", apps, runningSnapshot);
        ReadUninstallKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "Installer / User", apps, runningSnapshot);
        ReadStorePackages(apps, runningSnapshot);

        return apps.Values
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private sealed record RunningProcessSnapshot(HashSet<string> ProcessNames, List<(string Name, string Path)> ExecutablePaths);

    private static RunningProcessSnapshot CaptureRunningProcesses()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<(string Name, string Path)>();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                {
                    names.Add(proc.ProcessName);
                }

                try
                {
                    string? path = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        paths.Add((proc.ProcessName, path));
                    }
                }
                catch
                {
                    // MainModule inaccessible for elevated/system processes
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }

        return new RunningProcessSnapshot(names, paths);
    }

    private static bool IsSpecificInstallLocation(string location)
    {
        if (string.IsNullOrWhiteSpace(location)) return false;
        string trimmed = location.TrimEnd('\\');
        if (trimmed.Length <= 3) return false; // e.g. C:\

        string[] tooBroad =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Adobe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Adobe")
        ];

        return !tooBroad.Any(b => !string.IsNullOrEmpty(b) && trimmed.Equals(b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> FindMatchingProcesses(string appName, string installLocation, RunningProcessSnapshot snapshot)
    {
        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (IsSpecificInstallLocation(installLocation))
        {
            string normalizedLoc = installLocation.TrimEnd('\\') + "\\";
            foreach (var (procName, path) in snapshot.ExecutablePaths)
            {
                if (path.StartsWith(normalizedLoc, StringComparison.OrdinalIgnoreCase))
                {
                    matched.Add(procName);
                }
            }
        }

        if (matched.Count == 0)
        {
            string compactApp = new string(appName.Where(char.IsLetterOrDigit).ToArray());
            if (compactApp.Length >= 5)
            {
                foreach (var procName in snapshot.ProcessNames)
                {
                    string compactProc = new string(procName.Where(char.IsLetterOrDigit).ToArray());
                    if (compactProc.Length >= 5 &&
                        (compactApp.Equals(compactProc, StringComparison.OrdinalIgnoreCase) ||
                         compactApp.StartsWith(compactProc, StringComparison.OrdinalIgnoreCase)))
                    {
                        matched.Add(procName);
                    }
                }
            }
        }

        return matched.ToList();
    }

    private void ReadUninstallKey(
        RegistryKey root,
        string subKeyPath,
        string sourceLabel,
        Dictionary<string, InstalledAppInfo> apps,
        RunningProcessSnapshot runningSnapshot)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath);
            if (key == null) return;

            foreach (var subName in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(subName);
                    if (sub == null) continue;

                    string? name = sub.GetValue("DisplayName")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    if (sub.GetValue("SystemComponent") is int sysComp && sysComp == 1) continue;

                    string version = sub.GetValue("DisplayVersion")?.ToString()?.Trim() ?? "—";
                    string publisher = sub.GetValue("Publisher")?.ToString()?.Trim() ?? "Unknown";
                    string installDate = FormatInstallDate(sub.GetValue("InstallDate")?.ToString()?.Trim());
                    string location = sub.GetValue("InstallLocation")?.ToString()?.Trim() ?? string.Empty;

                    string dedupKey = $"{name}|{version}";
                    if (!apps.ContainsKey(dedupKey))
                    {
                        var matchedProcs = FindMatchingProcesses(name, location, runningSnapshot);
                        bool running = matchedProcs.Count > 0;
                        string pub = string.IsNullOrWhiteSpace(publisher) ? "Unknown" : publisher;
                        var (importance, note, canStop) = _advisorBrain.Evaluate(name, pub, running);

                        apps[dedupKey] = new InstalledAppInfo
                        {
                            Name = name,
                            Version = version,
                            Publisher = pub,
                            InstallDate = installDate,
                            Source = sourceLabel,
                            InstallLocation = location,
                            IsRunning = running,
                            RunningStatus = running ? "Running" : string.Empty,
                            Importance = importance,
                            AdvisorNote = note,
                            CanStop = canStop,
                            MatchedProcessNames = matchedProcs
                        };
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private void ReadStorePackages(Dictionary<string, InstalledAppInfo> apps, RunningProcessSnapshot runningSnapshot)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            if (key == null) return;

            foreach (var fullName in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(fullName);
                    if (sub == null) continue;

                    string? displayName = sub.GetValue("DisplayName")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(displayName) || displayName.StartsWith("@{", StringComparison.Ordinal))
                    {
                        int underscore = fullName.IndexOf('_');
                        displayName = underscore > 0 ? fullName[..underscore] : fullName;
                    }

                    var parts = fullName.Split('_');
                    string version = parts.Length > 1 ? parts[1] : "—";
                    string location = sub.GetValue("PackageRootFolder")?.ToString() ?? string.Empty;

                    string dedupKey = $"{displayName}|{version}";
                    if (!apps.ContainsKey(dedupKey))
                    {
                        var matchedProcs = FindMatchingProcesses(displayName, location, runningSnapshot);
                        bool running = matchedProcs.Count > 0;
                        const string pub = "Microsoft Store / Appx";
                        var (importance, note, canStop) = _advisorBrain.Evaluate(displayName, pub, running);

                        apps[dedupKey] = new InstalledAppInfo
                        {
                            Name = displayName,
                            Version = version,
                            Publisher = pub,
                            InstallDate = "—",
                            Source = "Microsoft Store (Appx)",
                            InstallLocation = location,
                            IsRunning = running,
                            RunningStatus = running ? "Running" : string.Empty,
                            Importance = importance,
                            AdvisorNote = note,
                            CanStop = canStop,
                            MatchedProcessNames = matchedProcs
                        };
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private static string FormatInstallDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        if (raw.Length == 8 && raw.All(char.IsDigit))
        {
            return $"{raw[..4]}-{raw[4..6]}-{raw[6..8]}";
        }
        return raw;
    }

    public List<StartupItemInfo> GetStartupItems()
    {
        var items = new List<StartupItemInfo>();

        ReadRunKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "User Startup (Registry)", items);
        ReadRunKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Machine Startup (Registry)", items);
        ReadRunKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Machine 32-bit Startup", items);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "User Startup Folder", items);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Common Startup Folder", items);

        return items
            .OrderBy(i => i.IsTrusted) // Untrusted / unsigned first
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ReadRunKey(RegistryKey root, string path, string category, List<StartupItemInfo> items)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            if (key == null) return;

            foreach (var valueName in key.GetValueNames())
            {
                string cmd = key.GetValue(valueName)?.ToString()?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(cmd)) continue;

                string exePath = ExtractExecutablePath(cmd);
                var (sigStatus, signer, trusted) = VerifyAuthenticodeSignature(exePath);

                items.Add(new StartupItemInfo
                {
                    Name = valueName,
                    Category = category,
                    CommandOrPath = cmd,
                    ExecutablePath = exePath,
                    SignatureStatus = sigStatus,
                    SignerName = signer,
                    IsTrusted = trusted
                });
            }
        }
        catch { }
    }

    private static void ReadStartupFolder(string folderPath, string category, List<StartupItemInfo> items)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;

            foreach (var file in Directory.GetFiles(folderPath))
            {
                string fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

                var (sigStatus, signer, trusted) = VerifyAuthenticodeSignature(file);
                items.Add(new StartupItemInfo
                {
                    Name = fileName,
                    Category = category,
                    CommandOrPath = file,
                    ExecutablePath = file,
                    SignatureStatus = sigStatus,
                    SignerName = signer,
                    IsTrusted = trusted
                });
            }
        }
        catch { }
    }

    private static string ExtractExecutablePath(string command)
    {
        string expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        if (expanded.StartsWith('"'))
        {
            int endQuote = expanded.IndexOf('"', 1);
            if (endQuote > 1) return expanded[1..endQuote];
        }

        var match = Regex.Match(expanded, @"^([^\s]+\.(?:exe|dll|bat|cmd|ps1|vbs))", RegexOptions.IgnoreCase);
        if (match.Success) return match.Groups[1].Value;

        int firstSpace = expanded.IndexOf(' ');
        return firstSpace > 0 ? expanded[..firstSpace] : expanded;
    }

    public static (string Status, string Signer, bool IsTrusted) VerifyAuthenticodeSignature(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return ("File Not Found", "—", false);
        }

        try
        {
            bool winTrustValid = WinVerifyTrustHelper.IsTrusted(filePath);
            string signer = "Unknown";

            try
            {
                #pragma warning disable SYSLIB0057
                using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(filePath));
                #pragma warning restore SYSLIB0057
                signer = cert.GetNameInfo(X509NameType.SimpleName, false) ?? cert.Subject;
            }
            catch
            {
                // No embedded Authenticode cert
            }

            if (winTrustValid)
            {
                return ("Signed & Verified", signer, true);
            }

            return signer != "Unknown"
                ? ("Signature Invalid / Untrusted", signer, false)
                : ("Unsigned Executable", "None", false);
        }
        catch
        {
            return ("Check Failed", "—", false);
        }
    }

    private static class WinVerifyTrustHelper
    {
        private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustFileInfo
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustData
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public string? pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WinTrustData pWVTData);

        public static bool IsTrusted(string filePath)
        {
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePath,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };

            IntPtr fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            try
            {
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

                var data = new WinTrustData
                {
                    cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE (fast offline check)
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = fileInfoPtr,
                    dwStateAction = 0,       // WTD_STATEACTION_IGNORE
                    dwProvFlags = 0x00000010 // WTD_REVOCATION_CHECK_NONE
                };

                int result = WinVerifyTrust(IntPtr.Zero, WinTrustActionGenericVerifyV2, ref data);
                return result == 0;
            }
            finally
            {
                Marshal.FreeHGlobal(fileInfoPtr);
            }
        }
    }
}
