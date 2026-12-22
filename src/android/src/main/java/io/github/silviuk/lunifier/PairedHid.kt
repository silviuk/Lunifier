package io.github.silviuk.lunifier

import android.annotation.SuppressLint
import android.content.Context
import android.hardware.hid.*
import android.os.OutcomeReceiver
import java.nio.ByteBuffer
import java.util.concurrent.CompletableFuture
import java.util.concurrent.Executor
import java.util.concurrent.TimeUnit
import java.util.concurrent.ExecutionException

/** Loaded only on 37.1+. All waits are bounded and run on Dispatchers.IO. */
@SuppressLint("NewApi", "MissingPermission")
internal object PairedHid {
    private val callbacks = Executor { it.run() }
    private const val blocked = "Android hasn’t granted HID access. Check Special app access in Settings. Some devices don’t offer it."

    private fun <T> callback(future: CompletableFuture<T>, late: (T)->Unit = {}) =
        object : OutcomeReceiver<T,Exception> {
            override fun onResult(result: T) { if (!future.complete(result)) late(result) }
            override fun onError(error: Exception) { future.completeExceptionally(error) }
        }

    private fun write(device: HidDevice, bytes: ByteArray) {
        val sent = CompletableFuture<Void?>()
        device.sendOutputReport(Report(Direct.ID,ByteBuffer.wrap(bytes)),callbacks,callback(sent))
        sent.get(1,TimeUnit.SECONDS)
    }

    private fun process(candidate: HidDevice, channel: Int?): Boolean {
        val opened = CompletableFuture<HidDevice>()
        candidate.open(callbacks,callback(opened) { it.close() })
        val device = try { opened.get(2,TimeUnit.SECONDS) }
        catch (e: Exception) {
            if (!opened.cancel(false) && !opened.isCompletedExceptionally) opened.getNow(null)?.close()
            throw e
        }
        device.use {
            val feature = CompletableFuture<Int>()
            val listener = object : HidEventListener {
                override fun onDisconnected() { feature.cancel(false) }
                override fun onError(cause: Exception) { feature.completeExceptionally(cause) }
                override fun onInputReport(report: Report) {
                    if (report.reportId!=Direct.ID || feature.isDone) return
                    val data=report.data.duplicate()
                    if (data.remaining()!=19) return
                    val payload=ByteArray(19)
                    data.get(payload)
                    Direct.feature(payload)?.let { feature.complete(it) }
                }
            }
            device.registerEventListener(callbacks,listener)
            try {
                write(device,Direct.query())
                val index=feature.get(1,TimeUnit.SECONDS)
                if (channel!=null) {
                    if (!device.isOpen || Thread.currentThread().isInterrupted) return false
                    write(device,Direct.change(index,channel))
                }
                return true
            } finally { runCatching { device.unregisterEventListener(listener) } }
        }
    }

    fun run(context: Context, channel: Int?): String {
        val manager=context.getSystemService(HidManager::class.java) ?: return "Android HID service unavailable."
        if (!manager.canEnumerateDevices()) return blocked
        val devices=manager.devices.filter {
            it.transport==HidDevice.TRANSPORT_BLUETOOTH &&
                Direct.supported(it.vendorId,it.productId,it.reportDescriptor)
        }
        if (devices.isEmpty()) return "No compatible Bluetooth devices visible. Connect and wake your Logitech mouse or keyboard."
        return devices.mapIndexed { i, device ->
            val state=try {
                if (!process(device,channel)) "Disconnected"
                else if (channel==null) "Ready" else "Channel $channel requested"
            } catch (e: SecurityException) { blocked }
              catch (e: ExecutionException) { if (e.cause is SecurityException) blocked else "Device unavailable" }
              catch (e: InterruptedException) { throw e }
              catch (_: Exception) { "No confirmation. Check the device." }
            "Device ${i+1} · $state"
        }.joinToString("\n")
    }
}
