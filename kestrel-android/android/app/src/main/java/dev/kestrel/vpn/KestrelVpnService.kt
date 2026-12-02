package dev.kestrel.vpn

import android.content.Intent
import android.net.VpnService
import android.os.ParcelFileDescriptor

object RustCore {
    init {
        System.loadLibrary("kestrel_core")
    }
    external fun startTunnel(tunFd: Int, uri: String): Boolean
    external fun stopTunnel()
}

class KestrelVpnService : VpnService() {
    private var tunInterface: ParcelFileDescriptor? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val activeUri = intent?.getStringExtra("EXTRA_NODE_URI") ?: return START_NOT_STICKY

        val builder = Builder()
            .setSession("Kestrel Rust Tunnel")
            .setMtu(1400)
            .addAddress("10.0.0.2", 30)
            .addRoute("0.0.0.0", 0)
            .addDnsServer("1.1.1.1")
            .addDisallowedApplication(packageName)

        tunInterface = builder.establish()
        val fd = tunInterface?.fd ?: return START_NOT_STICKY

        if (!RustCore.startTunnel(fd, activeUri)) {
            stopSelf()
        }
        return START_STICKY
    }

    override fun onDestroy() {
        RustCore.stopTunnel()
        tunInterface?.close()
        tunInterface = null
        super.onDestroy()
    }
}
