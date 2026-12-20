package fr.homedomotic.mobile

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.MeetingRoom
import androidx.compose.material.icons.rounded.MoreHoriz
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.activity.ActivityScreen
import fr.homedomotic.mobile.ui.backup.BackupScreen
import fr.homedomotic.mobile.ui.device.DeviceDetailScreen
import fr.homedomotic.mobile.ui.device.DeviceQuickSheet
import fr.homedomotic.mobile.ui.device.primaryAction
import fr.homedomotic.mobile.ui.energy.EnergyScreen
import fr.homedomotic.mobile.ui.equipments.EquipmentsScreen
import fr.homedomotic.mobile.ui.health.HealthScreen
import fr.homedomotic.mobile.ui.home.HomeScreen
import fr.homedomotic.mobile.ui.login.LoginScreen
import fr.homedomotic.mobile.ui.metrics.MetricsScreen
import fr.homedomotic.mobile.ui.mode.ModeSheet
import fr.homedomotic.mobile.ui.night.NightScreen
import fr.homedomotic.mobile.ui.more.MoreScreen
import fr.homedomotic.mobile.ui.plan.PlanScreen
import fr.homedomotic.mobile.ui.rooms.RoomScreen
import fr.homedomotic.mobile.ui.rooms.RoomsScreen
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.HomeTheme
import fr.homedomotic.mobile.ui.theme.Ink
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.Surface as SurfaceColor

/** Pile de navigation : au-dessus de l'onglet courant. Le retour Android dépile. */
private sealed interface Screen {
    data class DeviceDetail(val id: String) : Screen
    data class Room(val id: String?) : Screen
    data class More(val page: String) : Screen
}

class MainActivity : ComponentActivity() {
    private lateinit var controller: MobileController
    private var resumedOnce = false
    private var pendingAction by mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (android.os.Build.VERSION.SDK_INT >= 33) {
            requestPermissions(arrayOf(android.Manifest.permission.POST_NOTIFICATIONS), 0)
        }
        SharedLabels.ensureLoaded(this)
        fr.homedomotic.mobile.scenario.ScenarioCatalog.ensureLoaded(this)
        controller = MobileController(this)
        setContent {
            HomeApp(
                controller = controller,
                advanced = { startActivity(Intent(this, AdvancedActivity::class.java)) },
                pendingAction = pendingAction,
                onActionHandled = { pendingAction = null }
            )
        }
        handleIntent(intent)
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); handleIntent(intent) }

    override fun onResume() {
        super.onResume()
        controller.foreground = true
        if (resumedOnce) controller.refresh() else resumedOnce = true
    }

    override fun onPause() { controller.foreground = false; super.onPause() }

    private fun handleIntent(intent: Intent?) {
        if (intent?.data?.scheme == "fr.homedomotic.mobile" && intent.data?.host == "auth") {
            startActivity(Intent(this, AdvancedActivity::class.java).setData(intent.data))
            return
        }
        // Raccourcis d'app : exécutés directement, sans détour par l'UI.
        when (val action = QuickActions.trustedAction(this, intent)) {
            null -> Unit
            QuickActions.ACTION_OPEN_MODE -> pendingAction = action
            else -> QuickActions.runInApp(controller, action)
        }
        intent?.removeExtra(QuickActions.EXTRA_ACTION)
    }

    override fun onDestroy() { controller.close(); super.onDestroy() }
}

private val tabs = listOf(
    Triple("Accueil", Icons.Rounded.Home, "home"),
    Triple("Pièces", Icons.Rounded.MeetingRoom, "rooms"),
    Triple("Scénarios", Icons.Rounded.AutoAwesome, "scenarios"),
    Triple("Plus", Icons.Rounded.MoreHoriz, "more"),
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun HomeApp(
    controller: MobileController,
    advanced: () -> Unit,
    pendingAction: String?,
    onActionHandled: () -> Unit
) {
    val state = controller.state
    var tab by rememberSaveable { mutableIntStateOf(0) }
    val stack = remember { mutableStateListOf<Screen>() }
    var quickProfile by remember { mutableStateOf<DeviceProfile?>(null) }
    var showMode by remember { mutableStateOf(false) }
    val snackbar = remember { SnackbarHostState() }
    val top = stack.lastOrNull()

    fun push(screen: Screen) { quickProfile = null; stack.add(screen) }
    fun pop() { if (stack.isNotEmpty()) stack.removeAt(stack.lastIndex) else tab = 0 }

    BackHandler(enabled = stack.isNotEmpty() || tab != 0) { pop() }

    LaunchedEffect(pendingAction) {
        if (pendingAction == QuickActions.ACTION_OPEN_MODE) { showMode = true; onActionHandled() }
    }

    // Messages transitoires en snackbar (au lieu d'un bandeau fixe en haut de page).
    LaunchedEffect(state.message) {
        val message = state.message ?: return@LaunchedEffect
        snackbar.showSnackbar(message, withDismissAction = true, duration = SnackbarDuration.Short)
        controller.clearMessage()
    }

    // Actualisation automatique au premier plan : 5 s sur le Pi, 15 s via Supabase.
    LaunchedEffect(state.home?.id) {
        if (state.home == null) return@LaunchedEffect
        var tick = 0
        while (true) {
            val source = controller.state.source
            kotlinx.coroutines.delay(if (source == "Pi local") 5_000 else 15_000)
            if (!controller.foreground) continue
            tick++
            when {
                source == "Hors ligne" -> if (tick % 2 == 0) controller.refreshQuiet()
                tick % 12 == 0 -> controller.refreshQuiet()
                else -> controller.refreshDevices()
            }
        }
    }

    fun onIcon(profile: DeviceProfile) {
        if (!primaryAction(profile, controller)) quickProfile = profile
    }

    HomeTheme {
        Scaffold(
            modifier = Modifier.statusBarsPadding().navigationBarsPadding(),
            containerColor = Ink,
            snackbarHost = { SnackbarHost(snackbar) },
            topBar = {
                Column {
                    Row(
                        Modifier.fillMaxWidth().padding(start = 8.dp, end = 8.dp, top = 8.dp, bottom = 4.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        if (top != null) {
                            IconButton(onClick = { pop() }) {
                                Icon(Icons.AutoMirrored.Rounded.ArrowBack, contentDescription = "Retour")
                            }
                        } else Spacer(Modifier.size(12.dp))
                        Column(Modifier.weight(1f)) {
                            Text(
                                state.home?.name ?: "HomeDomotic",
                                fontSize = 21.sp,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                val offline = state.source == "Hors ligne"
                                Surface(
                                    color = if (offline) Danger else Mint,
                                    shape = CircleShape,
                                    modifier = Modifier.size(8.dp)
                                ) {}
                                Text(
                                    "  " + state.source,
                                    color = if (offline) Danger else Soft,
                                    fontSize = 12.sp
                                )
                            }
                        }
                        if (state.home != null) {
                            IconButton(onClick = { controller.refresh() }) {
                                Icon(Icons.Rounded.Refresh, contentDescription = "Actualiser", tint = Gold)
                            }
                        }
                    }
                    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth().height(2.dp), color = Gold)
                }
            },
            bottomBar = {
                if (state.home != null) NavigationBar(containerColor = SurfaceColor) {
                    tabs.forEachIndexed { index, (label, icon, _) ->
                        NavigationBarItem(
                            selected = tab == index && stack.isEmpty(),
                            onClick = {
                                tab = index
                                stack.clear()
                                quickProfile = null
                            },
                            icon = { Icon(icon, contentDescription = null) },
                            label = { Text(label, maxLines = 1) }
                        )
                    }
                }
            }
        ) { padding ->
            PullToRefreshBox(
                isRefreshing = state.busy,
                onRefresh = { controller.refresh() },
                modifier = Modifier.fillMaxSize().padding(padding)
            ) {
                // Une position de défilement par écran (sinon on arrive au milieu d'une page).
                key(tab, top) {
                    Column(
                        Modifier
                            .fillMaxSize()
                            .verticalScroll(rememberScrollState())
                            .padding(horizontal = 14.dp, vertical = 10.dp),
                        verticalArrangement = Arrangement.spacedBy(12.dp)
                    ) {
                        when {
                            state.home == null -> LoginScreen(controller)
                            top is Screen.DeviceDetail -> DeviceDetail(state, controller, top.id, onBack = { pop() }, onMetrics = { push(Screen.More("metrics")) })
                            top is Screen.Room -> RoomScreen(
                                state = state,
                                controller = controller,
                                roomId = top.id,
                                onOpenDevice = { push(Screen.DeviceDetail(it)) },
                                onQuick = { quickProfile = it }
                            )
                            top is Screen.More -> when (top.page) {
                                "activity" -> ActivityScreen(state, controller)
                                "health" -> HealthScreen(state, controller)
                                "backup" -> BackupScreen(state, controller)
                                "night" -> NightScreen(state, controller)
                                "plan" -> PlanScreen(state, controller, onOpenDevice = { push(Screen.DeviceDetail(it)) })
                                "energy" -> EnergyScreen(state, controller) { id -> push(Screen.DeviceDetail(id)) }
                                "equipments" -> EquipmentsScreen(state, controller, onOpen = { push(Screen.DeviceDetail(it)) })
                                else -> MetricsScreen(state, controller)
                            }
                            tab == 0 -> HomeScreen(
                                state = state,
                                controller = controller,
                                needsAuth = state.source == "Hors ligne" && !controller.hasRemoteSession() && !controller.isLocallyPaired(),
                                onReconnect = { tab = 3; stack.clear() },
                                onMode = { showMode = true },
                                onRoom = { push(Screen.Room(it)) },
                                onHealth = { push(Screen.More("health")) },
                                onIcon = ::onIcon,
                                onOpen = { push(Screen.DeviceDetail(it)) },
                                onRunScenario = { controller.runScenario(it) }
                            )
                            tab == 1 -> RoomsScreen(state, controller, onRoom = { push(Screen.Room(it)) })
                            tab == 2 -> ScenarioScreen(state, controller, advanced)
                            else -> MoreScreen(
                                state = state,
                                controller = controller,
                                advanced = advanced,
                                onMode = { showMode = true },
                                onPage = { push(Screen.More(it)) }
                            )
                        }
                        Spacer(Modifier.height(24.dp))
                    }
                }
            }
        }

        if (showMode && state.home != null) ModeSheet(state, controller) { showMode = false }

        quickProfile?.let { selected ->
            val device = state.devices.firstOrNull { it.id == selected.device.id } ?: return@let
            val profile = resolveProfile(state, device)
            DeviceQuickSheet(
                profile = profile,
                enabled = state.source != "Hors ligne" && profile.device.availability != "offline",
                onSend = { property, value -> controller.send(profile.device, property, value) },
                onOpenDetail = {
                    quickProfile = null
                    push(Screen.DeviceDetail(profile.device.id))
                },
                onDismiss = { quickProfile = null }
            )
        }
    }
}

private fun assignmentOf(state: MobileState, deviceId: String) = state.config.firstOrNull {
    it.kind == "assignment" && !it.deleted && it.data.optString("deviceId") == deviceId
}?.data

private fun resolveProfile(state: MobileState, device: Device): DeviceProfile {
    val assignment = assignmentOf(state, device.id)
    return DeviceProfile.resolve(device, assignment?.optString("role"), assignment?.optString("coverPositionScale") == "closure")
}

@Composable
private fun DeviceDetail(
    state: MobileState,
    controller: MobileController,
    deviceId: String,
    onBack: () -> Unit,
    onMetrics: () -> Unit
) {
    val device = state.devices.firstOrNull { it.id == deviceId }
    if (device == null) {
        Box(Modifier.fillMaxWidth().padding(24.dp)) { Text("Appareil introuvable.", color = Soft) }
        return
    }
    val assignment = assignmentOf(state, device.id)
    DeviceDetailScreen(
        state = state,
        profile = resolveProfile(state, device),
        currentRole = assignment?.optString("role")?.ifBlank { null } ?: "other",
        isFavorite = device.id in state.favorites,
        onBack = onBack,
        onSend = { property, value -> controller.send(device, property, value) },
        onFavorite = { controller.toggleFavorite(device.id) },
        onRoleChange = { controller.setDeviceRole(device.id, it) },
        onRename = { controller.rename(device, it) },
        onRemove = { controller.removeDevice(device) { onBack() } },
        onMetrics = onMetrics,
        onSaveSchedule = { id, data -> controller.saveDeviceSchedule(id, data) },
        controller = controller,
    )
}
