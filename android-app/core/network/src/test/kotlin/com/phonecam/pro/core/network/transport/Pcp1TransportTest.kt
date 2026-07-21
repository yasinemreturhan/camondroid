package com.phonecam.pro.core.network.transport

import com.phonecam.pro.core.network.ProtocolConnection
import com.phonecam.pro.core.network.ProtocolFrame
import com.phonecam.pro.core.network.ProtocolFrameFlags
import com.phonecam.pro.core.network.ProtocolFrameType
import java.net.ServerSocket
import java.net.Socket
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Before
import org.junit.Test

/** Verifies Pcp1Transport preserves the exact wire format the Windows receiver expects. */
class Pcp1TransportTest {
    private lateinit var serverSocket: ServerSocket
    private lateinit var clientSocket: Socket
    private lateinit var serverSideSocket: Socket

    @Before
    fun openLoopback() {
        serverSocket = ServerSocket(0, 1, java.net.InetAddress.getLoopbackAddress())
        clientSocket = Socket(serverSocket.inetAddress, serverSocket.localPort)
        serverSideSocket = serverSocket.accept()
    }

    @After
    fun closeLoopback() {
        listOf(clientSocket, serverSideSocket, serverSocket).forEach { runCatching { it.close() } }
    }

    @Test
    fun `sendVideoFrame writes VIDEO_NAL with incrementing sequence and derived flags`() = runBlocking {
        val transport = Pcp1Transport(ProtocolConnection(clientSocket))
        val serverConnection = ProtocolConnection(serverSideSocket)

        transport.sendVideoFrame(
            VideoFramePacket(
                payload = byteArrayOf(0, 0, 0, 1, 0x65),
                captureTimestampNanos = 123_000,
                presentationTimeUs = 456,
                keyFrame = true,
                codecConfig = false,
            ),
        )
        transport.sendVideoFrame(
            VideoFramePacket(
                payload = byteArrayOf(0, 0, 0, 1, 0x41),
                captureTimestampNanos = 223_000,
                presentationTimeUs = 556,
                keyFrame = false,
                codecConfig = false,
            ),
        )

        val first = serverConnection.read()
        val second = serverConnection.read()

        assertEquals(ProtocolFrameType.VIDEO_NAL, first.type)
        assertEquals(ProtocolFrameFlags.KEY_FRAME, first.flags)
        assertEquals(456L, first.timestampUs)
        assertEquals(1L, first.sequence)
        assertArrayEquals(byteArrayOf(0, 0, 0, 1, 0x65), first.payload)

        assertEquals(ProtocolFrameFlags.NONE, second.flags)
        assertEquals(2L, second.sequence)
    }

    @Test
    fun `sendAudioFrame writes AUDIO_PCM with capture timestamp converted to microseconds`() = runBlocking {
        val transport = Pcp1Transport(ProtocolConnection(clientSocket))
        val serverConnection = ProtocolConnection(serverSideSocket)

        transport.sendAudioFrame(AudioFramePacket(payload = byteArrayOf(1, 2, 3, 4), captureTimestampNanos = 5_000_000))

        val frame = serverConnection.read()
        assertEquals(ProtocolFrameType.AUDIO_PCM, frame.type)
        assertEquals(5_000L, frame.timestampUs)
        assertEquals(1L, frame.sequence)
        assertArrayEquals(byteArrayOf(1, 2, 3, 4), frame.payload)
    }

    @Test
    fun `send and receive pass signaling frames through unmodified`() = runBlocking {
        val transport = Pcp1Transport(ProtocolConnection(clientSocket))
        val serverConnection = ProtocolConnection(serverSideSocket)

        transport.send(ProtocolFrame(type = ProtocolFrameType.PING, payload = byteArrayOf(9)))
        val received = serverConnection.read()

        assertEquals(ProtocolFrameType.PING, received.type)
        assertArrayEquals(byteArrayOf(9), received.payload)

        serverConnection.write(ProtocolFrame(type = ProtocolFrameType.PONG, payload = byteArrayOf(9)))
        val pong = transport.receive()
        assertEquals(ProtocolFrameType.PONG, pong.type)
    }

    @Test
    fun `close closes the underlying socket`() {
        val transport = Pcp1Transport(ProtocolConnection(clientSocket))
        transport.close()
        assertFalse(clientSocket.isConnected && !clientSocket.isClosed)
    }
}
