package io.github.silviuk.lunifier

import android.hardware.usb.*
import java.nio.ByteBuffer
import java.util.concurrent.TimeoutException

object Receiver {
    fun supported(vendor: Int, product: Int) = vendor == 0x046d &&
        product in setOf(0xc548,0xc547,0xc52b,0xc532,0xc52f)

    fun accepts(vendor: Int, product: Int, family: Int): Boolean {
        if (!supported(vendor, product)) return false
        val bolt = product == 0xc548 || product == 0xc547
        return family == 0 || family == 1 && bolt || family == 2 && !bolt
    }

    fun find(manager: UsbManager, family: Int) = manager.deviceList.values.filter {
        accepts(it.vendorId, it.productId, family)
    }

    fun query(slot: Int): ByteArray {
        require(slot in 1..6)
        return byteArrayOf(17,slot.toByte(),0,13,24,20).copyOf(20)
    }

    fun change(reply: ByteArray, slot: Int, channel: Int): ByteArray? {
        require(channel in 1..3)
        if (reply.size != 20 || !reply.copyOfRange(0,4).contentEquals(query(slot).copyOfRange(0,4))
            || reply[4].toInt() in listOf(0,-1)) return null
        return byteArrayOf(17,slot.toByte(),reply[4],29,(channel-1).toByte()).copyOf(20)
    }

    fun run(manager: UsbManager, device: UsbDevice, channel: Int?, family: Int, selected: Int): String {
        require(selected in 0..6)
        require(supported(device.vendorId,device.productId))
        require(channel == null || channel in 1..3)
        if (find(manager,family).singleOrNull() != device || !manager.hasPermission(device))
            return "Reconnect one receiver and allow USB access."
        val candidates = (0 until device.interfaceCount).map { device.getInterface(it) }.filter {
            it.interfaceClass == UsbConstants.USB_CLASS_HID && it.interfaceSubclass == 0 &&
                it.interfaceProtocol == 0 && (0 until it.endpointCount).any { n ->
                    val ep=it.getEndpoint(n)
                    ep.direction == UsbConstants.USB_DIR_IN && ep.type == UsbConstants.USB_ENDPOINT_XFER_INT &&
                        ep.maxPacketSize in 20..64
                }
        }
        val intf = candidates.singleOrNull() ?: return "No unique HID++ interface."
        val input = (0 until intf.endpointCount).map { intf.getEndpoint(it) }.singleOrNull {
            it.direction == UsbConstants.USB_DIR_IN && it.type == UsbConstants.USB_ENDPOINT_XFER_INT && it.maxPacketSize in 20..64
        } ?: return "Ambiguous USB endpoint."
        val port = manager.openDevice(device) ?: return "Couldn’t open receiver."
        try {
            // Never detach the system driver from a keyboard or mouse.
            if (!port.claimInterface(intf,false)) return "Android is using this interface. No changes made."
            try {
                fun write(data: ByteArray) = port.controlTransfer(0x21,9,0x211,intf.id,data,20,350)==20
                val result = mutableListOf<String>()
                for (slot in 1..6) {
                    if (selected != 0 && selected != slot) continue
                    val request = UsbRequest()
                    val buffer = ByteBuffer.allocateDirect(input.maxPacketSize)
                    try {
                        if (!request.initialize(port,input) || !request.queue(buffer)) { result.add("Slot $slot · USB unavailable"); break }
                        if (!write(query(slot))) { request.cancel(); result.add("Slot $slot · query failed"); break }
                        try {
                            if(port.requestWait(300) !== request || buffer.position()!=20) continue
                        } catch (_: TimeoutException) {
                            request.cancel()
                            if (port.requestWait(300) !== request) { result.add("Slot $slot · interrupted"); break }
                            continue
                        }
                    } finally { request.close() }
                    buffer.flip()
                    val reply=ByteArray(20)
                    buffer.get(reply)
                    val command=change(reply,slot,channel ?: 1) ?: continue
                    val state=if(channel==null) "ready" else if(write(command)) "sent" else "failed"
                    result.add("Slot $slot · $state")
                }
                return result.joinToString("\n").ifEmpty { "No verified devices. Wake them and try again." }
            } finally { port.releaseInterface(intf) }
        } finally { port.close() }
    }
}
