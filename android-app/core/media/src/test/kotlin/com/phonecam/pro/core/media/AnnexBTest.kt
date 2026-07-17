package com.phonecam.pro.core.media

import org.junit.Assert.assertArrayEquals
import org.junit.Test

class AnnexBTest {
    @Test
    fun `avcc length prefix is converted to annex b start code`() {
        val avcc = byteArrayOf(0, 0, 0, 3, 0x65, 1, 2)
        assertArrayEquals(byteArrayOf(0, 0, 0, 1, 0x65, 1, 2), AnnexB.normalize(avcc))
    }

    @Test
    fun `annex b sample is kept unchanged`() {
        val annexB = byteArrayOf(0, 0, 0, 1, 0x67, 1)
        assertArrayEquals(annexB, AnnexB.normalize(annexB))
    }
}
