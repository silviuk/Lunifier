package io.github.silviuk.lunifier

import android.os.Bundle
import android.hardware.usb.UsbManager
import android.app.PendingIntent
import android.content.Intent
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.*
import java.net.*

object Desk {
    fun address(text: String): ByteArray? {
        if (text.length !in 7..15) return null
        val a = text.split(".").mapNotNull { it.toIntOrNull() }
        if (a.size != 4 || a.joinToString(".") != text || a.any { it !in 0..255 } || a.last() !in 1..254) return null
        if (!(a[0]==10 || a[0]==172 && a[1] in 16..31 || a[0]==192 && a[1]==168)) return null
        return ByteArray(4) { a[it].toByte() }
    }
    fun command(channel: Int): ByteArray {
        require(channel in 1..3)
        return byteArrayOf(0xaa.toByte(),0xbb.toByte(),3,1,channel.toByte(),0xee.toByte())
    }
    fun send(ip: String, channel: Int) {
        val packet = command(channel)
        val host = InetAddress.getByAddress(requireNotNull(address(ip)))
        Socket().use {
            it.connect(InetSocketAddress(host,5000),3000)
            it.getOutputStream().write(packet)
        }
    }
}

class MainActivity : ComponentActivity() {
    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        enableEdgeToEdge()
        val prefs = getPreferences(MODE_PRIVATE)
        setContent {
            var theme by rememberSaveable { mutableIntStateOf(prefs.getInt("theme",0)) }
            val dark = if (theme==0) isSystemInDarkTheme() else theme==2
            val colors = if (android.os.Build.VERSION.SDK_INT >= 31) {
                if (dark) dynamicDarkColorScheme(LocalContext.current) else dynamicLightColorScheme(LocalContext.current)
            } else if (dark) darkColorScheme() else lightColorScheme()
            MaterialTheme(colorScheme=colors) {
                var ip by rememberSaveable { mutableStateOf(prefs.getString("ip","") ?: "") }
                var pending by remember { mutableIntStateOf(0) }
                var busy by remember { mutableStateOf(false) }
                var status by remember { mutableStateOf("Choose a channel.") }
                val scope = rememberCoroutineScope()
                var usb by rememberSaveable { mutableStateOf(false) }
                val manager=getSystemService(UsbManager::class.java)
                fun receiver(channel: Int?) {
                    if (manager==null) { status="USB host unavailable."; return }
                    val device=Receiver.find(manager).singleOrNull()
                    if(device==null) { status="Connect one Bolt or Unifying receiver over USB."; return }
                    if(!manager.hasPermission(device)) {
                        manager.requestPermission(device, PendingIntent.getBroadcast(this,0,
                            Intent("$packageName.USB_ACCESS").setPackage(packageName), PendingIntent.FLAG_IMMUTABLE))
                        status="Allow USB access, then check devices again."
                        return
                    }
                    busy=true
                    status="Checking receiver…"
                    scope.launch {
                        try { status=withContext(Dispatchers.IO) { Receiver.run(manager,device,channel) } }
                        catch (_: Exception) { status="Receiver unavailable. Check USB access." }
                        finally { busy=false }
                    }
                }
                Surface(Modifier.fillMaxSize()) {
                    Column(Modifier.safeDrawingPadding().imePadding().verticalScroll(rememberScrollState()).padding(24.dp),
                        verticalArrangement=Arrangement.spacedBy(14.dp)) {
                        Text("Lunifier",style=MaterialTheme.typography.headlineLarge)
                        FlowRow(horizontalArrangement=Arrangement.spacedBy(10.dp)) {
                            FilterChip(!usb,{usb=false;status="Choose a channel."},{Text("TESmart")},enabled=!busy)
                            FilterChip(usb,{usb=true;status="Connect a USB receiver."},{Text("Logitech USB")},enabled=!busy)
                        }
                        if(usb) {
                            Text("Bolt or Unifying · all verified slots")
                            OutlinedButton({receiver(null)},enabled=!busy) { Text("Check devices") }
                            Text(status)
                        } else {
                        Text("TESmart · TCP 5000",style=MaterialTheme.typography.titleMedium)
                        OutlinedTextField(ip,{ ip=it; status="Choose a channel."; prefs.edit().putString("ip",it).apply() },label={Text("KVM address")},placeholder={Text("192.168.1.10")},
                            enabled=!busy,singleLine=true,supportingText={ if(ip.isNotEmpty() && Desk.address(ip)==null) Text("Use a private IPv4 address.") },isError=ip.isNotEmpty() && Desk.address(ip)==null,modifier=Modifier.fillMaxWidth())
                        Text("Use a trusted network. Commands are unencrypted.",style=MaterialTheme.typography.bodyMedium)
                        }
                        Text("Your desk",style=MaterialTheme.typography.titleLarge)
                        for (i in 1..3) {
                            FilledTonalButton(onClick={ pending=i },enabled=!busy && (usb || Desk.address(ip)!=null),
                                modifier=Modifier.fillMaxWidth().heightIn(min=56.dp)) {
                                Text("Switch to channel $i")
                            }
                        }
                        if (!usb && (busy || Desk.address(ip)!=null)) Text(status)
                        HorizontalDivider()
                        Text(if(usb) "Use the physical channel button to return." else "For compatible TESmart 8×1 switches.",style=MaterialTheme.typography.bodyMedium)
                        Text("Appearance")
                        FlowRow(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(10.dp)) {
                            listOf("System","Light","Dark").forEachIndexed { index,name ->
                                FilterChip(selected=theme==index,onClick={ theme=index; prefs.edit().putInt("theme",index).apply() }, label={Text(name)})
                            }
                        }
                    }
                    if (pending!=0) AlertDialog(onDismissRequest={pending=0},title={Text("Switch to channel $pending?")},
                        text={Text(if(usb) "Move all verified devices on the receiver? Use their buttons to return." else "Send a command to $ip")},dismissButton={TextButton({pending=0}) {Text("Cancel")}},
                        confirmButton={Button(onClick={
                            val channel=pending
                            pending=0
                            if(usb) { receiver(channel); return@Button }
                            busy=true
                            status="Connecting…"
                            scope.launch {
                                try {
                                    withContext(Dispatchers.IO) { Desk.send(ip,channel) }
                                    status="Sent request for channel $channel."
                                } catch (e: java.io.IOException) { status="Couldn’t connect. Check Wi-Fi and the KVM address." }
                                catch (e: SecurityException) { status="Allow local network access and try again." }
                                finally { busy=false }
                            }
                        }) { Text("Switch") }})
                }
            }
        }
    }
}
