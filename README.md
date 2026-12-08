# SysDiagnostics

**Nothing to hide.** A plain-English, live system diagnostics and hardware verification tool for **Windows** and **Android**, built for both everyday users and technicians.

## Features

### Windows (`.NET 8` + `WPF-UI`)
- **Live Health Dashboard:** Color-coded (`Good` / `Moderate` / `Critical`) cards for CPU, RAM (+ ≥10% memory consumers), Storage S.M.A.R.T., Storage Space across all drives, GPU & VRAM usage, Battery Health, Hardware Verification, and Software Trust.
- **Anti-Spoof Verification:** Cross-checks Windows Registry/WMI names against raw `CPUID`, PCI Vendor/Device IDs, SMBIOS DIMM slots, and direct GPU driver names.
- **Software & Startup Audit:** Verifies Authenticode digital signatures on startup programs and identifies non-essential background apps (`Data/AppKnowledgeBase.json`) with a one-click **Stop** button.
- **Shareable HTML Report:** One-click export with optional personal info redaction.

### Android (`Kotlin` + `Jetpack Compose`)
- **Live Monitoring:** Real-time RAM, usable storage, battery health/temperature, and CPU frequency cards.
- **Anti-Spoof & Integrity:** Checks `release-keys` vs. `test-keys`/root indicators and queries direct OpenGL ES GPU renderer strings.
- **App Store vs. Sideload Audit:** Flags apps installed outside official app stores with one-tap access to App Settings.

## Releases
Download the prebuilt **Windows Installer (`SysDiagnostics-Setup-v1.0.0.exe`)** and **Android APK (`app-debug.apk`)** from the **Releases** page.
