package com.sysdiagnostics.app.ui.main

import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import com.sysdiagnostics.app.diagnostics.FullAndroidReport
import com.sysdiagnostics.app.diagnostics.HealthCardData
import com.sysdiagnostics.app.diagnostics.HealthStatus
import com.sysdiagnostics.app.diagnostics.InstalledAppAuditItem
import com.sysdiagnostics.app.diagnostics.SpoofCheckItem

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MainScreen(
    viewModel: MainScreenViewModel = viewModel()
) {
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    var selectedTab by remember { mutableIntStateOf(0) }
    val tabs = listOf("Overview", "Hardware", "Anti-Spoof", "Apps Audit")

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Column {
                        Text("SysDiagnostics", fontWeight = FontWeight.Bold, fontSize = 18.sp)
                        Text("System Truth & Health", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                },
                actions = {
                    Surface(
                        shape = RoundedCornerShape(12.dp),
                        color = Color(0xFF22C55E).copy(alpha = 0.15f),
                        border = BorderStroke(1.dp, Color(0xFF22C55E)),
                        modifier = Modifier.padding(end = 4.dp)
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Box(modifier = Modifier.size(7.dp).background(Color(0xFF22C55E), CircleShape))
                            Spacer(Modifier.width(5.dp))
                            Text("Live", fontSize = 11.sp, fontWeight = FontWeight.SemiBold, color = Color(0xFF22C55E))
                        }
                    }
                    TextButton(onClick = { viewModel.runSanityBenchmark() }, enabled = !state.isBenchmarking) {
                        Text(if (state.isBenchmarking) "Testing..." else "Sanity Test")
                    }
                }
            )
        }
    ) { padding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
        ) {
            PrimaryTabRow(selectedTabIndex = selectedTab) {
                tabs.forEachIndexed { index, title ->
                    Tab(
                        selected = selectedTab == index,
                        onClick = { selectedTab = index },
                        text = { Text(title, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                    )
                }
            }

            val report = state.report
            if (state.isScanning && report == null) {
                Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    CircularProgressIndicator()
                }
            } else if (report != null) {
                when (selectedTab) {
                    0 -> OverviewTab(report = report, benchmarkSummary = state.benchmarkSummary)
                    1 -> HardwareTab(report = report)
                    2 -> AntiSpoofTab(checks = report.spoofChecks)
                    3 -> AppsAuditTab(
                        apps = state.filteredApps,
                        searchQuery = state.searchQuery,
                        showSystemApps = state.showSystemApps,
                        onSearchChange = viewModel::updateSearchQuery,
                        onToggleSystem = viewModel::toggleShowSystemApps
                    )
                }
            }
        }
    }
}

@Composable
private fun OverviewTab(report: FullAndroidReport, benchmarkSummary: String) {
    LazyColumn(
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        items(report.healthCards) { card ->
            HealthCard(card)
        }
        item {
            Card(
                modifier = Modifier.fillMaxWidth(),
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.5f))
            ) {
                Column(modifier = Modifier.padding(16.dp)) {
                    Text("Quick RAM & Storage Sanity Test", fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                    Spacer(Modifier.height(4.dp))
                    Text(benchmarkSummary, fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

@Composable
private fun HealthCard(card: HealthCardData) {
    val accent = statusColor(card.status)
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(12.dp),
        border = BorderStroke(1.5.dp, accent),
        colors = CardDefaults.cardColors(containerColor = accent.copy(alpha = 0.12f))
    ) {
        Column(modifier = Modifier.padding(16.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(card.category, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                Surface(
                    shape = RoundedCornerShape(12.dp),
                    color = Color.Black.copy(alpha = 0.25f),
                    border = BorderStroke(1.dp, accent)
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Box(modifier = Modifier.size(7.dp).background(accent, CircleShape))
                        Spacer(Modifier.width(5.dp))
                        Text(card.status.label, fontSize = 11.sp, fontWeight = FontWeight.SemiBold, color = accent)
                    }
                }
            }
            Spacer(Modifier.height(6.dp))
            Text(card.headline, fontSize = 17.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(4.dp))
            Text(card.detail, fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun HardwareTab(report: FullAndroidReport) {
    val hw = report.hardware
    val bat = report.battery
    val os = report.osSecurity

    LazyColumn(
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        item {
            SpecSection("Device & Processor", listOf(
                "Manufacturer / Model" to "${hw.manufacturer} ${hw.model}",
                "SoC / Hardware" to "${hw.socModel} (${hw.hardware})",
                "CPU Cores & Freq" to "${hw.cpuCores} Cores • ${hw.cpuFreqSummary}",
                "Supported ABIs" to hw.supportedAbis
            ))
        }
        item {
            SpecSection("Memory & Storage", listOf(
                "Total / Available RAM" to "${hw.totalRamGb} GB (${hw.availableRamGb} GB free • ${hw.ramUsedPercent}% used)",
                "Usable Internal Storage" to "${hw.storageUsedGb} / ${hw.storageTotalUsableGb} GB (${hw.storageUsedPercent}% used)"
            ))
        }
        item {
            SpecSection("GPU (OpenGL ES)", listOf(
                "GPU Renderer" to hw.gpuRenderer,
                "GPU Vendor" to hw.gpuVendor,
                "OpenGL Version" to hw.openGlVersion
            ))
        }
        item {
            SpecSection("Battery", listOf(
                "Charge & Status" to "${bat.levelPercent}% • ${bat.statusLabel}",
                "Health" to bat.healthLabel,
                "Temperature / Voltage" to "${bat.temperatureC}°C • ${bat.voltageMv} mV",
                "Cycle Count" to (bat.cycleCount?.toString() ?: "Not exposed by OEM")
            ))
        }
        item {
            SpecSection("OS & Security", listOf(
                "Android Version" to "Android ${os.androidVersion} (API ${os.sdkInt})",
                "Security Patch" to os.securityPatch,
                "Build Tags" to os.buildTags
            ))
        }
    }
}

@Composable
private fun SpecSection(title: String, rows: List<Pair<String, String>>) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(16.dp)) {
            Text(title, fontWeight = FontWeight.Bold, fontSize = 15.sp)
            Spacer(Modifier.height(8.dp))
            rows.forEach { (label, value) ->
                Row(
                    modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp),
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Text(label, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(0.42f))
                    Text(value, fontSize = 13.sp, fontWeight = FontWeight.Medium, modifier = Modifier.weight(0.58f))
                }
            }
        }
    }
}

@Composable
private fun AntiSpoofTab(checks: List<SpoofCheckItem>) {
    LazyColumn(
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        items(checks) { item ->
            val accent = statusColor(item.status)
            Card(
                modifier = Modifier.fillMaxWidth(),
                border = BorderStroke(1.dp, accent),
                colors = CardDefaults.cardColors(containerColor = accent.copy(alpha = 0.10f))
            ) {
                Column(modifier = Modifier.padding(16.dp)) {
                    Text(item.checkName, fontWeight = FontWeight.Bold, fontSize = 14.sp)
                    Spacer(Modifier.height(6.dp))
                    Text("OS Claimed: ${item.claimed}", fontSize = 13.sp)
                    Text("Hardware Truth: ${item.hardwareTruth}", fontSize = 13.sp, color = accent, fontWeight = FontWeight.SemiBold)
                    Spacer(Modifier.height(4.dp))
                    Text(item.explanation, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

@Composable
private fun AppsAuditTab(
    apps: List<InstalledAppAuditItem>,
    searchQuery: String,
    showSystemApps: Boolean,
    onSearchChange: (String) -> Unit,
    onToggleSystem: (Boolean) -> Unit
) {
    val context = LocalContext.current

    Column(modifier = Modifier.fillMaxSize().padding(16.dp)) {
        OutlinedTextField(
            value = searchQuery,
            onValueChange = onSearchChange,
            label = { Text("Search installed apps or source...") },
            singleLine = true,
            modifier = Modifier.fillMaxWidth()
        )
        Row(
            modifier = Modifier.fillMaxWidth().padding(vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Text("${apps.size} app(s) shown", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Show System Apps", fontSize = 12.sp)
                Spacer(Modifier.width(8.dp))
                Switch(checked = showSystemApps, onCheckedChange = onToggleSystem)
            }
        }
        LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
            items(apps, key = { it.packageName }) { app ->
                val badgeColor = if (app.isSideloaded) Color(0xFFEAB308) else Color(0xFF22C55E)
                Card(modifier = Modifier.fillMaxWidth()) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Column(modifier = Modifier.weight(1f).padding(end = 8.dp)) {
                            Text(app.appName, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text("${app.packageName} • v${app.versionName}", fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Spacer(Modifier.height(4.dp))
                            Text(
                                "${app.installSourceLabel} • ${app.adviceLabel}",
                                fontSize = 11.sp,
                                fontWeight = FontWeight.SemiBold,
                                color = badgeColor
                            )
                        }
                        if (!app.isSystemApp) {
                            OutlinedButton(
                                onClick = {
                                    val intent = Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS).apply {
                                        data = Uri.fromParts("package", app.packageName, null)
                                    }
                                    context.startActivity(intent)
                                },
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
                            ) {
                                Text("Manage", fontSize = 12.sp)
                            }
                        }
                    }
                }
            }
        }
    }
}

private fun statusColor(status: HealthStatus): Color = when (status) {
    HealthStatus.GOOD -> Color(0xFF22C55E)
    HealthStatus.MODERATE -> Color(0xFFEAB308)
    HealthStatus.CRITICAL -> Color(0xFFEF4444)
}
