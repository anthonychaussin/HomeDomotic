package fr.homedomotic.mobile.ui.device

import fr.homedomotic.mobile.device.observedSummary
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.device.ControlDensity
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.controls.ProfileControls
import fr.homedomotic.mobile.ui.theme.Ink
import fr.homedomotic.mobile.ui.theme.Soft

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun DeviceQuickSheet(
    profile: DeviceProfile,
    enabled: Boolean,
    onSend: (String, Any) -> Unit,
    onOpenDetail: () -> Unit,
    onDismiss: () -> Unit
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = Ink
    ) {
        Column(
            Modifier
                .padding(horizontal = 18.dp)
                .padding(bottom = 28.dp)
                .verticalScroll(rememberScrollState()),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            Text(profile.device.name, fontSize = 22.sp, fontWeight = FontWeight.Bold)
            Text(profile.observedSummary(), color = Soft, fontSize = 14.sp)
            ProfileControls(profile, ControlDensity.Compact, enabled, onSend)
            TextButton(onClick = onOpenDetail) { Text("Plus de détails") }
        }
    }
}
