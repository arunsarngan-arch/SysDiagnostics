using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using SysDiagnostics.Models;

namespace SysDiagnostics.Services;

public sealed class HardwareService : IDisposable
{
    private Computer? _liveComputer;

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public void Dispose()
    {
        try { _liveComputer?.Close(); } catch { }
        _liveComputer = null;
    }

    private Computer EnsureLiveComputer()
    {
        if (_liveComputer != null) return _liveComputer;

        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsBatteryEnabled = true,
            IsMotherboardEnabled = false
        };
        computer.Open();
        _liveComputer = computer;
        return computer;
    }

    public (OsSecurityInfo Os, CpuInfo Cpu, MemoryInfo Memory, List<GpuInfo> Gpus, List<StorageInfo> Storage, List<LogicalVolumeInfo> Volumes, BatteryInfo Battery, bool SensorDriverActive) CollectAll()
    {
        var sensors = CollectLibreHardwareSensors();

        var os = CollectOsInfo();
        var cpu = CollectCpuInfo(sensors);
        var memory = CollectMemoryInfo();
        var gpus = CollectGpuInfo(sensors);
        var storage = CollectStorageInfo(sensors);
        var volumes = CollectLogicalVolumes();
        var battery = CollectBatteryInfo(sensors);

        return (os, cpu, memory, gpus, storage, volumes, battery, sensors.DriverActive);
    }

    private static string GetRawCpuIdBrandString()
    {
        if (!X86Base.IsSupported)
        {
            return RuntimeInformation.ProcessArchitecture.ToString();
        }

        try
        {
            var (maxExtLeaf, _, _, _) = X86Base.CpuId(unchecked((int)0x80000000), 0);
            if ((uint)maxExtLeaf < 0x80000004)
            {
                return "CPUID Brand Unsupported";
            }

            Span<byte> buffer = stackalloc byte[48];
            int offset = 0;
            for (uint leaf = 0x80000002; leaf <= 0x80000004; leaf++)
            {
                var (eax, ebx, ecx, edx) = X86Base.CpuId(unchecked((int)leaf), 0);
                BitConverter.TryWriteBytes(buffer.Slice(offset, 4), eax);
                BitConverter.TryWriteBytes(buffer.Slice(offset + 4, 4), ebx);
                BitConverter.TryWriteBytes(buffer.Slice(offset + 8, 4), ecx);
                BitConverter.TryWriteBytes(buffer.Slice(offset + 12, 4), edx);
                offset += 16;
            }

            return Encoding.ASCII.GetString(buffer).TrimEnd('\0').Trim();
        }
        catch
        {
            return "Unavailable";
        }
    }

    private static string GetRawCpuIdVendor()
    {
        if (!X86Base.IsSupported)
        {
            return RuntimeInformation.ProcessArchitecture.ToString();
        }

        try
        {
            var (_, ebx, ecx, edx) = X86Base.CpuId(0, 0);
            Span<byte> buffer = stackalloc byte[12];
            BitConverter.TryWriteBytes(buffer[..4], ebx);
            BitConverter.TryWriteBytes(buffer[4..8], edx);
            BitConverter.TryWriteBytes(buffer[8..12], ecx);
            return Encoding.ASCII.GetString(buffer).TrimEnd('\0').Trim();
        }
        catch
        {
            return "Unknown";
        }
    }

    private sealed class SensorSnapshot
    {
        public bool DriverActive { get; set; }
        public double? CpuTemp { get; set; }
        public double? CpuLoad { get; set; }
        public double? CpuClock { get; set; }
        public double? CpuPower { get; set; }
        public Dictionary<string, (double? Temp, double? Load, double? Power, double? VramUsedGb, double? VramTotalGb)> GpuMetrics { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, (int? Health, double? Temp)> StorageMetrics { get; } = new(StringComparer.OrdinalIgnoreCase);
        public double? BatteryDesignMwh { get; set; }
        public double? BatteryFullMwh { get; set; }
        public double? BatteryChargeRateW { get; set; }
    }

    public FullSystemReport RefreshLiveMetrics(FullSystemReport current)
    {
        var sensors = CollectLibreHardwareSensors();

        var cpu = new CpuInfo
        {
            ReportedName = current.Cpu.ReportedName,
            HardwareCpuIdName = current.Cpu.HardwareCpuIdName,
            Vendor = current.Cpu.Vendor,
            Architecture = current.Cpu.Architecture,
            PhysicalCores = current.Cpu.PhysicalCores,
            LogicalProcessors = current.Cpu.LogicalProcessors,
            BaseClockMhz = current.Cpu.BaseClockMhz,
            CurrentClockMhz = sensors.CpuClock ?? current.Cpu.CurrentClockMhz,
            TemperatureCelsius = sensors.CpuTemp ?? ReadFallbackCpuTempCelsius() ?? current.Cpu.TemperatureCelsius,
            LoadPercent = sensors.CpuLoad ?? ReadFallbackCpuLoadPercent() ?? current.Cpu.LoadPercent,
            PackagePowerWatts = sensors.CpuPower ?? current.Cpu.PackagePowerWatts
        };

        var (liveTotalGb, liveAvailGb, liveUsedPct) = GetFastMemoryStatus();
        double totalGb = liveTotalGb > 0 ? liveTotalGb : current.Memory.TotalGb;
        double availGb = liveTotalGb > 0 ? liveAvailGb : current.Memory.AvailableGb;
        double usedPct = liveTotalGb > 0 ? liveUsedPct : current.Memory.UsedPercent;

        var memory = new MemoryInfo
        {
            TotalGb = totalGb,
            AvailableGb = availGb,
            UsedPercent = usedPct,
            Modules = current.Memory.Modules,
            TopConsumers = CollectTopMemoryConsumers(totalGb)
        };

        double? perfVramUsed = ReadPerfCounterDedicatedVramUsedGb();
        var gpus = current.Gpus.Select(g =>
        {
            var sensorMatch = sensors.GpuMetrics.FirstOrDefault(kv =>
                g.ReportedName.Contains(kv.Key, StringComparison.OrdinalIgnoreCase) ||
                kv.Key.Contains(g.ReportedName, StringComparison.OrdinalIgnoreCase));

            return new GpuInfo
            {
                ReportedName = g.ReportedName,
                HardwareDriverName = !string.IsNullOrEmpty(g.HardwareDriverName) ? g.HardwareDriverName : (sensorMatch.Key ?? string.Empty),
                PciVendorId = g.PciVendorId,
                PciDeviceId = g.PciDeviceId,
                PciVendorName = g.PciVendorName,
                VramGb = sensorMatch.Value.VramTotalGb ?? g.VramGb,
                RegistryVramGb = g.RegistryVramGb,
                HardwareVramGb = sensorMatch.Value.VramTotalGb ?? g.HardwareVramGb,
                VramUsedGb = sensorMatch.Value.VramUsedGb ?? perfVramUsed ?? g.VramUsedGb,
                DriverVersion = g.DriverVersion,
                DriverDate = g.DriverDate,
                TemperatureCelsius = sensorMatch.Value.Temp ?? g.TemperatureCelsius,
                LoadPercent = sensorMatch.Value.Load ?? g.LoadPercent,
                PowerWatts = sensorMatch.Value.Power ?? g.PowerWatts
            };
        }).ToList();

        var volumes = CollectLogicalVolumes();
        var battery = CollectBatteryInfo(sensors);

        var updated = new FullSystemReport
        {
            GeneratedAt = DateTimeOffset.Now,
            OsInfo = current.OsInfo,
            Cpu = cpu,
            Memory = memory,
            Gpus = gpus,
            StorageDrives = current.StorageDrives,
            Volumes = volumes,
            Battery = battery,
            InstalledApps = current.InstalledApps,
            StartupItems = current.StartupItems,
            SpoofChecks = current.SpoofChecks,
            SensorDriverActive = sensors.DriverActive
        };
        updated.HealthCards.AddRange(HealthScorer.Score(updated));
        return updated;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private static (double TotalGb, double AvailGb, double UsedPct) GetFastMemoryStatus()
    {
        try
        {
            var memStatus = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref memStatus) && memStatus.ullTotalPhys > 0)
            {
                double totalGb = Math.Round(memStatus.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 2);
                double availGb = Math.Round(memStatus.ullAvailPhys / (1024.0 * 1024.0 * 1024.0), 2);
                return (totalGb, availGb, memStatus.dwMemoryLoad);
            }
        }
        catch { }
        return (0, 0, 0);
    }

    private SensorSnapshot CollectLibreHardwareSensors()
    {
        var snapshot = new SensorSnapshot();
        try
        {
            var computer = EnsureLiveComputer();
            snapshot.DriverActive = IsAdministrator();

            foreach (var hw in computer.Hardware)
            {
                hw.Update();
                foreach (var sub in hw.SubHardware)
                {
                    sub.Update();
                }

                if (hw.HardwareType == HardwareType.Cpu)
                {
                    snapshot.CpuTemp = FindSensor(hw, SensorType.Temperature, "Package", "Tctl", "Core Average", "Core");
                    snapshot.CpuLoad = FindSensor(hw, SensorType.Load, "CPU Total");
                    snapshot.CpuClock = FindSensor(hw, SensorType.Clock, "Core #1", "Core #0", "CPU Core");
                    snapshot.CpuPower = FindSensor(hw, SensorType.Power, "Package", "CPU Package");
                }
                else if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
                {
                    var temp = FindSensor(hw, SensorType.Temperature, "GPU Core", "GPU");
                    var load = FindSensor(hw, SensorType.Load, "GPU Core", "D3D 3D");
                    var power = FindSensor(hw, SensorType.Power, "GPU Package", "GPU Power", "GPU Core");
                    var vramUsedMb = FindSensor(hw, SensorType.SmallData, "GPU Memory Used");
                    var vramTotalMb = FindSensor(hw, SensorType.SmallData, "GPU Memory Total");
                    double? vramUsedGb = vramUsedMb.HasValue ? Math.Round(vramUsedMb.Value / 1024.0, 2) : null;
                    double? vramTotalGb = vramTotalMb.HasValue ? Math.Round(vramTotalMb.Value / 1024.0, 2) : null;
                    snapshot.GpuMetrics[hw.Name] = (temp, load, power, vramUsedGb, vramTotalGb);
                }
                else if (hw.HardwareType == HardwareType.Storage)
                {
                    var health = FindSensor(hw, SensorType.Level, "Remaining Life", "Available Spare");
                    var temp = FindSensor(hw, SensorType.Temperature, "Temperature");
                    snapshot.StorageMetrics[hw.Name] = (health.HasValue ? (int)Math.Round(health.Value) : null, temp);
                }
                else if (hw.HardwareType == HardwareType.Battery)
                {
                    snapshot.BatteryDesignMwh = FindSensor(hw, SensorType.Energy, "Designed Capacity");
                    snapshot.BatteryFullMwh = FindSensor(hw, SensorType.Energy, "Full Charged Capacity");
                    snapshot.BatteryChargeRateW = FindSensor(hw, SensorType.Power, "Charge Rate", "Discharge Rate");
                }
            }
        }
        catch
        {
            // Graceful fallback when driver cannot initialize
        }

        return snapshot;
    }

    private static double? FindSensor(IHardware hw, SensorType type, params string[] preferredNames)
    {
        var allSensors = hw.Sensors
            .Concat(hw.SubHardware.SelectMany(s => s.Sensors))
            .Where(s => s.SensorType == type && s.Value.HasValue)
            .ToList();

        foreach (var pref in preferredNames)
        {
            var match = allSensors.FirstOrDefault(s => s.Name.Contains(pref, StringComparison.OrdinalIgnoreCase));
            if (match?.Value is float f && !float.IsNaN(f))
            {
                return Math.Round(f, 1);
            }
        }

        var first = allSensors.FirstOrDefault();
        return first?.Value is float val && !float.IsNaN(val) ? Math.Round(val, 1) : null;
    }

    private static OsSecurityInfo CollectOsInfo()
    {
        string osName = "Windows";
        string osVersion = Environment.OSVersion.Version.ToString();
        string build = string.Empty;
        string board = "Unknown";
        string bios = "Unknown";

        try
        {
            using var osSearcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in osSearcher.Get())
            {
                osName = obj["Caption"]?.ToString()?.Trim() ?? osName;
                osVersion = obj["Version"]?.ToString() ?? osVersion;
                build = obj["BuildNumber"]?.ToString() ?? build;
                break;
            }
        }
        catch { }

        try
        {
            using var boardSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject obj in boardSearcher.Get())
            {
                board = $"{obj["Manufacturer"]?.ToString()?.Trim()} {obj["Product"]?.ToString()?.Trim()}".Trim();
                break;
            }
        }
        catch { }

        try
        {
            using var biosSearcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
            foreach (ManagementObject obj in biosSearcher.Get())
            {
                bios = obj["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? bios;
                break;
            }
        }
        catch { }

        bool? secureBoot = null;
        try
        {
            using var sbKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (sbKey?.GetValue("UEFISecureBootEnabled") is int val)
            {
                secureBoot = val == 1;
            }
        }
        catch { }

        return new OsSecurityInfo
        {
            OsName = osName,
            OsVersion = osVersion,
            BuildNumber = build,
            MachineName = Environment.MachineName,
            UserName = Environment.UserName,
            Motherboard = string.IsNullOrWhiteSpace(board) ? "Unknown" : board,
            BiosVersion = bios,
            SecureBootEnabled = secureBoot,
            IsAdmin = IsAdministrator(),
            Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64)
        };
    }

    private static CpuInfo CollectCpuInfo(SensorSnapshot sensors)
    {
        string reportedName = Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
            "ProcessorNameString",
            null)?.ToString()?.Trim() ?? "Unknown";

        int physicalCores = 0;
        int logicalProcessors = Environment.ProcessorCount;
        double? baseClock = null;

        try
        {
            using var cpuSearcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
            foreach (ManagementObject obj in cpuSearcher.Get())
            {
                if (reportedName == "Unknown")
                {
                    reportedName = obj["Name"]?.ToString()?.Trim() ?? "Unknown";
                }
                physicalCores += Convert.ToInt32(obj["NumberOfCores"] ?? 0);
                logicalProcessors = Convert.ToInt32(obj["NumberOfLogicalProcessors"] ?? logicalProcessors);
                if (obj["MaxClockSpeed"] != null)
                {
                    baseClock = Convert.ToDouble(obj["MaxClockSpeed"]);
                }
            }
        }
        catch { }

        return new CpuInfo
        {
            ReportedName = reportedName,
            HardwareCpuIdName = GetRawCpuIdBrandString(),
            Vendor = GetRawCpuIdVendor(),
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            PhysicalCores = physicalCores > 0 ? physicalCores : logicalProcessors,
            LogicalProcessors = logicalProcessors,
            BaseClockMhz = baseClock,
            CurrentClockMhz = sensors.CpuClock,
            TemperatureCelsius = sensors.CpuTemp ?? ReadFallbackCpuTempCelsius(),
            LoadPercent = sensors.CpuLoad ?? ReadFallbackCpuLoadPercent(),
            PackagePowerWatts = sensors.CpuPower
        };
    }

    private static double? ReadFallbackCpuTempCelsius()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["CurrentTemperature"] != null)
                {
                    double tenthsKelvin = Convert.ToDouble(obj["CurrentTemperature"]);
                    double celsius = Math.Round((tenthsKelvin / 10.0) - 273.15, 1);
                    if (celsius is > 10 and < 120) return celsius;
                }
            }
        }
        catch { }

        try
        {
            if (PerformanceCounterCategory.Exists("Thermal Zone Information"))
            {
                var cat = new PerformanceCounterCategory("Thermal Zone Information");
                foreach (var inst in cat.GetInstanceNames())
                {
                    using var counter = new PerformanceCounter("Thermal Zone Information", "Temperature", inst, true);
                    double kelvin = counter.NextValue();
                    double celsius = Math.Round(kelvin - 273.15, 1);
                    if (celsius is > 10 and < 120) return celsius;
                }
            }
        }
        catch { }

        return null;
    }

    private static PerformanceCounter? _cpuLoadCounter;

    private static double? ReadFallbackCpuLoadPercent()
    {
        try
        {
            if (_cpuLoadCounter == null)
            {
                _cpuLoadCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                _cpuLoadCounter.NextValue(); // prime first sample
                return null;
            }
            return Math.Round(_cpuLoadCounter.NextValue(), 1);
        }
        catch
        {
            return null;
        }
    }

    private static MemoryInfo CollectMemoryInfo()
    {
        double totalGb = 0;
        double availableGb = 0;
        var modules = new List<MemoryModuleInfo>();

        try
        {
            using var osSearcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in osSearcher.Get())
            {
                double totalKb = Convert.ToDouble(obj["TotalVisibleMemorySize"] ?? 0);
                double freeKb = Convert.ToDouble(obj["FreePhysicalMemory"] ?? 0);
                totalGb = Math.Round(totalKb / (1024.0 * 1024.0), 2);
                availableGb = Math.Round(freeKb / (1024.0 * 1024.0), 2);
                break;
            }
        }
        catch { }

        try
        {
            using var memSearcher = new ManagementObjectSearcher("SELECT DeviceLocator, Manufacturer, PartNumber, Capacity, Speed, SMBIOSMemoryType FROM Win32_PhysicalMemory");
            foreach (ManagementObject obj in memSearcher.Get())
            {
                double capBytes = Convert.ToDouble(obj["Capacity"] ?? 0);
                int? speed = obj["Speed"] != null ? Convert.ToInt32(obj["Speed"]) : null;
                int smbiosType = obj["SMBIOSMemoryType"] != null ? Convert.ToInt32(obj["SMBIOSMemoryType"]) : 0;

                modules.Add(new MemoryModuleInfo
                {
                    Slot = obj["DeviceLocator"]?.ToString()?.Trim() ?? "DIMM",
                    Manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown",
                    PartNumber = obj["PartNumber"]?.ToString()?.Trim() ?? "Unknown",
                    CapacityGb = Math.Round(capBytes / (1024.0 * 1024.0 * 1024.0), 2),
                    SpeedMtps = speed,
                    MemoryType = MapSmbiosMemoryType(smbiosType)
                });
            }
        }
        catch { }

        double usedPercent = totalGb > 0 ? Math.Round(((totalGb - availableGb) / totalGb) * 100.0, 1) : 0;
        var topConsumers = CollectTopMemoryConsumers(totalGb);

        return new MemoryInfo
        {
            TotalGb = totalGb,
            AvailableGb = availableGb,
            UsedPercent = usedPercent,
            Modules = modules,
            TopConsumers = topConsumers
        };
    }

    private static List<ProcessMemoryConsumer> CollectTopMemoryConsumers(double totalRamGb)
    {
        if (totalRamGb <= 0) return [];

        double totalRamBytes = totalRamGb * 1024.0 * 1024.0 * 1024.0;
        var grouped = new Dictionary<string, (long Bytes, int Count)>(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                long ws = proc.WorkingSet64;
                string name = proc.ProcessName;
                if (grouped.TryGetValue(name, out var existing))
                {
                    grouped[name] = (existing.Bytes + ws, existing.Count + 1);
                }
                else
                {
                    grouped[name] = (ws, 1);
                }
            }
            catch
            {
                // Access denied or process exited
            }
            finally
            {
                proc.Dispose();
            }
        }

        return grouped
            .Select(kv =>
            {
                double gb = Math.Round(kv.Value.Bytes / (1024.0 * 1024.0 * 1024.0), 2);
                double pct = Math.Round((kv.Value.Bytes / totalRamBytes) * 100.0, 1);
                return new ProcessMemoryConsumer
                {
                    AppName = kv.Key,
                    ProcessCount = kv.Value.Count,
                    MemoryGb = gb,
                    PercentOfTotal = pct
                };
            })
            .Where(c => c.PercentOfTotal >= 10.0)
            .OrderByDescending(c => c.PercentOfTotal)
            .ToList();
    }

    private static string MapSmbiosMemoryType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => "Unknown"
    };

    private static List<GpuInfo> CollectGpuInfo(SensorSnapshot sensors)
    {
        var gpus = new List<GpuInfo>();
        try
        {
            using var gpuSearcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController");
            foreach (ManagementObject obj in gpuSearcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "Unknown GPU";
                string pnp = obj["PNPDeviceID"]?.ToString() ?? string.Empty;
                var (venId, devId, venName) = ParsePciIds(pnp);

                double? vramGb = null;
                if (obj["AdapterRAM"] != null && ulong.TryParse(obj["AdapterRAM"].ToString(), out ulong ramBytes) && ramBytes > 0)
                {
                    vramGb = Math.Round(ramBytes / (1024.0 * 1024.0 * 1024.0), 2);
                }

                string driverVer = obj["DriverVersion"]?.ToString() ?? "Unknown";
                string driverDateRaw = obj["DriverDate"]?.ToString() ?? string.Empty;
                string driverDate = driverDateRaw.Length >= 8
                    ? $"{driverDateRaw[..4]}-{driverDateRaw[4..6]}-{driverDateRaw[6..8]}"
                    : "Unknown";

                var sensorMatch = sensors.GpuMetrics.FirstOrDefault(kv =>
                    name.Contains(kv.Key, StringComparison.OrdinalIgnoreCase) ||
                    kv.Key.Contains(name, StringComparison.OrdinalIgnoreCase));

                // Fallback: if ReportedName was spoofed in Registry, match by single GPU or PCI vendor name
                if (string.IsNullOrEmpty(sensorMatch.Key) && sensors.GpuMetrics.Count > 0)
                {
                    sensorMatch = sensors.GpuMetrics.FirstOrDefault(kv =>
                        kv.Key.Contains(venName, StringComparison.OrdinalIgnoreCase));
                    if (string.IsNullOrEmpty(sensorMatch.Key) && sensors.GpuMetrics.Count == 1)
                    {
                        sensorMatch = sensors.GpuMetrics.First();
                    }
                }

                double? regVramGb = ReadRegistryVramGb(name) ?? vramGb;
                double? hwVramGb = sensorMatch.Value.VramTotalGb;
                double? finalVramGb = hwVramGb ?? regVramGb;
                double? finalVramUsedGb = sensorMatch.Value.VramUsedGb ?? ReadPerfCounterDedicatedVramUsedGb();

                gpus.Add(new GpuInfo
                {
                    ReportedName = name,
                    HardwareDriverName = sensorMatch.Key ?? string.Empty,
                    PciVendorId = venId,
                    PciDeviceId = devId,
                    PciVendorName = venName,
                    VramGb = finalVramGb,
                    RegistryVramGb = regVramGb,
                    HardwareVramGb = hwVramGb,
                    VramUsedGb = finalVramUsedGb,
                    DriverVersion = driverVer,
                    DriverDate = driverDate,
                    TemperatureCelsius = sensorMatch.Value.Temp,
                    LoadPercent = sensorMatch.Value.Load,
                    PowerWatts = sensorMatch.Value.Power
                });
            }
        }
        catch { }

        return gpus;
    }

    private static double? ReadRegistryVramGb(string gpuName)
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey == null) return null;

            foreach (var subName in classKey.GetSubKeyNames())
            {
                if (!subName.All(char.IsDigit)) continue;
                try
                {
                    using var sub = classKey.OpenSubKey(subName);
                    if (sub == null) continue;
                    string? desc = sub.GetValue("DriverDesc")?.ToString();
                    if (string.IsNullOrWhiteSpace(desc) || !desc.Equals(gpuName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    object? qwMem = sub.GetValue("HardwareInformation.qwMemorySize");
                    if (qwMem is long l && l > 0)
                        return Math.Round(l / (1024.0 * 1024.0 * 1024.0), 2);
                    if (qwMem is byte[] bytes && bytes.Length >= 8)
                    {
                        ulong val = BitConverter.ToUInt64(bytes, 0);
                        if (val > 0) return Math.Round(val / (1024.0 * 1024.0 * 1024.0), 2);
                    }
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private static double? ReadPerfCounterDedicatedVramUsedGb()
    {
        try
        {
            if (!PerformanceCounterCategory.Exists("GPU Adapter Memory")) return null;
            var category = new PerformanceCounterCategory("GPU Adapter Memory");
            double totalBytes = 0;
            foreach (var instance in category.GetInstanceNames())
            {
                try
                {
                    using var counter = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", instance, true);
                    float val = counter.NextValue();
                    if (val > 0) totalBytes += val;
                }
                catch { }
            }
            return totalBytes > 0 ? Math.Round(totalBytes / (1024.0 * 1024.0 * 1024.0), 2) : null;
        }
        catch
        {
            return null;
        }
    }

    private static List<LogicalVolumeInfo> CollectLogicalVolumes()
    {
        var volumes = new List<LogicalVolumeInfo>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    double totalGb = Math.Round(drive.TotalSize / (1024.0 * 1024.0 * 1024.0), 1);
                    double freeGb = Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
                    volumes.Add(new LogicalVolumeInfo
                    {
                        DriveLetter = drive.Name.TrimEnd('\\'),
                        VolumeLabel = drive.VolumeLabel,
                        TotalUsableGb = totalGb,
                        FreeGb = freeGb
                    });
                }
                catch { }
            }
        }
        catch { }
        return volumes;
    }

    private static (string VendorId, string DeviceId, string VendorName) ParsePciIds(string pnpDeviceId)
    {
        var venMatch = Regex.Match(pnpDeviceId, @"VEN_([0-9A-Fa-f]{4})");
        var devMatch = Regex.Match(pnpDeviceId, @"DEV_([0-9A-Fa-f]{4})");
        string venId = venMatch.Success ? venMatch.Groups[1].Value.ToUpperInvariant() : "Unknown";
        string devId = devMatch.Success ? devMatch.Groups[1].Value.ToUpperInvariant() : "Unknown";

        string venName = venId switch
        {
            "10DE" => "NVIDIA",
            "1002" => "AMD",
            "8086" => "Intel",
            "1414" => "Microsoft (Virtual/Basic)",
            "15AD" => "VMware",
            _ => venId == "Unknown" ? "Unknown" : $"Vendor 0x{venId}"
        };

        return (venId, devId, venName);
    }

    private static List<StorageInfo> CollectStorageInfo(SensorSnapshot sensors)
    {
        var drives = new List<StorageInfo>();

        double systemFreeGb = 0;
        double systemTotalGb = 0;
        try
        {
            var sysDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            if (sysDrive.IsReady)
            {
                systemTotalGb = Math.Round(sysDrive.TotalSize / (1024.0 * 1024.0 * 1024.0), 1);
                systemFreeGb = Math.Round(sysDrive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
            }
        }
        catch { }

        try
        {
            using var diskSearcher = new ManagementObjectSearcher("SELECT Model, InterfaceType, Size, Status, SerialNumber FROM Win32_DiskDrive");
            bool first = true;
            foreach (ManagementObject obj in diskSearcher.Get())
            {
                string model = obj["Model"]?.ToString()?.Trim() ?? "Unknown Drive";
                string iface = obj["InterfaceType"]?.ToString()?.Trim() ?? "Unknown";
                double sizeBytes = Convert.ToDouble(obj["Size"] ?? 0);
                double totalGb = Math.Round(sizeBytes / (1024.0 * 1024.0 * 1024.0), 1);
                string smart = obj["Status"]?.ToString()?.Trim() ?? "Unknown";
                string serial = obj["SerialNumber"]?.ToString()?.Trim() ?? string.Empty;

                var sensorMatch = sensors.StorageMetrics.FirstOrDefault(kv =>
                    model.Contains(kv.Key, StringComparison.OrdinalIgnoreCase) ||
                    kv.Key.Contains(model, StringComparison.OrdinalIgnoreCase));

                drives.Add(new StorageInfo
                {
                    Model = model,
                    InterfaceType = iface,
                    TotalGb = totalGb > 0 ? totalGb : systemTotalGb,
                    FreeGb = first ? systemFreeGb : 0,
                    HealthPercent = sensorMatch.Value.Health,
                    TemperatureCelsius = sensorMatch.Value.Temp,
                    SmartStatus = smart,
                    SerialNumber = serial
                });
                first = false;
            }
        }
        catch { }

        return drives;
    }

    private static BatteryInfo CollectBatteryInfo(SensorSnapshot sensors)
    {
        try
        {
            using var batSearcher = new ManagementObjectSearcher("SELECT BatteryStatus, EstimatedChargeRemaining, DesignCapacity FROM Win32_Battery");
            foreach (ManagementObject obj in batSearcher.Get())
            {
                int? charge = obj["EstimatedChargeRemaining"] != null ? Convert.ToInt32(obj["EstimatedChargeRemaining"]) : null;
                int statusCode = obj["BatteryStatus"] != null ? Convert.ToInt32(obj["BatteryStatus"]) : 0;

                double? design = sensors.BatteryDesignMwh;
                double? full = sensors.BatteryFullMwh;
                double? health = (design > 0 && full > 0) ? Math.Round((full.Value / design.Value) * 100.0, 1) : null;

                string status = statusCode switch
                {
                    1 => "Discharging",
                    2 => "AC Connected / Charging",
                    3 => "Fully Charged",
                    4 => "Low",
                    5 => "Critical",
                    6 => "Charging",
                    _ => "Active"
                };

                return new BatteryInfo
                {
                    HasBattery = true,
                    Status = status,
                    ChargePercent = charge,
                    DesignCapacityMwh = design,
                    FullChargeCapacityMwh = full,
                    HealthPercent = health,
                    ChargeDischargeWatts = sensors.BatteryChargeRateW
                };
            }
        }
        catch { }

        return new BatteryInfo { HasBattery = false, Status = "Desktop / No Battery" };
    }
}
