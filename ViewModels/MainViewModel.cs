using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SysDiagnostics.Models;
using SysDiagnostics.Services;

namespace SysDiagnostics.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly HardwareService _hardwareService = new();
    private readonly SoftwareAuditService _softwareService = new();
    private readonly AntiSpoofService _antiSpoofService = new();

    private CancellationTokenSource? _liveCts;
    private List<InstalledAppInfo> _allApps = [];

    [ObservableProperty]
    private FullSystemReport _report = new();

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isBenchmarking;

    [ObservableProperty]
    private string _statusMessage = "Ready to scan.";

    [ObservableProperty]
    private string _benchmarkSummary = "Not run yet — click 'Run Quick Sanity Test' to verify real RAM & disk throughput.";

    [ObservableProperty]
    private string _appSearchQuery = string.Empty;

    [ObservableProperty]
    private bool _redactPersonalInfo = true;

    [ObservableProperty]
    private bool _isAdmin = HardwareService.IsAdministrator();

    public ObservableCollection<HealthSummaryCard> HealthCards { get; } = [];
    public ObservableCollection<SpoofCheckResult> SpoofChecks { get; } = [];
    public ObservableCollection<GpuInfo> Gpus { get; } = [];
    public ObservableCollection<MemoryModuleInfo> MemoryModules { get; } = [];
    public ObservableCollection<ProcessMemoryConsumer> TopMemoryConsumers { get; } = [];
    public ObservableCollection<StorageInfo> StorageDrives { get; } = [];
    public ObservableCollection<InstalledAppInfo> FilteredApps { get; } = [];
    public ObservableCollection<StartupItemInfo> StartupItems { get; } = [];

    partial void OnAppSearchQueryChanged(string value)
    {
        ApplyAppFilter();
    }

    public void Dispose()
    {
        _liveCts?.Cancel();
        _liveCts?.Dispose();
        _hardwareService.Dispose();
    }

    public async Task StartLiveMonitoringAsync()
    {
        await RunFullScanAsync();

        _liveCts?.Cancel();
        _liveCts?.Dispose();
        _liveCts = new CancellationTokenSource();
        var token = _liveCts.Token;

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            int tickCount = 0;

            while (await timer.WaitForNextTickAsync(token))
            {
                tickCount++;
                try
                {
                    var snapshot = Report;
                    var updated = _hardwareService.RefreshLiveMetrics(snapshot);

                    // Every 30s (15 ticks), refresh installed apps running status & startup items
                    if (tickCount % 15 == 0)
                    {
                        var apps = _softwareService.GetInstalledApps();
                        var startup = _softwareService.GetStartupItems();
                        updated = new FullSystemReport
                        {
                            GeneratedAt = updated.GeneratedAt,
                            OsInfo = updated.OsInfo,
                            Cpu = updated.Cpu,
                            Memory = updated.Memory,
                            Gpus = updated.Gpus,
                            StorageDrives = updated.StorageDrives,
                            Volumes = updated.Volumes,
                            Battery = updated.Battery,
                            InstalledApps = apps,
                            StartupItems = startup,
                            SpoofChecks = updated.SpoofChecks,
                            SensorDriverActive = updated.SensorDriverActive
                        };
                        updated.HealthCards.AddRange(HealthScorer.Score(updated));
                    }

                    bool refreshSoftwareCollections = tickCount % 15 == 0;
                    Application.Current?.Dispatcher.Invoke(() => ApplyLiveUpdate(updated, refreshSoftwareCollections));
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Keep live loop resilient
                }
            }
        }, token);
    }

    private void ApplyLiveUpdate(FullSystemReport updated, bool refreshSoftwareCollections)
    {
        Report = updated;

        HealthCards.Clear();
        foreach (var c in updated.HealthCards) HealthCards.Add(c);

        Gpus.Clear();
        foreach (var g in updated.Gpus) Gpus.Add(g);

        TopMemoryConsumers.Clear();
        foreach (var c in updated.Memory.TopConsumers) TopMemoryConsumers.Add(c);

        if (refreshSoftwareCollections)
        {
            _allApps = updated.InstalledApps;
            StartupItems.Clear();
            foreach (var item in updated.StartupItems) StartupItems.Add(item);
            ApplyAppFilter();
        }

        StatusMessage = $"Live Monitoring • Updated {updated.GeneratedAt:HH:mm:ss} • {updated.InstalledApps.Count} apps • {updated.StartupItems.Count} startup items";
    }

    public async Task RunFullScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        StatusMessage = "Scanning hardware, sensors, installed apps, and startup signatures...";

        try
        {
            var report = await Task.Run(() =>
            {
                var (os, cpu, mem, gpus, storage, volumes, battery, driverActive) = _hardwareService.CollectAll();
                var apps = _softwareService.GetInstalledApps();
                var startup = _softwareService.GetStartupItems();
                var spoof = _antiSpoofService.RunChecks(cpu, mem, gpus);

                var full = new FullSystemReport
                {
                    GeneratedAt = DateTimeOffset.Now,
                    OsInfo = os,
                    Cpu = cpu,
                    Memory = mem,
                    Gpus = gpus,
                    StorageDrives = storage,
                    Volumes = volumes,
                    Battery = battery,
                    InstalledApps = apps,
                    StartupItems = startup,
                    SpoofChecks = spoof,
                    SensorDriverActive = driverActive
                };
                full.HealthCards.AddRange(HealthScorer.Score(full));
                return full;
            });

            Report = report;
            IsAdmin = report.OsInfo.IsAdmin;
            _allApps = report.InstalledApps;

            HealthCards.Clear();
            foreach (var c in report.HealthCards) HealthCards.Add(c);

            SpoofChecks.Clear();
            foreach (var s in report.SpoofChecks) SpoofChecks.Add(s);

            Gpus.Clear();
            foreach (var g in report.Gpus) Gpus.Add(g);

            MemoryModules.Clear();
            foreach (var m in report.Memory.Modules) MemoryModules.Add(m);

            TopMemoryConsumers.Clear();
            foreach (var c in report.Memory.TopConsumers) TopMemoryConsumers.Add(c);

            StorageDrives.Clear();
            foreach (var d in report.StorageDrives) StorageDrives.Add(d);

            StartupItems.Clear();
            foreach (var item in report.StartupItems) StartupItems.Add(item);

            ApplyAppFilter();

            StatusMessage = $"Scan complete at {report.GeneratedAt:HH:mm:ss} • {report.InstalledApps.Count} apps • {report.StartupItems.Count} startup items";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Scan error: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task RunBenchmarkAsync()
    {
        if (IsBenchmarking) return;
        IsBenchmarking = true;
        BenchmarkSummary = "Running 32 MB RAM & 16 MB storage sanity test...";

        try
        {
            var (memGbSec, diskMbSec) = await _antiSpoofService.RunQuickSanityBenchmarkAsync();
            BenchmarkSummary = $"Memory Throughput: {memGbSec:F2} GB/s  •  Temp Disk Write: {diskMbSec:F1} MB/s";
        }
        catch (Exception ex)
        {
            BenchmarkSummary = $"Benchmark failed: {ex.Message}";
        }
        finally
        {
            IsBenchmarking = false;
        }
    }

    [RelayCommand]
    private void ExportReport()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export SysDiagnostics Report",
            Filter = "HTML Report (*.html)|*.html",
            FileName = $"SysDiagnostics_Report_{DateTime.Now:yyyyMMdd_HHmm}.html"
        };

        if (dialog.ShowDialog() == true)
        {
            ReportExporter.ExportHtml(Report, dialog.FileName, RedactPersonalInfo);
            StatusMessage = $"Report exported to {dialog.FileName}";
        }
    }

    [RelayCommand]
    private void StopApp(InstalledAppInfo? app)
    {
        if (app == null) return;
        var (_, message) = AppAdvisorBrain.StopApp(app);
        StatusMessage = message;
    }

    [RelayCommand]
    private void RelaunchAsAdmin()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return;

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            });
            Application.Current.Shutdown();
        }
        catch
        {
            StatusMessage = "Administrator elevation was cancelled.";
        }
    }

    private void ApplyAppFilter()
    {
        FilteredApps.Clear();
        string q = AppSearchQuery.Trim();
        var matches = string.IsNullOrEmpty(q)
            ? _allApps
            : _allApps.Where(a =>
                a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                a.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                a.Source.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var app in matches)
        {
            FilteredApps.Add(app);
        }
    }
}
