using System.Diagnostics;
using System.IO;
using SysDiagnostics.Models;

namespace SysDiagnostics.Services;

public sealed class AntiSpoofService
{
    public List<SpoofCheckResult> RunChecks(CpuInfo cpu, MemoryInfo memory, List<GpuInfo> gpus)
    {
        var results = new List<SpoofCheckResult>();

        // 1. CPU Registry Name vs Raw Hardware CPUID
        bool cpuMatches = Normalize(cpu.ReportedName).Contains(Normalize(cpu.HardwareCpuIdName), StringComparison.OrdinalIgnoreCase)
                          || Normalize(cpu.HardwareCpuIdName).Contains(Normalize(cpu.ReportedName), StringComparison.OrdinalIgnoreCase);

        results.Add(new SpoofCheckResult
        {
            CheckName = "CPU Identity (OS Registry vs. Hardware CPUID)",
            ClaimedValue = cpu.ReportedName,
            HardwareTruthValue = cpu.HardwareCpuIdName,
            Status = cpuMatches ? HealthStatus.Healthy : HealthStatus.Critical,
            Explanation = cpuMatches
                ? "Windows Registry CPU name matches the processor's hardwired CPUID instruction."
                : "Mismatch detected! The OS Registry CPU name does not match the processor's raw CPUID signature."
        });

        // 2. RAM OS Total vs Physical SMBIOS DIMM Sum
        if (memory.Modules.Count > 0)
        {
            double dimmSumGb = Math.Round(memory.Modules.Sum(m => m.CapacityGb), 2);
            double diffRatio = dimmSumGb > 0 ? Math.Abs(dimmSumGb - memory.TotalGb) / dimmSumGb : 0;
            bool ramConsistent = diffRatio <= 0.15; // allow up to 15% hardware/iGPU reserved

            results.Add(new SpoofCheckResult
            {
                CheckName = "RAM Capacity (OS Visible vs. Physical DIMM Slots)",
                ClaimedValue = $"{memory.TotalGb:F1} GB usable",
                HardwareTruthValue = $"{dimmSumGb:F1} GB across {memory.Modules.Count} slot(s)",
                Status = ramConsistent ? HealthStatus.Healthy : HealthStatus.Warning,
                Explanation = ramConsistent
                    ? "Installed physical memory sticks match OS-reported usable RAM (accounting for hardware/iGPU reservation)."
                    : "Noticeable gap between physical DIMM capacity and OS-usable RAM (check BIOS memory remapping or faulty stick)."
            });
        }

        // 3. GPU Reported Name vs PCI Vendor ID & Direct Hardware Driver Name
        foreach (var gpu in gpus)
        {
            bool vendorConsistent = IsGpuVendorConsistent(gpu);
            results.Add(new SpoofCheckResult
            {
                CheckName = $"GPU PCI Verification ({gpu.ReportedName})",
                ClaimedValue = gpu.ReportedName,
                HardwareTruthValue = $"PCI {gpu.PciVendorId}:{gpu.PciDeviceId} ({gpu.PciVendorName})",
                Status = vendorConsistent ? HealthStatus.Healthy : HealthStatus.Critical,
                Explanation = vendorConsistent
                    ? "GPU display name matches its hardware PCI Vendor ID."
                    : "Mismatch! GPU display name does not match its hardware PCI Vendor ID (possible Registry spoof)."
            });

            if (!string.IsNullOrWhiteSpace(gpu.HardwareDriverName))
            {
                bool driverNameMatches =
                    Normalize(gpu.ReportedName).Contains(Normalize(gpu.HardwareDriverName), StringComparison.OrdinalIgnoreCase) ||
                    Normalize(gpu.HardwareDriverName).Contains(Normalize(gpu.ReportedName), StringComparison.OrdinalIgnoreCase);

                results.Add(new SpoofCheckResult
                {
                    CheckName = $"GPU Driver vs. Display Name ({gpu.HardwareDriverName})",
                    ClaimedValue = gpu.ReportedName,
                    HardwareTruthValue = gpu.HardwareDriverName,
                    Status = driverNameMatches ? HealthStatus.Healthy : HealthStatus.Critical,
                    Explanation = driverNameMatches
                        ? "Windows Display Adapter name matches the direct NVAPI/ADL/D3DKMT hardware driver name."
                        : "Mismatch! Windows Display Adapter name differs from direct GPU hardware driver name (possible Registry DriverDesc edit)."
                });
            }

            if (gpu.HardwareVramGb is > 0 && gpu.RegistryVramGb is > 0)
            {
                double vramDiff = Math.Abs(gpu.HardwareVramGb.Value - gpu.RegistryVramGb.Value);
                bool vramConsistent = vramDiff <= 0.5;
                results.Add(new SpoofCheckResult
                {
                    CheckName = $"GPU VRAM Verification ({gpu.ReportedName})",
                    ClaimedValue = $"{gpu.RegistryVramGb:F2} GB (Registry/WMI)",
                    HardwareTruthValue = $"{gpu.HardwareVramGb:F2} GB (GPU Hardware)",
                    Status = vramConsistent ? HealthStatus.Healthy : HealthStatus.Warning,
                    Explanation = vramConsistent
                        ? "Registry/WMI VRAM matches direct GPU hardware memory size."
                        : "VRAM size reported by Registry/WMI differs from direct GPU hardware sensor."
                });
            }
        }

        return results;
    }

    public async Task<(double MemoryBandwidthGbPerSec, double DiskWriteMbPerSec)> RunQuickSanityBenchmarkAsync()
    {
        return await Task.Run(() =>
        {
            // 32 MB sequential memory write/read sanity check
            const int memBytes = 32 * 1024 * 1024;
            byte[] buffer = new byte[memBytes];
            var sw = Stopwatch.StartNew();
            Array.Fill(buffer, (byte)0x5A);
            long sum = 0;
            for (int i = 0; i < buffer.Length; i += 64)
            {
                sum += buffer[i];
            }
            sw.Stop();
            double memGbPerSec = sw.Elapsed.TotalSeconds > 0
                ? Math.Round((memBytes * 2.0 / (1024.0 * 1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds, 2)
                : 0;
            _ = sum;

            // 16 MB temp disk write sanity check
            double diskMbPerSec = 0;
            string tempFile = Path.Combine(Path.GetTempPath(), $"sysdiag_bench_{Guid.NewGuid():N}.tmp");
            try
            {
                byte[] diskBuf = new byte[16 * 1024 * 1024];
                Random.Shared.NextBytes(diskBuf);
                sw.Restart();
                File.WriteAllBytes(tempFile, diskBuf);
                sw.Stop();
                diskMbPerSec = sw.Elapsed.TotalSeconds > 0
                    ? Math.Round(16.0 / sw.Elapsed.TotalSeconds, 1)
                    : 0;
            }
            finally
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            }

            return (memGbPerSec, diskMbPerSec);
        });
    }

    private static bool IsGpuVendorConsistent(GpuInfo gpu)
    {
        if (gpu.PciVendorId == "Unknown") return true; // virtual/remote display adapter
        string name = gpu.ReportedName;
        return gpu.PciVendorId switch
        {
            "10DE" => name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || name.Contains("RTX", StringComparison.OrdinalIgnoreCase) || name.Contains("GTX", StringComparison.OrdinalIgnoreCase),
            "1002" => name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase),
            "8086" => name.Contains("Intel", StringComparison.OrdinalIgnoreCase) || name.Contains("UHD", StringComparison.OrdinalIgnoreCase) || name.Contains("Iris", StringComparison.OrdinalIgnoreCase) || name.Contains("Arc", StringComparison.OrdinalIgnoreCase),
            "1414" or "15AD" => true,
            _ => true
        };
    }

    private static string Normalize(string input) =>
        new string(input.Where(char.IsLetterOrDigit).ToArray());
}
