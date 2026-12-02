package dev.kestrel.vpn

import android.content.Intent
import android.net.VpnService
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

class MainActivity : ComponentActivity() {
    private var pendingUri: String? = null
    private val vpnPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult()
    ) { result ->
        if (result.resultCode == RESULT_OK) {
            pendingUri?.let { launchTunnel(it) }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            KestrelMinimalScreen(
                onConnect = { uri ->
                    val intent = VpnService.prepare(this)
                    if (intent != null) {
                        pendingUri = uri
                        vpnPermissionLauncher.launch(intent)
                    } else {
                        launchTunnel(uri)
                    }
                },
                onDisconnect = {
                    stopService(Intent(this, KestrelVpnService::class.java))
                }
            )
        }
    }

    private fun launchTunnel(uri: String) {
        val intent = Intent(this, KestrelVpnService::class.java).putExtra("EXTRA_NODE_URI", uri)
        startService(intent)
    }
}

@Composable
fun KestrelMinimalScreen(onConnect: (String) -> Unit, onDisconnect: () -> Unit) {
    var connected by remember { mutableStateOf(false) }
    var subscriptionUri by remember { mutableStateOf("") }

    Surface(modifier = Modifier.fillMaxSize(), color = Color(0xFFF6F7F9)) {
        Column(
            modifier = Modifier.fillMaxSize().padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.SpaceBetween
        ) {
            Text("Kestrel", fontSize = 22.sp, fontWeight = FontWeight.Bold, color = Color(0xFF0F172A))

            Button(
                onClick = {
                    if (connected) {
                        connected = false
                        onDisconnect()
                    } else if (subscriptionUri.isNotBlank()) {
                        connected = true
                        onConnect(subscriptionUri)
                    }
                },
                shape = CircleShape,
                modifier = Modifier.size(164.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (connected) Color(0xFF059669) else Color(0xFF0F172A)
                )
            ) {
                Text(if (connected) "Отключить" else "Подключить", color = Color.White)
            }

            OutlinedTextField(
                value = subscriptionUri,
                onValueChange = { subscriptionUri = it },
                label = { Text("Подписка HTTPS или VLESS URI") },
                singleLine = true,
                modifier = Modifier.fillMaxWidth()
            )
        }
    }
}
