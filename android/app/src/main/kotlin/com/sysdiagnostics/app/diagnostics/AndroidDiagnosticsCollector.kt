package com.sysdiagnostics.app.diagnostics

import android.app.ActivityManager
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import android.opengl.EGL14
import android.opengl.EGLConfig
import android.opengl.GLES20
import android.os.BatteryManager
import android.os.Build
import android.os.Environment
import android.os.StatFs
import java.io.File
import kotlin.math.roundToInt
import kotlin.random.Random

class AndroidDiagnosticsCollector(private val context: Context) {

    fun collectAll(): FullAndroidReport {
        val hardware = collectHardware()
        val battery = collectBattery()
        val osSecurity = collectOsSecurity()
        val apps = collectInstalledApps()
        val spoofChecks = runAntiSpoofChecks(hardware, osSecurity)
        val healthCards = buildHealthCards(hardware, battery, osSecurity, apps, spoofChecks)

        return FullAndroidReport(
            hardware = hardware,
            battery = battery,
            osSecurity = osSecurity,
            spoofChecks = spoofChecks,
            installedApps = apps,
            healthCards = healthCards
        )
    }

    fun refreshLive(current: FullAndroidReport): FullAndroidReport {
        val am = context.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
        val memInfo = ActivityManager.MemoryInfo()
        am.getMemoryInfo(memInfo)

        val totalRamGb = round2(memInfo.totalMem / (1024.0 * 1024.0 * 1024.0))
        val availRamGb = round2(memInfo.availMem / (1024.0 * 1024.0 * 1024.0))
        val ramUsedPct = if (memInfo.totalMem > 0) {
            round1(((memInfo.totalMem - memInfo.availMem).toDouble() / memInfo.totalMem) * 100.0)
        } else 0.0

        val stat = StatFs(Environment.getDataDirectory().path)
        val totalBytes = stat.totalBytes
        val availBytes = stat.availableBytes
        val totalStorageGb = round1(totalBytes / (1024.0 * 1024.0 * 1024.0))
        val usedStorageGb = round1((totalBytes - availBytes) / (1024.0 * 1024.0 * 1024.0))
        val storageUsedPct = if (totalBytes > 0) {
            round1(((totalBytes - availBytes).toDouble() / totalBytes) * 100.0)
        } else 0.0

        val updatedHardware = current.hardware.copy(
            cpuFreqSummary = readCpuFreqSummary(current.hardware.cpuCores),
            totalRamGb = totalRamGb,
            availableRamGb = availRamGb,
            ramUsedPercent = ramUsedPct,
            storageTotalUsableGb = totalStorageGb,
            storageUsedGb = usedStorageGb,
            storageUsedPercent = storageUsedPct
        )
        val updatedBattery = collectBattery()
        val updatedCards = buildHealthCards(updatedHardware, updatedBattery, current.osSecurity, current.installedApps, current.spoofChecks)

        return current.copy(
            hardware = updatedHardware,
            battery = updatedBattery,
            healthCards = updatedCards
        )
    }

    private fun collectHardware(): DeviceHardwareInfo {
        val am = context.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
        val memInfo = ActivityManager.MemoryInfo()
        am.getMemoryInfo(memInfo)

        val totalRamGb = round2(memInfo.totalMem / (1024.0 * 1024.0 * 1024.0))
        val availRamGb = round2(memInfo.availMem / (1024.0 * 1024.0 * 1024.0))
        val ramUsedPct = if (memInfo.totalMem > 0) {
            round1(((memInfo.totalMem - memInfo.availMem).toDouble() / memInfo.totalMem) * 100.0)
        } else 0.0

        val stat = StatFs(Environment.getDataDirectory().path)
        val totalBytes = stat.totalBytes
        val availBytes = stat.availableBytes
        val totalStorageGb = round1(totalBytes / (1024.0 * 1024.0 * 1024.0))
        val usedStorageGb = round1((totalBytes - availBytes) / (1024.0 * 1024.0 * 1024.0))
        val storageUsedPct = if (totalBytes > 0) {
            round1(((totalBytes - availBytes).toDouble() / totalBytes) * 100.0)
        } else 0.0

        val cpuCores = Runtime.getRuntime().availableProcessors()
        val cpuFreqSummary = readCpuFreqSummary(cpuCores)
        val socModel = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            Build.SOC_MODEL.ifBlank { Build.HARDWARE }
        } else {
            Build.HARDWARE
        }

        val (gpuRenderer, gpuVendor, openGlVer) = queryOpenGlInfo()

        return DeviceHardwareInfo(
            manufacturer = Build.MANUFACTURER,
            model = Build.MODEL,
            brand = Build.BRAND,
            hardware = Build.HARDWARE,
            socModel = socModel,
            supportedAbis = Build.SUPPORTED_ABIS.joinToString(", "),
            cpuCores = cpuCores,
            cpuFreqSummary = cpuFreqSummary,
            totalRamGb = totalRamGb,
            availableRamGb = availRamGb,
            ramUsedPercent = ramUsedPct,
            storageTotalUsableGb = totalStorageGb,
            storageUsedGb = usedStorageGb,
            storageUsedPercent = storageUsedPct,
            gpuRenderer = gpuRenderer,
            gpuVendor = gpuVendor,
            openGlVersion = openGlVer
        )
    }

    private fun readCpuFreqSummary(cores: Int): String {
        val maxFreqsMhz = mutableListOf<Int>()
        for (i in 0 until cores) {
            try {
                val file = File("/sys/devices/system/cpu/cpu$i/cpufreq/cpuinfo_max_freq")
                if (file.exists() && file.canRead()) {
                    val khz = file.readText().trim().toIntOrNull()
                    if (khz != null && khz > 0) {
                        maxFreqsMhz.add(khz / 1000)
                    }
                }
            } catch (_: Exception) {
            }
        }
        return if (maxFreqsMhz.isNotEmpty()) {
            "Max ${maxFreqsMhz.max()} MHz"
        } else {
            "$cores Logical Cores"
        }
    }

    private fun queryOpenGlInfo(): Triple<String, String, String> {
        return try {
            val display = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY)
            val version = IntArray(2)
            EGL14.eglInitialize(display, version, 0, version, 1)

            val configAttr = intArrayOf(
                EGL14.EGL_RENDERABLE_TYPE, EGL14.EGL_OPENGL_ES2_BIT,
                EGL14.EGL_SURFACE_TYPE, EGL14.EGL_PBUFFER_BIT,
                EGL14.EGL_NONE
            )
            val configs = arrayOfNulls<EGLConfig>(1)
            val numConfig = IntArray(1)
            EGL14.eglChooseConfig(display, configAttr, 0, configs, 0, 1, numConfig, 0)

            val surfaceAttr = intArrayOf(EGL14.EGL_WIDTH, 1, EGL14.EGL_HEIGHT, 1, EGL14.EGL_NONE)
            val surface = EGL14.eglCreatePbufferSurface(display, configs[0], surfaceAttr, 0)
            val ctxAttr = intArrayOf(EGL14.EGL_CONTEXT_CLIENT_VERSION, 2, EGL14.EGL_NONE)
            val eglCtx = EGL14.eglCreateContext(display, configs[0], EGL14.EGL_NO_CONTEXT, ctxAttr, 0)
            EGL14.eglMakeCurrent(display, surface, surface, eglCtx)

            val renderer = GLES20.glGetString(GLES20.GL_RENDERER) ?: "Unknown"
            val vendor = GLES20.glGetString(GLES20.GL_VENDOR) ?: "Unknown"
            val glVer = GLES20.glGetString(GLES20.GL_VERSION) ?: "Unknown"

            EGL14.eglMakeCurrent(display, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT)
            EGL14.eglDestroySurface(display, surface)
            EGL14.eglDestroyContext(display, eglCtx)
            EGL14.eglTerminate(display)

            Triple(renderer, vendor, glVer)
        } catch (_: Exception) {
            Triple("Unavailable", "Unavailable", "Unavailable")
        }
    }

    private fun collectBattery(): BatteryDiagnostics {
        val intent = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val level = intent?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = intent?.getIntExtra(BatteryManager.EXTRA_SCALE, 100) ?: 100
        val pct = if (level >= 0 && scale > 0) ((level * 100f) / scale).roundToInt() else 0

        val statusInt = intent?.getIntExtra(BatteryManager.EXTRA_STATUS, -1) ?: -1
        val statusLabel = when (statusInt) {
            BatteryManager.BATTERY_STATUS_CHARGING -> "Charging"
            BatteryManager.BATTERY_STATUS_FULL -> "Fully Charged"
            BatteryManager.BATTERY_STATUS_DISCHARGING -> "Discharging"
            BatteryManager.BATTERY_STATUS_NOT_CHARGING -> "Not Charging"
            else -> "Unknown"
        }

        val healthInt = intent?.getIntExtra(BatteryManager.EXTRA_HEALTH, -1) ?: -1
        val healthLabel = when (healthInt) {
            BatteryManager.BATTERY_HEALTH_GOOD -> "Good"
            BatteryManager.BATTERY_HEALTH_OVERHEAT -> "Overheating"
            BatteryManager.BATTERY_HEALTH_DEAD -> "Dead / Replace"
            BatteryManager.BATTERY_HEALTH_OVER_VOLTAGE -> "Over Voltage"
            BatteryManager.BATTERY_HEALTH_COLD -> "Cold"
            else -> "Unknown"
        }

        val tempTenths = intent?.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) ?: 0
        val tempC = round1(tempTenths / 10.0)
        val voltageMv = intent?.getIntExtra(BatteryManager.EXTRA_VOLTAGE, 0) ?: 0
        val tech = intent?.getStringExtra(BatteryManager.EXTRA_TECHNOLOGY) ?: "Li-ion"

        val cycleCount = if (Build.VERSION.SDK_INT >= 34) {
            val cycles = intent?.getIntExtra("android.os.extra.CYCLE_COUNT", -1) ?: -1
            if (cycles >= 0) cycles else null
        } else null

        return BatteryDiagnostics(
            levelPercent = pct,
            statusLabel = statusLabel,
            healthLabel = healthLabel,
            temperatureC = tempC,
            voltageMv = voltageMv,
            technology = tech,
            cycleCount = cycleCount
        )
    }

    private fun collectOsSecurity(): OsSecurityDiagnostics {
        val buildTags = Build.TAGS ?: "unknown"
        val suPaths = listOf(
            "/system/bin/su",
            "/system/xbin/su",
            "/sbin/su",
            "/system/app/Superuser.apk"
        )
        val hasSu = suPaths.any { File(it).exists() }
        val testKeys = buildTags.contains("test-keys", ignoreCase = true)

        return OsSecurityDiagnostics(
            androidVersion = Build.VERSION.RELEASE,
            sdkInt = Build.VERSION.SDK_INT,
            securityPatch = Build.VERSION.SECURITY_PATCH,
            buildTags = buildTags,
            hasTestKeysOrSu = hasSu || testKeys
        )
    }

    private fun collectInstalledApps(): List<InstalledAppAuditItem> {
        val pm = context.packageManager
        val installed = pm.getInstalledApplications(PackageManager.GET_META_DATA)
        val items = mutableListOf<InstalledAppAuditItem>()

        for (appInfo in installed) {
            val isSystem = (appInfo.flags and ApplicationInfo.FLAG_SYSTEM) != 0
            val appName = pm.getApplicationLabel(appInfo).toString().ifBlank { appInfo.packageName }
            val versionName = try {
                pm.getPackageInfo(appInfo.packageName, 0).versionName ?: "—"
            } catch (_: Exception) {
                "—"
            }

            val installerPkg = try {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                    pm.getInstallSourceInfo(appInfo.packageName).installingPackageName
                } else {
                    @Suppress("DEPRECATION")
                    pm.getInstallerPackageName(appInfo.packageName)
                }
            } catch (_: Exception) {
                null
            }

            val (sourceLabel, isSideloaded, advice) = classifyApp(isSystem, installerPkg, appInfo.packageName)

            items.add(
                InstalledAppAuditItem(
                    appName = appName,
                    packageName = appInfo.packageName,
                    versionName = versionName,
                    installSourceLabel = sourceLabel,
                    isSideloaded = isSideloaded,
                    isSystemApp = isSystem,
                    adviceLabel = advice
                )
            )
        }

        // Show sideloaded user apps first, then regular user apps, then system apps
        return items.sortedWith(
            compareByDescending<InstalledAppAuditItem> { it.isSideloaded }
                .thenBy { it.isSystemApp }
                .thenBy(String.CASE_INSENSITIVE_ORDER) { it.appName }
        )
    }

    private fun classifyApp(
        isSystem: Boolean,
        installerPkg: String?,
        packageName: String
    ): Triple<String, Boolean, String> {
        if (packageName == context.packageName) {
            return Triple("This App", false, "Essential — SysDiagnostics")
        }
        if (isSystem) {
            return Triple("System / Pre-installed", false, "System App — Keep")
        }
        return when (installerPkg) {
            "com.android.vending" -> Triple("Google Play Store", false, "Verified Store App")
            "com.sec.android.app.samsungapps" -> Triple("Samsung Galaxy Store", false, "OEM Store App")
            "com.amazon.venezia" -> Triple("Amazon Appstore", false, "Store App")
            null, "com.google.android.packageinstaller", "com.android.packageinstaller" ->
                Triple("Sideloaded (Outside Store)", true, "Not from Store — Review")
            else -> Triple("Installer: $installerPkg", true, "Third-party Installer — Review")
        }
    }

    private fun runAntiSpoofChecks(hw: DeviceHardwareInfo, os: OsSecurityDiagnostics): List<SpoofCheckItem> {
        val checks = mutableListOf<SpoofCheckItem>()

        // 1. OS Build Integrity
        checks.add(
            SpoofCheckItem(
                checkName = "OS Build Signature (release-keys vs test-keys)",
                claimed = "${hw.manufacturer} ${hw.model}",
                hardwareTruth = "Tags: ${os.buildTags}",
                status = if (os.hasTestKeysOrSu) HealthStatus.CRITICAL else HealthStatus.GOOD,
                explanation = if (os.hasTestKeysOrSu) {
                    "Device shows test-keys or su binary — custom ROM, root, or modified system detected."
                } else {
                    "Official release-keys build with no standard su root binaries detected."
                }
            )
        )

        // 2. GPU Renderer vs SoC / Hardware
        val gpuAvailable = hw.gpuRenderer != "Unavailable"
        checks.add(
            SpoofCheckItem(
                checkName = "GPU Hardware Renderer (OpenGL ES)",
                claimed = "SoC: ${hw.socModel}",
                hardwareTruth = "${hw.gpuVendor} • ${hw.gpuRenderer}",
                status = if (gpuAvailable) HealthStatus.GOOD else HealthStatus.MODERATE,
                explanation = "Direct OpenGL ES driver string from GPU hardware (harder to fake than build.prop)."
            )
        )

        // 3. CPU Architecture & ABI
        val is64Bit = hw.supportedAbis.contains("64")
        checks.add(
            SpoofCheckItem(
                checkName = "CPU Architecture & Core Count",
                claimed = "${hw.cpuCores} Cores (${hw.cpuFreqSummary})",
                hardwareTruth = "ABIs: ${hw.supportedAbis}",
                status = if (is64Bit) HealthStatus.GOOD else HealthStatus.MODERATE,
                explanation = if (is64Bit) {
                    "64-bit ARM/x86 architecture verified."
                } else {
                    "32-bit only ABI reported — unusual on modern Android devices."
                }
            )
        )

        return checks
    }

    private fun buildHealthCards(
        hw: DeviceHardwareInfo,
        bat: BatteryDiagnostics,
        os: OsSecurityDiagnostics,
        apps: List<InstalledAppAuditItem>,
        spoof: List<SpoofCheckItem>
    ): List<HealthCardData> {
        val cards = mutableListOf<HealthCardData>()

        // 1. Processor / Device
        cards.add(
            HealthCardData(
                category = "Processor & SoC",
                headline = "${hw.cpuCores} Cores • ${hw.socModel}",
                detail = "${hw.manufacturer} ${hw.model} • ${hw.cpuFreqSummary}",
                status = HealthStatus.GOOD
            )
        )

        // 2. Memory (RAM)
        val ramStatus = when {
            hw.ramUsedPercent > 90 -> HealthStatus.CRITICAL
            hw.ramUsedPercent > 75 -> HealthStatus.MODERATE
            else -> HealthStatus.GOOD
        }
        cards.add(
            HealthCardData(
                category = "Memory (RAM)",
                headline = "${hw.totalRamGb} GB (${hw.ramUsedPercent.roundToInt()}% used)",
                detail = "${hw.availableRamGb} GB currently available for apps.",
                status = ramStatus
            )
        )

        // 3. Storage Space
        val storageStatus = when {
            hw.storageUsedPercent > 90 -> HealthStatus.CRITICAL
            hw.storageUsedPercent > 80 -> HealthStatus.MODERATE
            else -> HealthStatus.GOOD
        }
        cards.add(
            HealthCardData(
                category = "Storage Space",
                headline = "${hw.storageUsedGb} / ${hw.storageTotalUsableGb} GB (${hw.storageUsedPercent.roundToInt()}% used)",
                detail = "Usable internal storage reported by OS filesystem.",
                status = storageStatus
            )
        )

        // 4. Battery
        val batStatus = when {
            bat.healthLabel != "Good" && bat.healthLabel != "Unknown" -> HealthStatus.CRITICAL
            bat.temperatureC > 42.0 || bat.levelPercent < 15 -> HealthStatus.MODERATE
            else -> HealthStatus.GOOD
        }
        val cycleText = bat.cycleCount?.let { " • $it cycles" } ?: ""
        cards.add(
            HealthCardData(
                category = "Battery",
                headline = "${bat.levelPercent}% • ${bat.healthLabel}",
                detail = "${bat.statusLabel} • ${bat.temperatureC}°C • ${bat.voltageMv} mV$cycleText",
                status = batStatus
            )
        )

        // 5. Anti-Spoof & Integrity
        val anySpoofCrit = spoof.any { it.status == HealthStatus.CRITICAL }
        cards.add(
            HealthCardData(
                category = "Device Integrity",
                headline = if (anySpoofCrit) "Tamper / Root Flag" else "Verified Official",
                detail = "Android ${os.androidVersion} (Patch ${os.securityPatch})",
                status = if (anySpoofCrit) HealthStatus.CRITICAL else HealthStatus.GOOD
            )
        )

        // 6. Sideloaded Apps Audit
        val sideloadedCount = apps.count { it.isSideloaded }
        val userAppsCount = apps.count { !it.isSystemApp }
        cards.add(
            HealthCardData(
                category = "App Store Audit",
                headline = "$userAppsCount User Apps • $sideloadedCount Sideloaded",
                detail = if (sideloadedCount == 0) {
                    "All user apps were installed via official app stores."
                } else {
                    "$sideloadedCount app(s) installed outside official stores. Review in Apps Audit."
                },
                status = if (sideloadedCount > 0) HealthStatus.MODERATE else HealthStatus.GOOD
            )
        )

        return cards
    }

    fun runQuickSanityBenchmark(): Pair<Double, Double> {
        val memBytes = 16 * 1024 * 1024
        val buf = ByteArray(memBytes)
        val t0 = System.nanoTime()
        buf.fill(0x5A)
        var sum = 0L
        var i = 0
        while (i < buf.size) {
            sum += buf[i]
            i += 64
        }
        val memSec = (System.nanoTime() - t0) / 1_000_000_000.0
        val memGbSec = if (memSec > 0) round2((memBytes * 2.0 / (1024.0 * 1024.0 * 1024.0)) / memSec) else 0.0

        val diskFile = File(context.cacheDir, "sysdiag_bench.tmp")
        var diskMbSec = 0.0
        try {
            val diskBuf = ByteArray(8 * 1024 * 1024)
            Random.nextBytes(diskBuf)
            val d0 = System.nanoTime()
            diskFile.writeBytes(diskBuf)
            val dSec = (System.nanoTime() - d0) / 1_000_000_000.0
            diskMbSec = if (dSec > 0) round1(8.0 / dSec) else 0.0
        } finally {
            diskFile.delete()
        }
        return memGbSec to diskMbSec
    }

    private fun round1(v: Double): Double = (v * 10.0).roundToInt() / 10.0
    private fun round2(v: Double): Double = (v * 100.0).roundToInt() / 100.0
}
