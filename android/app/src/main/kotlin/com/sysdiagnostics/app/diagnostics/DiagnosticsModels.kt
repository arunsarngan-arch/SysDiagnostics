package com.sysdiagnostics.app.diagnostics

enum class HealthStatus(val label: String) {
    GOOD("Good"),
    MODERATE("Moderate"),
    CRITICAL("Critical")
}

data class HealthCardData(
    val category: String,
    val headline: String,
    val detail: String,
    val status: HealthStatus
)

data class DeviceHardwareInfo(
    val manufacturer: String,
    val model: String,
    val brand: String,
    val hardware: String,
    val socModel: String,
    val supportedAbis: String,
    val cpuCores: Int,
    val cpuFreqSummary: String,
    val totalRamGb: Double,
    val availableRamGb: Double,
    val ramUsedPercent: Double,
    val storageTotalUsableGb: Double,
    val storageUsedGb: Double,
    val storageUsedPercent: Double,
    val gpuRenderer: String,
    val gpuVendor: String,
    val openGlVersion: String
)

data class BatteryDiagnostics(
    val levelPercent: Int,
    val statusLabel: String,
    val healthLabel: String,
    val temperatureC: Double,
    val voltageMv: Int,
    val technology: String,
    val cycleCount: Int?
)

data class OsSecurityDiagnostics(
    val androidVersion: String,
    val sdkInt: Int,
    val securityPatch: String,
    val buildTags: String,
    val hasTestKeysOrSu: Boolean
)

data class SpoofCheckItem(
    val checkName: String,
    val claimed: String,
    val hardwareTruth: String,
    val status: HealthStatus,
    val explanation: String
)

data class InstalledAppAuditItem(
    val appName: String,
    val packageName: String,
    val versionName: String,
    val installSourceLabel: String,
    val isSideloaded: Boolean,
    val isSystemApp: Boolean,
    val adviceLabel: String
)

data class FullAndroidReport(
    val hardware: DeviceHardwareInfo,
    val battery: BatteryDiagnostics,
    val osSecurity: OsSecurityDiagnostics,
    val spoofChecks: List<SpoofCheckItem>,
    val installedApps: List<InstalledAppAuditItem>,
    val healthCards: List<HealthCardData>
)
