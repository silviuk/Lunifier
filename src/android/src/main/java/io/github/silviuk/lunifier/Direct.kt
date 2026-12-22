package io.github.silviuk.lunifier

/** HID++ long report. Android carries the report ID separately from its payload. */
internal object Direct {
    const val ID = 0x11
    fun supported(vendor: Int, product: Int, descriptor: ByteArray): Boolean {
        if (vendor != 0x046d || product ushr 8 !in listOf(0xb0,0xb3)) return false
        // Only accept the vendor control collection, with 19-byte input and output.
        var pos=0
        var page=0
        var usage=0
        var depth=0
        var control=false
        var id=0
        var size=0
        var count=0
        var input=0
        var output=0
        while (pos<descriptor.size) {
            val tag=descriptor[pos++].toInt() and 255
            if (tag==254) return false
            val n=if (tag and 3 == 3) 4 else tag and 3
            if (pos+n>descriptor.size) return false
            var value=0
            repeat(n) { value=value or ((descriptor[pos++].toInt() and 255) shl (8*it)) }
            when (tag and 252) {
                0x04 -> page=value
                0x08 -> usage=value
                0x74 -> size=value
                0x84 -> id=value
                0x94 -> count=value
                0xa4,0xb4 -> return false // Unsupported global push/pop.
                0xa0 -> {
                    if (depth==0) control=page==0xff43 && usage==0x0202 && value==1
                    depth++
                }
                0xc0 -> {
                    if (--depth<0) return false
                    if (depth==0) control=false
                }
                0x80,0x90 -> if (id==ID) {
                    if (!control || size!=8 || count!=19 || value and 1 != 0) return false
                    if (tag and 252 == 0x80) input++ else output++
                }
            }
            if (tag and 12 == 0) usage=0
        }
        return depth==0 && input==1 && output==1
    }
    fun query() = byteArrayOf(-1,0,13,0x18,0x14).copyOf(19)
    fun feature(data: ByteArray): Int? {
        if (data.size!=19 || data[0].toInt()!=-1 || data[1].toInt()!=0 || data[2].toInt()!=13) return null
        return (data[3].toInt() and 255).takeIf { it in 1..254 }
    }
    fun change(feature: Int, channel: Int): ByteArray {
        require(feature in 1..254 && channel in 1..3)
        return byteArrayOf(-1,feature.toByte(),29,(channel-1).toByte()).copyOf(19)
    }
}
