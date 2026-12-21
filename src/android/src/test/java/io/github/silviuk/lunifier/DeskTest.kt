package io.github.silviuk.lunifier
import org.junit.Test
import org.junit.Assert.*
class DeskTest {
    @Test fun receiver() {
        assertFalse(Receiver.supported(0x12d1,0xc548))
        assertTrue(Receiver.supported(0x046d,0xc548))
        for(slot in 1..6) {
            val reply = Receiver.query(slot)
            reply[4]=8
            for(ch in 1..3) assertArrayEquals(byteArrayOf(17,slot.toByte(),8,29,(ch-1).toByte()).copyOf(20),Receiver.change(reply,slot,ch))
            assertNull(Receiver.change(reply,7-slot,1))
            assertNull(Receiver.change(reply.copyOf(5),slot,1))
            reply[4]=0
            assertNull(Receiver.change(reply,slot,1))
        }
    }
    @Test fun packet() {
        for (i in 1..3) assertArrayEquals(byteArrayOf(-86,-69,3,1,i.toByte(),-18), Desk.command(i))
        assertThrows(IllegalArgumentException::class.java) { Desk.command(4) }
    }
    @Test fun localOnly() {
        for (ip in listOf("1.2.3.4","127.0.0.1","10.0.0.255","localhost","172.32.0.1","192.168.3.4:5")) assertNull(Desk.address(ip))
        assertNotNull(Desk.address("192.168.0.42"))
    }
}
