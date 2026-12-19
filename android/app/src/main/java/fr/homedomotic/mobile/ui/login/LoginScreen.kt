package fr.homedomotic.mobile.ui.login

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.SupabaseApi
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun LoginScreen(controller: MobileController) {
    var email by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var code by remember { mutableStateOf("") }
    var fingerprint by remember { mutableStateOf("") }
    Heading("Votre maison, à portée de main", if (SupabaseApi.configured) "Connectez-vous à distance ou associez le Pi sur votre Wi-Fi." else "Associez le Pi sur votre Wi-Fi.")
    if (SupabaseApi.configured) Tile {
        Text("Connexion Supabase", fontWeight = FontWeight.SemiBold, fontSize = 19.sp)
        OutlinedTextField(email, { email = it }, label = { Text("Adresse e-mail") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        OutlinedTextField(
            password,
            { password = it },
            label = { Text("Mot de passe") },
            singleLine = true,
            visualTransformation = PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth()
        )
        Button(
            onClick = { controller.signIn(email, password) },
            enabled = email.isNotBlank() && password.isNotBlank(),
            modifier = Modifier.fillMaxWidth()
        ) { Text("Se connecter") }
        TextButton(onClick = { controller.resetPassword(email) }, enabled = email.isNotBlank()) {
            Text("Mot de passe oublié ?")
        }
    }
    Tile {
        Text("Accès direct au Pi", fontWeight = FontWeight.SemiBold, fontSize = 19.sp)
        Text("Sur le même Wi-Fi, ouvrez Réglages → Association Android locale sur le Pi et créez un code.", color = Soft)
        OutlinedTextField(code, { code = it }, label = { Text("Code à 8 chiffres") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        OutlinedTextField(
            fingerprint,
            { fingerprint = it },
            label = { Text("Empreinte SHA-256 affichée sur le Pi") },
            modifier = Modifier.fillMaxWidth()
        )
        Button(
            onClick = { controller.pairPi(code, fingerprint) },
            enabled = code.length == 8 && fingerprint.isNotBlank(),
            modifier = Modifier.fillMaxWidth()
        ) { Text("Associer au Pi") }
    }
}
