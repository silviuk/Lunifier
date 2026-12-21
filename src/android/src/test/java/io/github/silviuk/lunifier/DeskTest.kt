package io.github.silviuk.lunifier
import org.junit.Test
import org.junit.Assert.*
class DeskTest {
    @Test fun packet() {
        for (i in 1..3) assertArrayEquals(byteArrayOf(-86,-69,3,1,i.toByte(),-18), Desk.command(i))
        assertThrows(IllegalArgumentException::class.java) { Desk.command(4) }
    }
    @Test fun localOnly() {
        for (ip in listOf("1.2.3.4","127.0.0.1","10.0.0.255","localhost","172.32.0.1","192.168.3.4:5")) assertNull(Desk.address(ip))
        assertNotNull(Desk.address("192.168.0.42"))
    }
}
