using SysDiagnostics.Models;

namespace SysDiagnostics.Services;

public static class HealthScorer
{
    public static List<HealthSummaryCard> Score(FullSystemReport report)
    {
        var cards = new List<HealthSummaryCard>();

        // 1. CPU
        var cpuStatus = HealthStatus.Healthy;
        string cpuLoadText = report.Cpu.LoadPercent.HasValue ? $" • {report.Cpu.LoadPercent:F0}% load" : string.Empty;
        string cpuHeadline = report.Cpu.TemperatureCelsius.HasValue
            ? $"{report.Cpu.TemperatureCelsius:F0}°C • {report.Cpu.PhysicalCores}C/{report.Cpu.LogicalProcessors}T{cpuLoadText}"
            : $"{report.Cpu.PhysicalCores}C / {report.Cpu.LogicalProcessors}T{cpuLoadText}";
        string cpuDetail = report.Cpu.TemperatureCelsius switch
        {
            > 90 => "CPU is running very hot! Check cooling or thermal paste.",
            > 78 => "CPU temperature is warm under current load.",
            not null => "CPU temperature and hardware identity look normal.",
            null when report.OsInfo.IsAdmin => "Running as Admin, but CPU thermal driver (WinRing0) is blocked by Windows 11 Core Isolation / Defender.",
            null => "Run as Administrator to attempt unlocking CPU temperature & wattage sensors."
        };
        if (report.Cpu.TemperatureCelsius > 90) cpuStatus = HealthStatus.Critical;
        else if (report.Cpu.TemperatureCelsius > 78) cpuStatus = HealthStatus.Warning;

        cards.Add(new HealthSummaryCard
        {
            Category = "Processor (CPU)",
            Headline = cpuHeadline,
            Detail = cpuDetail,
            Status = cpuStatus
        });

        // 2. Memory
        var ramStatus = report.Memory.UsedPercent switch
        {
            > 90 => HealthStatus.Critical,
            > 75 => HealthStatus.Warning,
            _ => HealthStatus.Healthy
        };

        string ramDetail;
        if (report.Memory.TopConsumers.Count > 0)
        {
            var topList = string.Join(", ", report.Memory.TopConsumers.Select(c => $"{c.AppName} ({c.PercentOfTotal:F0}%)"));
            ramDetail = $"High RAM apps (≥10%): {topList}.";
        }
        else if (ramStatus != HealthStatus.Healthy)
        {
            ramDetail = $"No single app uses ≥10% — memory is spread across many small (1–9%) background processes. {report.Memory.AvailableGb:F1} GB free.";
        }
        else
        {
            ramDetail = $"{report.Memory.AvailableGb:F1} GB free across {report.Memory.Modules.Count} physical slot(s).";
        }

        cards.Add(new HealthSummaryCard
        {
            Category = "Memory (RAM)",
            Headline = $"{report.Memory.TotalGb:F1} GB ({report.Memory.UsedPercent:F0}% used)",
            Detail = ramDetail,
            Status = ramStatus
        });

        // 3. Storage
        var worstDrive = report.StorageDrives
            .OrderBy(d => d.HealthPercent ?? 100)
            .FirstOrDefault();
        var storageStatus = HealthStatus.Healthy;
        string storageHeadline = worstDrive != null
            ? (worstDrive.HealthPercent.HasValue
                ? $"{worstDrive.HealthPercent}% Health • {worstDrive.TotalGb:F0} GB"
                : $"{worstDrive.SmartStatus} • {worstDrive.TotalGb:F0} GB")
            : "No Drives Found";
        string storageDetail = "All drives report normal S.M.A.R.T. status.";

        if (worstDrive != null)
        {
            if (!worstDrive.SmartStatus.Equals("OK", StringComparison.OrdinalIgnoreCase) || worstDrive.HealthPercent < 50)
            {
                storageStatus = HealthStatus.Critical;
                storageDetail = $"Drive '{worstDrive.Model}' shows degraded health. Back up important data soon.";
            }
            else if (worstDrive.HealthPercent < 80)
            {
                storageStatus = HealthStatus.Warning;
                storageDetail = $"Drive '{worstDrive.Model}' has moderate wear ({worstDrive.HealthPercent}% remaining).";
            }
        }

        cards.Add(new HealthSummaryCard
        {
            Category = "Storage Health (S.M.A.R.T.)",
            Headline = storageHeadline,
            Detail = storageDetail,
            Status = storageStatus
        });

        // 4. Storage Space (All Usable Drives/Volumes)
        if (report.Volumes.Count > 0)
        {
            double totalUsable = Math.Round(report.Volumes.Sum(v => v.TotalUsableGb), 0);
            double totalUsed = Math.Round(report.Volumes.Sum(v => v.UsedGb), 0);
            double overallPct = totalUsable > 0 ? Math.Round((totalUsed / totalUsable) * 100.0, 0) : 0;
            double maxDrivePct = report.Volumes.Max(v => v.UsedPercent);

            var spaceStatus = maxDrivePct switch
            {
                > 90 => HealthStatus.Critical,
                > 80 => HealthStatus.Warning,
                _ => HealthStatus.Healthy
            };

            string perDriveLines = string.Join("\n", report.Volumes.Select(v =>
                $"{v.DriveLetter} {v.UsedGb:F0} / {v.TotalUsableGb:F0} GB used ({v.UsedPercent:F0}%)"));

            cards.Add(new HealthSummaryCard
            {
                Category = "Storage Space",
                Headline = $"{totalUsed:F0} / {totalUsable:F0} GB ({overallPct:F0}% used)",
                Detail = perDriveLines,
                Status = spaceStatus
            });
        }

        // 5. GPU & VRAM Usage
        var primaryGpu = report.Gpus
            .OrderByDescending(g => g.VramGb ?? 0)
            .FirstOrDefault();

        if (primaryGpu != null)
        {
            var vramStatus = HealthStatus.Healthy;
            string vramHeadline;
            if (primaryGpu.VramGb is > 0 && primaryGpu.VramUsedGb.HasValue)
            {
                double vramPct = Math.Round((primaryGpu.VramUsedGb.Value / primaryGpu.VramGb.Value) * 100.0, 0);
                vramHeadline = $"{primaryGpu.VramUsedGb:F1} / {primaryGpu.VramGb:F1} GB ({vramPct:F0}% used)";
                vramStatus = vramPct switch
                {
                    > 90 => HealthStatus.Critical,
                    > 80 => HealthStatus.Warning,
                    _ => HealthStatus.Healthy
                };
            }
            else if (primaryGpu.VramGb is > 0)
            {
                vramHeadline = $"{primaryGpu.VramGb:F1} GB VRAM";
            }
            else
            {
                vramHeadline = "Shared System Memory";
            }

            string gpuLoadPart = primaryGpu.LoadPercent.HasValue ? $" • Load: {primaryGpu.LoadPercent:F0}%" : string.Empty;
            string gpuTempPart = primaryGpu.TemperatureCelsius.HasValue ? $" • {primaryGpu.TemperatureCelsius:F0}°C" : string.Empty;

            cards.Add(new HealthSummaryCard
            {
                Category = "GPU & VRAM",
                Headline = vramHeadline,
                Detail = $"{primaryGpu.ReportedName}{gpuLoadPart}{gpuTempPart}",
                Status = vramStatus
            });
        }

        // 4. Battery
        if (report.Battery.HasBattery)
        {
            var batStatus = HealthStatus.Healthy;
            string batHeadline = report.Battery.HealthPercent.HasValue
                ? $"{report.Battery.HealthPercent:F0}% Health ({report.Battery.ChargePercent ?? 0}% charged)"
                : $"{report.Battery.ChargePercent ?? 0}% • {report.Battery.Status}";
            string batDetail = report.Battery.HealthPercent switch
            {
                < 60 => "Battery is critically degraded — replacement recommended soon.",
                < 80 => "Battery shows moderate age wear.",
                not null => "Battery capacity is in good condition.",
                null => "Run as Administrator to read Design vs. Full Charge capacity."
            };
            if (report.Battery.HealthPercent < 60) batStatus = HealthStatus.Critical;
            else if (report.Battery.HealthPercent < 80) batStatus = HealthStatus.Warning;

            cards.Add(new HealthSummaryCard
            {
                Category = "Battery",
                Headline = batHeadline,
                Detail = batDetail,
                Status = batStatus
            });
        }
        else
        {
            cards.Add(new HealthSummaryCard
            {
                Category = "Battery",
                Headline = "Desktop / AC Power",
                Detail = "No internal battery detected on this system.",
                Status = HealthStatus.Healthy
            });
        }

        // 5. Anti-Spoof & Hardware Truth
        bool anySpoofIssue = report.SpoofChecks.Any(c => c.Status == HealthStatus.Critical);
        bool anySpoofWarn = report.SpoofChecks.Any(c => c.Status == HealthStatus.Warning);
        cards.Add(new HealthSummaryCard
        {
            Category = "Hardware Verification",
            Headline = anySpoofIssue ? "Mismatch Detected" : anySpoofWarn ? "Minor Discrepancy" : "Verified Authentic",
            Detail = anySpoofIssue
                ? "OS-reported hardware does not match low-level hardware IDs!"
                : "OS-reported CPU, RAM, and GPU match low-level hardware signatures.",
            Status = anySpoofIssue ? HealthStatus.Critical : anySpoofWarn ? HealthStatus.Warning : HealthStatus.Healthy
        });

        // 6. Software & Startup Trust
        int untrustedStartup = report.StartupItems.Count(s => !s.IsTrusted);
        var trustStatus = untrustedStartup > 0 ? HealthStatus.Warning : HealthStatus.Healthy;
        cards.Add(new HealthSummaryCard
        {
            Category = "Software & Startup Trust",
            Headline = $"{report.InstalledApps.Count} Apps • {untrustedStartup} Unsigned Startup",
            Detail = untrustedStartup == 0
                ? "All detected startup programs have valid digital signatures."
                : $"{untrustedStartup} startup item(s) lack a verified publisher signature. Review in Software Audit.",
            Status = trustStatus
        });

        return cards;
    }
}
