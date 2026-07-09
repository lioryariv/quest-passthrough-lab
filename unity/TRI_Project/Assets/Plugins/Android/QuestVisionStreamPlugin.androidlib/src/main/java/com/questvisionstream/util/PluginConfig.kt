package com.questvisionstream.util

data class PluginConfig(
	val targetFps: Int = 30,
	val desiredWidth: Int? = null,
	val desiredHeight: Int? = null,
	val outboundMinBitrateBps: Int = 8_000_000,
	val outboundMaxBitrateBps: Int = 25_000_000
)

