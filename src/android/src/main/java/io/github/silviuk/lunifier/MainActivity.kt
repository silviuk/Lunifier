package io.github.silviuk.lunifier

import android.os.Bundle
import androidx.compose.ui.semantics.*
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
    fun allowed(usb: Boolean, home: Int, channel: Int, ip: String) =
        channel in 1..3 && if (usb) channel != home else address(ip) != null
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
    private var launchChannel by mutableIntStateOf(0)
    private fun readShortcut(intent: Intent?) {
        val number=intent?.action?.removePrefix(packageName+".channel.")?.toIntOrNull()
        if (number!=null && number in 1..3 && intent?.action=="$packageName.channel.$number") launchChannel=number
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        readShortcut(intent)
    }

    private var shortcut: ((Int)->Unit)? = null
    override fun onKeyDown(code: Int, event: android.view.KeyEvent): Boolean {
        if (event.isCtrlPressed && event.isAltPressed && code in 8..10) {
            if (event.repeatCount==0) shortcut?.invoke(code-7)
            return true
        }
        return super.onKeyDown(code,event)
    }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        enableEdgeToEdge()
        if(state==null) readShortcut(intent)
        val shortcuts=getSystemService(android.content.pm.ShortcutManager::class.java)
        try {
            shortcuts?.dynamicShortcuts=(1..3).map { channel ->
                android.content.pm.ShortcutInfo.Builder(this,"channel$channel")
                    .setShortLabel("Channel $channel")
                    .setIntent(Intent(this,MainActivity::class.java).setAction("$packageName.channel.$channel"))
                    .build()
            }
        } catch (_: IllegalStateException) { /* User profile is locked. */ }
          catch (_: SecurityException) { /* Managed profile. */ }
        val prefs = getPreferences(MODE_PRIVATE)
        setContent {
            fun number(key: String, max: Int) = prefs.getInt(key,0).coerceIn(0,max)
            fun save(key: String, value: Int) = prefs.edit().putInt(key,value).apply()
            var theme by rememberSaveable { mutableIntStateOf(number("theme",2)) }
            val dark = if (theme==0) isSystemInDarkTheme() else theme==2
            val colors = if (android.os.Build.VERSION.SDK_INT >= 31) {
                if (dark) dynamicDarkColorScheme(LocalContext.current) else dynamicLightColorScheme(LocalContext.current)
            } else if (dark) darkColorScheme() else lightColorScheme()
            MaterialTheme(colorScheme=colors) {
                var ip by rememberSaveable { mutableStateOf(prefs.getString("ip","") ?: "") }
                var pending by remember { mutableIntStateOf(0) }
                var busy by remember { mutableStateOf(false) }
                var status by remember { mutableStateOf("Choose a channel.") }
                val history = remember { mutableStateListOf<String>() }
                var logging by rememberSaveable { mutableStateOf(prefs.getBoolean("logging",true)) }
                fun report(text: String) {
                    status=text
                    if(logging) {
                        history.add(0,java.text.DateFormat.getTimeInstance().format(java.util.Date())+"  "+text)
                        if(history.size>60) history.removeAt(60)
                    }
                }
                val scope = rememberCoroutineScope()
                var usb by rememberSaveable { mutableStateOf(prefs.getBoolean("usb",false)) }
                var family by rememberSaveable { mutableIntStateOf(number("family",2)) }
                var slot by rememberSaveable { mutableIntStateOf(number("slot",6)) }
                var home by rememberSaveable { mutableIntStateOf(number("home",3)) }
                var options by rememberSaveable { mutableStateOf(false) }
                val names = remember { mutableStateListOf(*(1..3).map { prefs.getString("label$it","") ?: "" }.toTypedArray()) }
                fun name(i: Int) = names[i-1].trim().ifEmpty { "channel $i" }
                fun enabled(i: Int) = !busy && Desk.allowed(usb,home,i,ip)
                fun ask(i: Int) { if(pending==0 && enabled(i)) pending=i }
                LaunchedEffect(launchChannel) {
                    if (launchChannel != 0) {
                        if(enabled(launchChannel)) ask(launchChannel)
                        else status="Check the connection and local channel first."
                        launchChannel=0
                    }
                }
                SideEffect { shortcut = { ask(it) } }
                val manager=getSystemService(UsbManager::class.java)
                fun receiver(channel: Int?) {
                    if (manager==null) { report("USB host unavailable."); return }
                    val device=try { Receiver.find(manager,family).singleOrNull() } catch (_: SecurityException) { report("USB access is restricted."); return }
                    if(device==null) { report("Connect one matching Bolt or Unifying receiver over USB."); return }
                    if(!manager.hasPermission(device)) {
                        try {
                            manager.requestPermission(device, PendingIntent.getBroadcast(this,0,
                                Intent("$packageName.USB_ACCESS").setPackage(packageName), PendingIntent.FLAG_IMMUTABLE))
                            report("Allow USB access, then check devices again.")
                        } catch (_: SecurityException) { report("USB permission unavailable.") }
                        return
                    }
                    busy=true
                    status="Checking receiver…"
                    scope.launch {
                        try {
                            val result=withContext(Dispatchers.IO) { Receiver.run(manager,device,channel,family,slot) }
                            report((if (channel==null) "USB check" else "Channel $channel")+" · "+result)
                        } catch (_: Exception) { report("Receiver unavailable. Check USB access.") }
                        finally { busy=false }
                    }
                }
                Surface(Modifier.fillMaxSize()) {
                    Column(Modifier.safeDrawingPadding().imePadding().widthIn(max=640.dp).verticalScroll(rememberScrollState()).padding(20.dp),
                        verticalArrangement=Arrangement.spacedBy(10.dp)) {
                        Text("Lunifier",style=MaterialTheme.typography.headlineLarge)
                        Choices(listOf("TESmart","Logitech USB"),if(usb) 1 else 0,!busy) {
                            usb=it==1
                            prefs.edit().putBoolean("usb",usb).apply()
                            status="Choose a channel."
                        }
                        if(usb) {
                            Choices(listOf("Any receiver","Bolt","Unifying"),family,!busy) {
                                family=it; save("family",it); status="Check your receiver."
                            }
                            OutlinedButton({receiver(null)},enabled=!busy) { Text("Check devices") }
                        } else {
                            OutlinedTextField(ip,{ ip=it; status="Choose a channel."; prefs.edit().putString("ip",ip).apply() },
                                label={Text("KVM address")},placeholder={Text("192.168.1.10")},
                                enabled=!busy,singleLine=true,isError=ip.isNotEmpty() && Desk.address(ip)==null,modifier=Modifier.fillMaxWidth())
                        }
                        if(busy) LinearProgressIndicator(Modifier.fillMaxWidth())
                        Text(if(!usb && Desk.address(ip)==null) "Enter a private IPv4 address." else status,
                            modifier=Modifier.semantics { liveRegion=LiveRegionMode.Polite })
                        for (i in 1..3) {
                            FilledTonalButton(onClick={ask(i)},enabled=enabled(i),
                                modifier=Modifier.fillMaxWidth().heightIn(min=52.dp)) {
                                Text(when {
                                    usb && home==i -> "This device · "+name(i)
                                    names[i-1].isBlank() -> "Switch to channel $i"
                                    else -> "$i  ·  "+name(i)
                                })
                            }
                        }
                        Text(if(usb) "Use the physical channel button to return." else "TESmart 8×1 · TCP 5000 · Unencrypted. Use a trusted network.",
                            style=MaterialTheme.typography.bodyMedium)
                        if(usb) {
                            Text("This device")
                            Choices(listOf("Unset","1","2","3"),home,!busy) { home=it;save("home",it) }
                            Text("Receiver slot")
                            Choices(listOf("All","1","2","3","4","5","6"),slot,!busy) { slot=it;save("slot",it);status="Check your receiver." }
                        }
                        HorizontalDivider()
                        Text("Appearance")
                        Choices(listOf("System","Light","Dark"),theme,true) { theme=it; save("theme",it) }
                        OutlinedButton({ options=!options }) { Text(if(options) "Close settings" else "Names and diagnostics") }
                        if(options) {
                            for (i in 1..3) OutlinedTextField(names[i-1],{
                                names[i-1]=it.take(32)
                                prefs.edit().putString("label$i",names[i-1]).apply()
                            },label={Text("Channel $i")},singleLine=true,modifier=Modifier.fillMaxWidth())
                            Text("With a keyboard, use Ctrl + Alt + 1, 2 or 3 while Lunifier is open.")
                            Text("Diagnostics · this session",style=MaterialTheme.typography.titleMedium)
                            Choices(listOf("Off","Record"),if(logging) 1 else 0,true) {
                                logging=it==1; prefs.edit().putBoolean("logging",logging).apply()
                            }
                            Row {
                                TextButton({
                                    getSystemService(android.content.ClipboardManager::class.java)?.setPrimaryClip(
                                        android.content.ClipData.newPlainText("Lunifier",history.joinToString("\n")))
                                },enabled=history.isNotEmpty()) { Text("Copy log") }
                                TextButton({history.clear()},enabled=history.isNotEmpty()) { Text("Clear") }
                            }
                            history.forEach { Text(it,style=MaterialTheme.typography.bodySmall) }
                            Text("Lunifier 3 · Preview 4")
                            TextButton({try {startActivity(Intent(Intent.ACTION_VIEW,android.net.Uri.parse("https://github.com/silviuk/Lunifier")))} catch (_: android.content.ActivityNotFoundException) { report("Open github.com/silviuk/Lunifier in a browser.") }}) { Text("GitHub and support") }
                        }
                    }
                    if (pending!=0) AlertDialog(onDismissRequest={pending=0},title={Text("Switch to "+name(pending)+"?")},
                        text={Text(if(usb) "Channel $pending · "+(if(slot==0) "all verified slots" else "slot $slot")+". Use the physical buttons to return." else "Send channel $pending to $ip?")},
                        dismissButton={TextButton({pending=0}) {Text("Cancel")}},
                        confirmButton={Button(onClick={
                            val channel=pending
                            pending=0
                            if(!enabled(channel)) return@Button
                            if(usb) { receiver(channel); return@Button }
                            busy=true
                            status="Connecting…"
                            scope.launch {
                                try {
                                    withContext(Dispatchers.IO) { Desk.send(ip,channel) }
                                    report("Sent request for channel $channel.")
                                } catch (_: java.io.IOException) { report("Couldn’t connect. Check Wi-Fi and the KVM address.") }
                                catch (_: SecurityException) { report("Allow local network access and try again.") }
                                finally { busy=false }
                            }
                        }) { Text("Switch") }})
                }
            }
        }
    }
}

@Composable
private fun Choices(labels: List<String>, selected: Int, enabled: Boolean, change: (Int)->Unit) {
    FlowRow(horizontalArrangement=Arrangement.spacedBy(8.dp)) {
        labels.forEachIndexed { index,name ->
            FilterChip(selected==index,{change(index)},{Text(name)},enabled=enabled)
        }
    }
}
