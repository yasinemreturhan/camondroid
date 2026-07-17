package com.phonecam.pro.core.network

import java.io.DataInputStream
import java.io.DataOutputStream

/** Binary, length-prefixed control/media framing shared with the Windows receiver. */
object ProtocolFrameCodec {
    private const val MAGIC = 0x50435031

    fun write(output: DataOutputStream, frame: ProtocolFrame) {
        require(frame.payload.size <= MAX_PROTOCOL_PAYLOAD_BYTES)
        output.writeInt(MAGIC)
        output.writeByte(PROTOCOL_VERSION)
        output.writeByte(frame.type.wireValue)
        output.writeShort(frame.flags)
        output.writeInt(frame.payload.size)
        output.writeLong(frame.timestampUs)
        output.writeLong(frame.sequence)
        output.write(frame.payload)
        output.flush()
    }

    fun read(input: DataInputStream): ProtocolFrame {
        val magic = input.readInt()
        if (magic != MAGIC) throw ProtocolException("Invalid protocol magic")
        val version = input.readUnsignedByte()
        if (version != PROTOCOL_VERSION) throw ProtocolException("Unsupported protocol version: $version")
        val type = ProtocolFrameType.fromWireValue(input.readUnsignedByte())
        val flags = input.readUnsignedShort()
        val payloadLength = input.readInt()
        if (payloadLength !in 0..MAX_PROTOCOL_PAYLOAD_BYTES) {
            throw ProtocolException("Invalid payload length: $payloadLength")
        }
        val timestampUs = input.readLong()
        val sequence = input.readLong()
        val payload = ByteArray(payloadLength)
        input.readFully(payload)
        return ProtocolFrame(type, flags, timestampUs, sequence, payload)
    }
}
