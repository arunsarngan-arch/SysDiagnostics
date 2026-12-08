package com.sysdiagnostics.app.ui.main

import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.sysdiagnostics.app.diagnostics.AndroidDiagnosticsCollector
import com.sysdiagnostics.app.diagnostics.FullAndroidReport
import com.sysdiagnostics.app.diagnostics.InstalledAppAuditItem
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

data class DiagnosticsUiState(
    val isScanning: Boolean = true,
    val isBenchmarking: Boolean = false,
    val report: FullAndroidReport? = null,
    val searchQuery: String = "",
    val showSystemApps: Boolean = false,
    val benchmarkSummary: String = "Not run yet — tap 'Sanity Test' to verify real RAM & storage speed.",
    val filteredApps: List<InstalledAppAuditItem> = emptyList()
)

class MainScreenViewModel(application: Application) : AndroidViewModel(application) {

    private val collector = AndroidDiagnosticsCollector(application.applicationContext)
    private val _uiState = MutableStateFlow(DiagnosticsUiState())
    val uiState: StateFlow<DiagnosticsUiState> = _uiState.asStateFlow()

    init {
        startLiveMonitoring()
    }

    private fun startLiveMonitoring() {
        viewModelScope.launch(Dispatchers.IO) {
            var current = collector.collectAll()
            _uiState.update { state ->
                state.copy(
                    isScanning = false,
                    report = current,
                    filteredApps = filterApps(current.installedApps, state.searchQuery, state.showSystemApps)
                )
            }

            var tick = 0
            while (isActive) {
                delay(2000L)
                tick++
                current = if (tick % 15 == 0) {
                    collector.collectAll()
                } else {
                    collector.refreshLive(current)
                }
                _uiState.update { state ->
                    state.copy(
                        report = current,
                        filteredApps = if (tick % 15 == 0) {
                            filterApps(current.installedApps, state.searchQuery, state.showSystemApps)
                        } else {
                            state.filteredApps
                        }
                    )
                }
            }
        }
    }

    fun runSanityBenchmark() {
        if (_uiState.value.isBenchmarking) return
        _uiState.update { it.copy(isBenchmarking = true, benchmarkSummary = "Running 16 MB RAM & 8 MB storage test...") }
        viewModelScope.launch(Dispatchers.IO) {
            val (memGbSec, diskMbSec) = collector.runQuickSanityBenchmark()
            _uiState.update {
                it.copy(
                    isBenchmarking = false,
                    benchmarkSummary = "Memory Speed: $memGbSec GB/s  •  Storage Write: $diskMbSec MB/s"
                )
            }
        }
    }

    fun updateSearchQuery(query: String) {
        _uiState.update { state ->
            val all = state.report?.installedApps.orEmpty()
            state.copy(
                searchQuery = query,
                filteredApps = filterApps(all, query, state.showSystemApps)
            )
        }
    }

    fun toggleShowSystemApps(show: Boolean) {
        _uiState.update { state ->
            val all = state.report?.installedApps.orEmpty()
            state.copy(
                showSystemApps = show,
                filteredApps = filterApps(all, state.searchQuery, show)
            )
        }
    }

    private fun filterApps(
        apps: List<InstalledAppAuditItem>,
        query: String,
        showSystem: Boolean
    ): List<InstalledAppAuditItem> {
        val q = query.trim()
        return apps.filter { app ->
            (showSystem || !app.isSystemApp) &&
                (q.isEmpty() ||
                    app.appName.contains(q, ignoreCase = true) ||
                    app.packageName.contains(q, ignoreCase = true) ||
                    app.installSourceLabel.contains(q, ignoreCase = true))
        }
    }
}
