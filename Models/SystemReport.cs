using CommunityToolkit.Mvvm.ComponentModel;

namespace SysDiagnostics.Models;

public enum HealthStatus
{
    Healthy,
    Warning,
    Critical,
    Unknown
}

public enum AppImportance
{
    Essential,
    SafeToStop,
    Caution
}

public sealed class HealthSummaryCard
{
    public string Category { get; init; } = string.Empty;
    public string Headline { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public HealthStatus Status { get; init; } = HealthStatus.Unknown;

    public string StatusLabel => Status switch
    {
        HealthStatus.Healthy => "Good",
        HealthStatus.Warning => "Moderate",
        HealthStatus.Critical => "Critical",
        _ => "Unknown"
    };
}

public sealed class CpuInfo
{
    public string ReportedName { get; init; } = "Unknown";
    public string HardwareCpuIdName { get; init; } = "Unknown";
    public string Vendor { get; init; } = "Unknown";
    public string Architecture { get; init; } = "Unknown";
    public int PhysicalCores { get; init; }
    public int LogicalProcessors { get; init; }
    public double? BaseClockMhz { get; init; }
    public double? CurrentClockMhz { get; init; }
    public double? TemperatureCelsius { get; init; }
    public double? LoadPercent { get; init; }
    public double? PackagePowerWatts { get; init; }
}

public sealed class MemoryModuleInfo
{
    public string Slot { get; init; } = "Unknown";
    public string Manufacturer { get; init; } = "Unknown";
    public string PartNumber { get; init; } = "Unknown";
    public double CapacityGb { get; init; }
    public int? SpeedMtps { get; init; }
    public string MemoryType { get; init; } = "Unknown";
}

public sealed class ProcessMemoryConsumer
{
    public string AppName { get; init; } = string.Empty;
    public int ProcessCount { get; init; }
    public double MemoryGb { get; init; }
    public double PercentOfTotal { get; init; }
}

public sealed class MemoryInfo
{
    public double TotalGb { get; init; }
    public double AvailableGb { get; init; }
    public double UsedPercent { get; init; }
    public List<MemoryModuleInfo> Modules { get; init; } = [];
    public List<ProcessMemoryConsumer> TopConsumers { get; init; } = [];
}

public sealed class GpuInfo
{
    public string ReportedName { get; init; } = "Unknown";
    public string HardwareDriverName { get; init; } = string.Empty;
    public string PciVendorId { get; init; } = "Unknown";
    public string PciDeviceId { get; init; } = "Unknown";
    public string PciVendorName { get; init; } = "Unknown";
    public double? VramGb { get; init; }
    public double? RegistryVramGb { get; init; }
    public double? HardwareVramGb { get; init; }
    public double? VramUsedGb { get; init; }
    public string DriverVersion { get; init; } = "Unknown";
    public string DriverDate { get; init; } = "Unknown";
    public double? TemperatureCelsius { get; init; }
    public double? LoadPercent { get; init; }
    public double? PowerWatts { get; init; }
}

public sealed class LogicalVolumeInfo
{
    public string DriveLetter { get; init; } = string.Empty;
    public string VolumeLabel { get; init; } = string.Empty;
    public double TotalUsableGb { get; init; }
    public double FreeGb { get; init; }
    public double UsedGb => Math.Round(Math.Max(0, TotalUsableGb - FreeGb), 1);
    public double UsedPercent => TotalUsableGb > 0 ? Math.Round((UsedGb / TotalUsableGb) * 100.0, 1) : 0;
}

public sealed class StorageInfo
{
    public string Model { get; init; } = "Unknown";
    public string InterfaceType { get; init; } = "Unknown";
    public double TotalGb { get; init; }
    public double FreeGb { get; init; }
    public int? HealthPercent { get; init; }
    public double? TemperatureCelsius { get; init; }
    public string SmartStatus { get; init; } = "Unknown";
    public string SerialNumber { get; init; } = string.Empty;
}

public sealed class BatteryInfo
{
    public bool HasBattery { get; init; }
    public string Status { get; init; } = "No Battery Detected";
    public int? ChargePercent { get; init; }
    public double? DesignCapacityMwh { get; init; }
    public double? FullChargeCapacityMwh { get; init; }
    public double? HealthPercent { get; init; }
    public int? CycleCount { get; init; }
    public double? ChargeDischargeWatts { get; init; }
}

public sealed class OsSecurityInfo
{
    public string OsName { get; init; } = "Windows";
    public string OsVersion { get; init; } = string.Empty;
    public string BuildNumber { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public string Motherboard { get; init; } = "Unknown";
    public string BiosVersion { get; init; } = "Unknown";
    public bool? SecureBootEnabled { get; init; }
    public bool IsAdmin { get; init; }
    public TimeSpan Uptime { get; init; }
}

public sealed partial class InstalledAppInfo : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = "—";
    public string Publisher { get; init; } = "Unknown";
    public string InstallDate { get; init; } = "—";
    public string Source { get; init; } = "Installer / Standalone";
    public string InstallLocation { get; init; } = string.Empty;

    [ObservableProperty]
    private string _runningStatus = string.Empty;

    [ObservableProperty]
    private bool _isRunning;

    public AppImportance Importance { get; init; } = AppImportance.Caution;
    public string AdvisorNote { get; init; } = "Review before stopping";

    [ObservableProperty]
    private bool _canStop;

    public List<string> MatchedProcessNames { get; init; } = [];
}

public sealed class StartupItemInfo
{
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string CommandOrPath { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string SignatureStatus { get; init; } = "Unknown";
    public string SignerName { get; init; } = "—";
    public bool IsTrusted { get; init; }
}

public sealed class SpoofCheckResult
{
    public string CheckName { get; init; } = string.Empty;
    public string ClaimedValue { get; init; } = string.Empty;
    public string HardwareTruthValue { get; init; } = string.Empty;
    public HealthStatus Status { get; init; } = HealthStatus.Unknown;
    public string Explanation { get; init; } = string.Empty;
}

public sealed class FullSystemReport
{
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.Now;
    public OsSecurityInfo OsInfo { get; init; } = new();
    public CpuInfo Cpu { get; init; } = new();
    public MemoryInfo Memory { get; init; } = new();
    public List<GpuInfo> Gpus { get; init; } = [];
    public List<StorageInfo> StorageDrives { get; init; } = [];
    public List<LogicalVolumeInfo> Volumes { get; init; } = [];
    public BatteryInfo Battery { get; init; } = new();
    public List<InstalledAppInfo> InstalledApps { get; init; } = [];
    public List<StartupItemInfo> StartupItems { get; init; } = [];
    public List<SpoofCheckResult> SpoofChecks { get; init; } = [];
    public List<HealthSummaryCard> HealthCards { get; init; } = [];
    public bool SensorDriverActive { get; init; }
}
