package com.phonecam.pro.core.network

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream

class ProtocolFrameCodecTest {
    @Test
    fun `frame round trip preserves header and payload`() {
        val expected = ProtocolFrame(
            type = ProtocolFrameType.VIDEO_NAL,
            flags = ProtocolFrameFlags.KEY_FRAME,
            timestampUs = 42,
            sequence = 7,
            payload = byteArrayOf(0, 0, 0, 1, 0x65),
        )
        val bytes = ByteArrayOutputStream().also {
            ProtocolFrameCodec.write(DataOutputStream(it), expected)
        }.toByteArray()

        val actual = ProtocolFrameCodec.read(DataInputStream(ByteArrayInputStream(bytes)))

        assertEquals(expected.type, actual.type)
        assertEquals(expected.flags, actual.flags)
        assertEquals(expected.timestampUs, actual.timestampUs)
        assertEquals(expected.sequence, actual.sequence)
        assertArrayEquals(expected.payload, actual.payload)
    }
}
