package io.github.silviuk.lunifier
import org.junit.Test
import org.junit.Assert.*
class DeskTest {
    @Test fun directBluetooth() {
        val descriptor=byteArrayOf(6,67,-1,10,2,2,-95,1,-123,17,117,8,-107,19,-127,2,-111,2,-64)
        assertTrue(Direct.supported(0x046d,0xb034,descriptor))
        assertTrue(Direct.supported(0x046d,0xb35b,descriptor))
        assertFalse(Direct.supported(0x046d,0xc548,descriptor))
        assertFalse(Direct.supported(1,0xb034,descriptor))
        for (i in descriptor.indices) assertFalse(Direct.supported(0x046d,0xb034,descriptor.copyOf(i)))
        for (i in listOf(1,4,9,11,13,16)) {
            val invalid=descriptor.clone()
            invalid[i]=0
            assertFalse(Direct.supported(0x046d,0xb034,invalid))
        }
        assertArrayEquals(byteArrayOf(-1,0,13,24,20).copyOf(19),Direct.query())
        val reply=byteArrayOf(-1,0,13,8).copyOf(19)
        assertEquals(8,Direct.feature(reply))
        assertNull(Direct.feature(reply.copyOf(18)))
        for (i in 0..3) {
            val invalid=reply.clone()
            invalid[i]=1
            if (i==3) invalid[i]=0
            assertNull(Direct.feature(invalid))
        }
        for (ch in 1..3) assertArrayEquals(byteArrayOf(-1,8,29,(ch-1).toByte()).copyOf(19),Direct.change(8,ch))
        assertThrows(IllegalArgumentException::class.java) { Direct.change(255,1) }
        assertThrows(IllegalArgumentException::class.java) { Direct.change(8,0) }
    }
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
    @Test fun filters() {
        for (pid in listOf(0xc548,0xc547,0xc52b,0xc52f,0xc532)) {
            assertTrue(Receiver.accepts(0x046d,pid,0))
            assertEquals(pid in listOf(0xc548,0xc547),Receiver.accepts(0x046d,pid,1))
            assertNotEquals(Receiver.accepts(0x046d,pid,1),Receiver.accepts(0x046d,pid,2))
            assertFalse(Receiver.accepts(0x046d,pid,3))
        }
        for (home in 1..3) for (target in 1..3) {
            assertEquals(home != target, Desk.allowed(home,target))
        }
        assertFalse(Desk.allowed(1,4))
    }
}
