package com.phonecam.pro.core.network

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import kotlinx.serialization.encodeToString

class ProtocolFrameCodecTest {
    @Test
    fun `wire json includes protocol defaults`() {
        val pairingJson = PhoneCamProtocolJson.encodeToString(
            PairRequest(
                nonce = "0123456789abcdef",
                oneTimeSecret = "0123456789abcdef",
                phoneId = "phone-1",
                phoneName = "Test Phone",
            ),
        )
        val videoJson = PhoneCamProtocolJson.encodeToString(
            WireVideoConfig(width = 1280, height = 720, fps = 30, bitrateKbps = 3_000),
        )
        val audioJson = PhoneCamProtocolJson.encodeToString(
            WireAudioConfig(sampleRate = 48_000, channels = 1, bitsPerSample = 16),
        )

        assertTrue(pairingJson.contains("\"version\":1"))
        assertTrue(videoJson.contains("\"codec\":\"H264\""))
        assertTrue(audioJson.contains("\"codec\":\"PCM_S16LE\""))
    }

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
