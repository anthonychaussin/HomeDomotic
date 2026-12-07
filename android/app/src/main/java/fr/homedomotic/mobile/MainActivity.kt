package fr.homedomotic.mobile

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import kotlinx.coroutines.delay
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.Notice
import fr.homedomotic.mobile.ui.activity.ActivityScreen
import fr.homedomotic.mobile.ui.backup.BackupScreen
import fr.homedomotic.mobile.ui.device.DeviceDetailScreen
import fr.homedomotic.mobile.ui.device.DeviceQuickSheet
import fr.homedomotic.mobile.ui.health.HealthScreen
import fr.homedomotic.mobile.ui.home.HomeScreen
import fr.homedomotic.mobile.ui.login.LoginScreen
import fr.homedomotic.mobile.ui.energy.EnergyScreen
import fr.homedomotic.mobile.ui.metrics.MetricsScreen
import fr.homedomotic.mobile.ui.more.MoreScreen
import fr.homedomotic.mobile.ui.plan.PlanScreen
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.HomeTheme
import fr.homedomotic.mobile.ui.theme.Ink
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.Surface

class MainActivity : ComponentActivity() {
    private lateinit var controller: MobileController
    private var resumedOnce = false
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (android.os.Build.VERSION.SDK_INT >= 33) {
            requestPermissions(arrayOf(android.Manifest.permission.POST_NOTIFICATIONS), 0)
        }
        SharedLabels.ensureLoaded(this)
        controller = MobileController(this)
        setContent { HomeApp(controller, { startActivity(Intent(this, AdvancedActivity::class.java)) }) }
        forwardAuthLink(intent)
    }
    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); forwardAuthLink(intent) }
    override fun onResume() { super.onResume(); if (resumedOnce) controller.refresh() else resumedOnce = true }
    private fun forwardAuthLink(intent: Intent?) {
        if (intent?.data?.scheme == "fr.homedomotic.mobile" && intent.data?.host == "auth")
            startActivity(Intent(this, AdvancedActivity::class.java).setData(intent.data))
    }
    override fun onDestroy() { controller.close(); super.onDestroy() }
}

@Composable
private fun HomeApp(controller: MobileController, advanced: () -> Unit) {
    val state = controller.state
    var tab by remember { mutableIntStateOf(0) }
    var selectedDevice by remember { mutableStateOf<String?>(null) }
    var morePage by remember { mutableStateOf<String?>(null) }
    var quickProfile by remember { mutableStateOf<DeviceProfile?>(null) }

    // Polling léger en local : sans ça les lumières restent figées jusqu’à un pull manuel.
    LaunchedEffect(state.source, state.home?.id) {
        if (state.source != "Pi local" || state.home == null) return@LaunchedEffect
        while (true) {
            delay(5_000)
            controller.refreshQuiet()
        }
    }

    fun openMore(page: String) {
        selectedDevice = null
        quickProfile = null
        morePage = page
        tab = 3
    }

    HomeTheme {
        Scaffold(
            modifier = Modifier.statusBarsPadding().navigationBarsPadding(),
            containerColor = Ink,
            topBar = {
                Column {
                    Row(
                        Modifier.fillMaxWidth().padding(start = 20.dp, end = 12.dp, top = 16.dp, bottom = 6.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column(Modifier.weight(1f)) {
                            Text(
                                state.home?.name ?: "HomeDomotic",
                                fontSize = 23.sp,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                            Text(state.source, color = if (state.source == "Hors ligne") Danger else Mint, fontSize = 13.sp)
                        }
                        if (state.home != null) {
                            IconButton(
                                onClick = { controller.refresh() },
                                modifier = Modifier.semantics { contentDescription = "Actualiser" }
                            ) { Text("↻", color = Gold, fontSize = 24.sp) }
                        }
                    }
                    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth(), color = Gold)
                }
            },
            bottomBar = {
                if (state.home != null) NavigationBar(containerColor = Surface) {
                    listOf("Accueil", "Maison", "Scénarios", "Plus").forEachIndexed { index, label ->
                        NavigationBarItem(
                            selected = tab == index && selectedDevice == null,
                            onClick = {
                                tab = index
                                selectedDevice = null
                                quickProfile = null
                                if (index != 3) morePage = null
                            },
                            icon = { Text(listOf("⌂", "▦", "◇", "⋯")[index], fontSize = 20.sp) },
                            label = { Text(label, maxLines = 1) }
                        )
                    }
                }
            }
        ) { padding ->
            Column(
                Modifier
                    .fillMaxSize()
                    .padding(padding)
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 18.dp, vertical = 12.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp)
            ) {
                state.message?.let { Notice(it) }
                when {
                    state.home == null -> LoginScreen(controller)
                    selectedDevice != null -> {
                        val device = state.devices.firstOrNull { it.id == selectedDevice }
                        if (device == null) selectedDevice = null
                        else {
                            val assignment = state.config.firstOrNull {
                                it.kind == "assignment" && !it.deleted &&
                                    it.data.optString("deviceId") == device.id
                            }?.data
                            DeviceDetailScreen(
                                state = state,
                                profile = DeviceProfile.resolve(device, assignment?.optString("role"), assignment?.optString("coverPositionScale") == "closure"),
                                currentRole = assignment?.optString("role")?.ifBlank { null } ?: "other",
                                isFavorite = device.id in state.favorites,
                                onBack = { selectedDevice = null },
                                onSend = { property, value -> controller.send(device, property, value) },
                                onFavorite = { controller.toggleFavorite(device.id) },
                                onRoleChange = { controller.setDeviceRole(device.id, it) },
                                onRename = { controller.rename(device, it) },
                                onRemove = {
                                    controller.removeDevice(device) { selectedDevice = null }
                                },
                                onMetrics = { openMore("metrics") },
                                onSaveSchedule = { id, data -> controller.saveDeviceSchedule(id, data) },
                                controller = controller,
                            )
                        }
                    }
                    morePage != null && tab == 3 -> {
                        TextButton(onClick = { morePage = null }) { Text("‹ Plus") }
                        when (morePage) {
                            "activity" -> ActivityScreen(state, controller)
                            "health" -> HealthScreen(state, controller)
                            "backup" -> BackupScreen(state, controller)
                            "energy" -> EnergyScreen(state, controller) { id ->
                                morePage = null
                                selectedDevice = id
                                tab = 0
                            }
                            "equipments" -> fr.homedomotic.mobile.ui.equipments.EquipmentsScreen(
                                state, controller, onOpen = { selectedDevice = it; morePage = null; tab = 0 }
                            )
                            else -> MetricsScreen(state, controller)
                        }
                    }
                    tab == 0 -> HomeScreen(
                        state = state,
                        controller = controller,
                        needsAuth = state.source == "Hors ligne" && !controller.hasRemoteSession(),
                        onReconnect = { tab = 3; morePage = null },
                        onPlan = { tab = 1 },
                        onMetrics = { openMore("metrics") },
                        onIcon = { profile ->
                            when (profile) {
                                is DeviceProfile.Light -> if (profile.canPower) {
                                    controller.send(profile.device, "state", if (profile.powerOn == true) "OFF" else "ON")
                                } else quickProfile = profile
                                is DeviceProfile.Switch ->
                                    controller.send(profile.device, "state", if (profile.powerOn == true) "OFF" else "ON")
                                is DeviceProfile.Cover -> if (profile.canState) {
                                    val values = profile.stateValues
                                    val moving = fr.homedomotic.mobile.device.CoverMotion.current(profile.device.id)
                                    if (moving != null && (values.isEmpty() || "STOP" in values)) {
                                        controller.send(profile.device, "state", "STOP")
                                    } else {
                                        val openOk = values.isEmpty() || "OPEN" in values
                                        val closeOk = values.isEmpty() || "CLOSE" in values
                                        if (openOk && closeOk) {
                                            // position = % ouverture : ≤10 ≈ fermé
                                            val closed = profile.state == "CLOSE" || (profile.position != null && profile.position <= 10)
                                            controller.send(profile.device, "state", if (closed) "OPEN" else "CLOSE")
                                        } else quickProfile = profile
                                    }
                                } else quickProfile = profile
                                else -> quickProfile = profile
                            }
                        },
                        onOpen = { selectedDevice = it },
                        onRunScenario = { controller.runScenario(it) }
                    )
                    tab == 1 -> PlanScreen(state, controller)
                    tab == 2 -> ScenarioScreen(state, controller, advanced)
                    else -> MoreScreen(
                        state = state,
                        controller = controller,
                        advanced = advanced,
                        onMetrics = { openMore("metrics") },
                        onEnergy = { openMore("energy") },
                        onActivity = { openMore("activity") },
                        onHealth = { openMore("health") },
                        onBackup = { openMore("backup") },
                        onEquipments = { openMore("equipments") }
                    )
                }
                Spacer(Modifier.height(12.dp))
            }
        }
        quickProfile?.let { selected ->
            val device = state.devices.firstOrNull { it.id == selected.device.id } ?: return@let
            val assignment = state.config.firstOrNull {
                it.kind == "assignment" && !it.deleted && it.data.optString("deviceId") == device.id
            }?.data
            val profile = DeviceProfile.resolve(device, assignment?.optString("role"), assignment?.optString("coverPositionScale") == "closure")
            DeviceQuickSheet(
                profile = profile,
                enabled = state.source != "Hors ligne" && profile.device.availability != "offline",
                onSend = { property, value -> controller.send(profile.device, property, value) },
                onOpenDetail = {
                    selectedDevice = profile.device.id
                    quickProfile = null
                },
                onDismiss = { quickProfile = null }
            )
        }
    }
}
