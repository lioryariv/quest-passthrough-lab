package com.questvisionstream

import android.app.Activity
import android.util.Log
import org.json.JSONObject
import org.webrtc.*
import com.questvisionstream.capture.PixelDataVideoCapturer
import com.questvisionstream.signaling.SignalingClient
import com.questvisionstream.util.EglUtils
import com.questvisionstream.util.PeerConnectionFactoryProvider
import com.questvisionstream.util.SignalMessages
import com.questvisionstream.util.UnityBridge
import com.questvisionstream.util.Channels
import com.questvisionstream.util.PluginConfig
import java.nio.ByteBuffer.wrap
import java.util.ArrayList

class QuestVisionStreamManager(private val activity: Activity) {
    private lateinit var peerConnectionFactory: PeerConnectionFactory
    private var peerConnection: PeerConnection? = null
    private var videoTrack: VideoTrack? = null
    private var signalingClient: SignalingClient? = null
    private var eglBase: EglBase? = null
    private var pixelDataCapturer: PixelDataVideoCapturer? = null
    private var usePixelDataMethod = false
    private var iceServers: MutableList<PeerConnection.IceServer> = mutableListOf()
    private var dataChannel: DataChannel? = null
    private val dataChannelByLabel: MutableMap<String, DataChannel> = mutableMapOf()
    private var config: PluginConfig = PluginConfig()
    private var remoteVideoTrackPresent = false
    private val remoteVideoFrameLock = Any()
    private var latestRemoteVideoFrameData: ByteArray? = null
    private var latestRemoteVideoWidth = 0
    private var latestRemoteVideoHeight = 0
    private var latestRemoteVideoRotation = 0
    private var latestRemoteVideoFrameIndex: Long = -1
    private var latestRemoteVideoTimestampNs: Long = 0L
    private var remoteVideoFrameCounter: Long = 0
    private var remoteVideoTrackSink: VideoSink? = null
    private var latestRemoteVideoBufferKind = "unknown"
    private var latestRemoteVideoBufferClass = "unknown"
    private var latestRemoteVideoTextureId = -1
    private var latestRemoteVideoTextureType = "none"
    private var hasReportedRemoteFrame = false
    private var remoteTrackRestartCount = 0
    private var lastRemoteTrackWidth = 0
    private var lastRemoteTrackHeight = 0
    private var remoteResolutionChangeCount = 0
    private var remoteBadFrameCount = 0
    private var firstFrameAfterReconnect = false
    private var firstFrameAfterTrackRestart = false
    private var firstFrameAfterResolutionChange = false
    private val dataChannelFrameLock = Any()
    private var latestDataChannelFrameData: ByteArray? = null
    private var latestDataChannelFrameWidth = 0
    private var latestDataChannelFrameHeight = 0
    private var latestDataChannelFrameMime = ""
    private var latestDataChannelFrameIndex: Long = -1
    private var latestDataChannelFrameByteCount = 0
    private var pendingBinaryFrameWidth = 0
    private var pendingBinaryFrameHeight = 0
    private var pendingBinaryFrameMime = ""
    private var pendingBinaryFrameIndex: Long = -1

    private var unityCallbackGameObject: String = "QuestVisionStreamReceiver"
    private var unityCallbackMethod: String = "OnDetections"

    init {
        try {
            System.loadLibrary("jingle_peerconnection_so")
            Log.i(TAG, "WebRTC native library loaded successfully")
        } catch (e: UnsatisfiedLinkError) {
            Log.e(TAG, "Failed to load WebRTC library: ${e.message}")
        }
        initPeerConnectionFactory()
    }

    private fun initPeerConnectionFactory() {
        eglBase = EglUtils.eglBase
        peerConnectionFactory = PeerConnectionFactoryProvider.create(activity, eglBase!!)
        Log.i(TAG, "PeerConnectionFactory initialized")
    }

    fun setIceServers(servers: List<String>) {
        iceServers.clear()
        for (url in servers) {
            iceServers.add(PeerConnection.IceServer.builder(url).createIceServer())
            Log.i(TAG, "ICE server added: $url")
        }
    }

    fun addTurnServer(url: String, username: String, credential: String) {
        try {
            val server = PeerConnection.IceServer
                .builder(url)
                .setUsername(username)
                .setPassword(credential)
                .createIceServer()
            iceServers.add(server)
            Log.i(TAG, "TURN server added: $url (u=${username.take(4)}**)")
        } catch (e: Exception) {
            Log.e(TAG, "Failed to add TURN server: $url", e)
        }
    }

    // Configure Unity message target (GameObject and method)
    fun setUnityMessageTarget(gameObjectName: String, methodName: String) {
        unityCallbackGameObject = gameObjectName
        unityCallbackMethod = methodName
        Log.i(TAG, "Unity message target set to $unityCallbackGameObject.$unityCallbackMethod")
        UnityBridge.send(unityCallbackGameObject, unityCallbackMethod, """{"type":"remote_video_track","state":"bridge-ready"}""")
    }

    fun connectToSignalingServer(url: String) {
        Log.i(TAG, "Connecting to signaling server: $url")
        signalingClient = SignalingClient(url) { msg ->
            Log.i(TAG, "Received signal: $msg")
            handleRemoteMessage(msg)
        }
        signalingClient?.connect()
    }

    fun setExternalTexture(texPtr: Long, width: Int, height: Int) {
        Log.i(TAG, "Setting external texture $width x $height, texPtr: $texPtr")
        if (texPtr == 0L) {
            startPixelDataCapture(width, height)
        } else {
            Log.w(TAG, "Texture pointer method not fully implemented; falling back to pixel data method")
            startPixelDataCapture(width, height)
        }
        createPeerConnection(videoTrack!!)
    }

    fun setTargetFps(fps: Int) {
        config = config.copy(targetFps = fps)
        pixelDataCapturer?.setTargetFps(fps)
    }

    fun setDesiredResolution(width: Int, height: Int) {
        config = config.copy(desiredWidth = width, desiredHeight = height)
        // Capture restart is not automatic to avoid renegotiation surprises.
        // Unity should call setExternalTexture again if it wants to apply size change.
    }
    
    fun updateFrameData(pixelData: ByteArray, width: Int, height: Int) {
        if (usePixelDataMethod && pixelDataCapturer != null) {
            pixelDataCapturer?.updateFrame(pixelData, width, height)
        } else {
            Log.w(TAG, "updateFrameData called but pixel data method not active")
        }
    }
    
    fun updateFrameDataYUV(yData: ByteArray, uData: ByteArray, vData: ByteArray, width: Int, height: Int) {
        if (usePixelDataMethod && pixelDataCapturer != null) {
            pixelDataCapturer?.updateFrameYUV(yData, uData, vData, width, height)
            Log.d(TAG, "Received YUV data: Y=${yData.size}, U=${uData.size}, V=${vData.size}")
        } else {
            Log.w(TAG, "updateFrameDataYUV called but pixel data method not active")
        }
    }

    private fun createPeerConnection(videoTrack: VideoTrack) {
        val config = buildRtcConfig()
        Log.i(TAG, "Creating PeerConnection with ${iceServers.size} ICE servers...")
        remoteVideoTrackPresent = false
        peerConnection = peerConnectionFactory.createPeerConnection(config, object : PeerConnection.Observer {
            override fun onIceCandidate(candidate: IceCandidate) {
                Log.i(TAG, "Sending ICE candidate")
                sendSignal(SignalMessages.candidate(candidate))
            }

            override fun onIceGatheringChange(newState: PeerConnection.IceGatheringState) {
                Log.i(TAG, "ICE gathering state changed: $newState")
            }

            override fun onConnectionChange(newState: PeerConnection.PeerConnectionState) {
                Log.i(TAG, "PeerConnection state: $newState")
                if (newState == PeerConnection.PeerConnectionState.CONNECTED) {
                    firstFrameAfterReconnect = true
                    UnityBridge.send(unityCallbackGameObject, "OnPeerConnectionStarted", "")
                }
                if (newState == PeerConnection.PeerConnectionState.CLOSED || newState == PeerConnection.PeerConnectionState.FAILED || newState == PeerConnection.PeerConnectionState.DISCONNECTED) {
                    UnityBridge.send(unityCallbackGameObject, "OnPeerConnectionClosed", "")
                    if (remoteVideoTrackPresent) {
                        remoteVideoTrackPresent = false
                        detachRemoteVideoSink()
                        UnityBridge.send(unityCallbackGameObject, unityCallbackMethod, """{"type":"remote_video_track","state":"absent"}""")
                    }
                }
            }

            override fun onIceConnectionChange(newState: PeerConnection.IceConnectionState) {
                Log.i(TAG, "ICE connection state: $newState")
            }

            override fun onRenegotiationNeeded() {
                Log.i(TAG, "Renegotiation needed")
            }

            override fun onSignalingChange(newState: PeerConnection.SignalingState) {
                Log.i(TAG, "Signaling state: $newState")
            }

            override fun onTrack(transceiver: RtpTransceiver) {
                val track = transceiver.receiver.track()
                val kind = track?.kind()
                Log.i(TAG, "Remote track added: $kind")
                if (kind == "video") {
                    remoteVideoTrackPresent = true
                    hasReportedRemoteFrame = false
                    remoteTrackRestartCount += 1
                    firstFrameAfterTrackRestart = true
                    attachRemoteVideoSink(track as? VideoTrack)
                    UnityBridge.send(unityCallbackGameObject, unityCallbackMethod, """{"type":"remote_video_track","state":"present"}""")
                }
            }

            override fun onDataChannel(channel: DataChannel) {
                Log.i(TAG, "DataChannel opened: ${channel.label()}")
                registerDataChannel(channel)
            }

            override fun onAddStream(stream: MediaStream) {}
            override fun onRemoveStream(stream: MediaStream) {}
            override fun onIceCandidatesRemoved(p0: Array<IceCandidate>) {}
            override fun onStandardizedIceConnectionChange(newState: PeerConnection.IceConnectionState) {}
            override fun onIceConnectionReceivingChange(p0: Boolean) {}
        })

        val outboundSender = peerConnection?.addTrack(videoTrack, listOf(STREAM_ID))
        Log.i(TAG, "Video track added to PeerConnection")
        configureOutboundVideoSender(outboundSender)
        preferH264ForVideoTransceivers()

        val returnVideoInit = RtpTransceiver.RtpTransceiverInit(
            RtpTransceiver.RtpTransceiverDirection.RECV_ONLY
        )
        peerConnection?.addTransceiver(MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO, returnVideoInit)
        preferH264ForVideoTransceivers()
        UnityBridge.send(unityCallbackGameObject, unityCallbackMethod, """{"type":"remote_video_track","state":"requested"}""")
        Log.i(TAG, "Return video transceiver requested (recvonly)")

        // Create data channel proactively as offerer so server can receive it
        createDataChannel()
        createOffer()
    }

    private fun createOffer() {
        val mediaConstraints = MediaConstraints()
        Log.i(TAG, "Creating WebRTC offer...")
        peerConnection?.createOffer(object : SdpObserver {
            override fun onCreateSuccess(desc: SessionDescription) {
                Log.i(TAG, "Offer created successfully")
                peerConnection?.setLocalDescription(this, desc)
                sendSignal(SignalMessages.offer(desc.description))
                Log.i(TAG, "Offer sent to signaling server")
            }

            override fun onCreateFailure(error: String) {
                Log.e(TAG, "Offer creation failed: $error")
            }

            override fun onSetSuccess() {
                Log.i(TAG, "Local description set successfully")
            }

            override fun onSetFailure(error: String) {
                Log.e(TAG, "SetLocalDescription failed: $error")
            }
        }, mediaConstraints)
    }

    private fun handleRemoteMessage(message: String) {
        val json = JSONObject(message)
        when (json.getString("type")) {
            "answer" -> handleAnswer(json)
            "candidate" -> handleCandidate(json)
        }
    }

    private fun handleAnswer(json: JSONObject) {
        val sdp = SessionDescription(SessionDescription.Type.ANSWER, json.getString("sdp"))
        Log.i(TAG, "Received answer from server")
        peerConnection?.setRemoteDescription(object : SdpObserver {
            override fun onSetSuccess() { Log.i(TAG, "Remote answer applied") }
            override fun onSetFailure(error: String) { Log.e(TAG, "SetRemoteDescription failed: $error") }
            override fun onCreateSuccess(p0: SessionDescription?) {}
            override fun onCreateFailure(p0: String?) {}
        }, sdp)
    }

    private fun handleCandidate(json: JSONObject) {
        Log.i(TAG, "Received ICE candidate from server")
        val candidate = IceCandidate(
            json.getString("sdpMid"),
            json.getInt("sdpMLineIndex"),
            json.getString("candidate")
        )
        peerConnection?.addIceCandidate(candidate)
    }

    fun getLatestRemoteVideoFrameInfo(): String {
        synchronized(remoteVideoFrameLock) {
            return JSONObject().apply {
                put("frame", latestRemoteVideoFrameIndex)
                put("width", latestRemoteVideoWidth)
                put("height", latestRemoteVideoHeight)
                put("rotation", latestRemoteVideoRotation)
                put("timestampNs", latestRemoteVideoTimestampNs)
                put("hasFrame", latestRemoteVideoFrameData != null)
                put("format", "rgba")
                put("byteCount", latestRemoteVideoFrameData?.size ?: 0)
                put("bufferKind", latestRemoteVideoBufferKind)
                put("bufferClass", latestRemoteVideoBufferClass)
                put("textureId", latestRemoteVideoTextureId)
                put("textureType", latestRemoteVideoTextureType)
                put("badFrameCount", remoteBadFrameCount)
                put("resolutionChangeCount", remoteResolutionChangeCount)
                put("trackRestartCount", remoteTrackRestartCount)
                put("firstFrameAfterReconnect", firstFrameAfterReconnect)
                put("firstFrameAfterTrackRestart", firstFrameAfterTrackRestart)
                put("firstFrameAfterResolutionChange", firstFrameAfterResolutionChange)
            }.toString()
        }
    }

    fun getCaptureDiagnosticsJson(): String {
        val capturer = pixelDataCapturer
        return JSONObject().apply {
            put("expectedWidth", capturer?.getExpectedWidth() ?: 0)
            put("expectedHeight", capturer?.getExpectedHeight() ?: 0)
            put("lastAcceptedWidth", capturer?.getLastAcceptedWidth() ?: 0)
            put("lastAcceptedHeight", capturer?.getLastAcceptedHeight() ?: 0)
            put("rejectedFrameCount", capturer?.getRejectedFrameCount() ?: 0L)
        }.toString()
    }

    fun consumeLatestRemoteVideoFrameRgba(): ByteArray? {
        synchronized(remoteVideoFrameLock) {
            return latestRemoteVideoFrameData
        }
    }

    fun getLatestDataChannelFrameInfo(): String {
        synchronized(dataChannelFrameLock) {
            return JSONObject().apply {
                put("frame", latestDataChannelFrameIndex)
                put("width", latestDataChannelFrameWidth)
                put("height", latestDataChannelFrameHeight)
                put("mime", latestDataChannelFrameMime)
                put("byteCount", latestDataChannelFrameByteCount)
                put("hasFrame", latestDataChannelFrameData != null)
            }.toString()
        }
    }

    fun consumeLatestDataChannelFrameBytes(): ByteArray? {
        synchronized(dataChannelFrameLock) {
            return latestDataChannelFrameData
        }
    }

    // Create and register a data channel for detections
    private fun createDataChannel() {
        if (peerConnection == null) return
        if (dataChannel != null) return
        val init = DataChannel.Init()
        dataChannel = peerConnection!!.createDataChannel(Channels.DETECTIONS, init)
        Log.i(TAG, "Created DataChannel 'detections' as offerer")
        registerDataChannel(dataChannel!!)
    }

    fun createCustomDataChannel(name: String) {
        if (peerConnection == null) return
        if (name.isBlank()) return
        val init = DataChannel.Init()
        val ch = peerConnection!!.createDataChannel(name, init)
        Log.i(TAG, "Created DataChannel '$name'")
        registerDataChannel(ch)
    }

    private fun registerDataChannel(channel: DataChannel) {
        dataChannel = channel
        dataChannelByLabel[channel.label()] = channel
        channel.registerObserver(object : DataChannel.Observer {
            override fun onBufferedAmountChange(previousAmount: Long) {
                // No-op
            }

            override fun onStateChange() { }

            override fun onMessage(buffer: DataChannel.Buffer) {
                try {
                    if (!buffer.binary) {
                        val data = ByteArray(buffer.data.remaining())
                        buffer.data.get(data)
                        val message = String(data, Charsets.UTF_8)
                        tryHandleBinaryFrameMetadata(message)
                        Log.d(TAG, "DataChannel message: ${message.take(128)}...")
                        activity.runOnUiThread {
                            UnityBridge.send(unityCallbackGameObject, unityCallbackMethod, message)
                        }
                    } else {
                        tryHandleBinaryFramePayload(buffer)
                    }
                } catch (e: Exception) {
                    // ignore
                }
            }
        })
    }

    private fun tryHandleBinaryFrameMetadata(message: String) {
        try {
            val json = JSONObject(message)
            if (json.optString("type") != "video_frame_binary_meta") {
                return
            }

            synchronized(dataChannelFrameLock) {
                pendingBinaryFrameWidth = json.optInt("width", 0)
                pendingBinaryFrameHeight = json.optInt("height", 0)
                pendingBinaryFrameMime = json.optString("mime", "")
                pendingBinaryFrameIndex = json.optLong("frame", -1L)
            }
        } catch (_: Exception) {
        }
    }

    private fun tryHandleBinaryFramePayload(buffer: DataChannel.Buffer) {
        val bytes = ByteArray(buffer.data.remaining())
        buffer.data.get(bytes)

        synchronized(dataChannelFrameLock) {
            if (pendingBinaryFrameWidth <= 0 || pendingBinaryFrameHeight <= 0) {
                Log.w(TAG, "Binary frame payload arrived without pending metadata")
                return
            }

            latestDataChannelFrameData = bytes
            latestDataChannelFrameWidth = pendingBinaryFrameWidth
            latestDataChannelFrameHeight = pendingBinaryFrameHeight
            latestDataChannelFrameMime = pendingBinaryFrameMime
            latestDataChannelFrameIndex = pendingBinaryFrameIndex
            latestDataChannelFrameByteCount = bytes.size
        }

        Log.d(
            TAG,
            "Stored binary data-channel frame ${pendingBinaryFrameWidth}x${pendingBinaryFrameHeight} bytes=${bytes.size} frame=$pendingBinaryFrameIndex"
        )
    }

    // Allow Unity to send a message over data channel if needed
    fun sendDataChannelMessage(message: String) {
        try {
            val channel = dataChannel
            if (channel == null || channel.state() != DataChannel.State.OPEN) {
                Log.w(TAG, "DataChannel not open; cannot send")
                return
            }
            val buffer = DataChannel.Buffer(wrap(message.toByteArray(Charsets.UTF_8)), false)
            channel.send(buffer)
            Log.d(TAG, "Sent DataChannel message (${message.length} bytes)")
        } catch (e: Exception) {
            Log.e(TAG, "Failed to send DataChannel message", e)
        }
    }

    fun sendDataChannelMessageOn(name: String, message: String) {
        val dc = dataChannelByLabel[name]
        if (dc != null && dc.state() == DataChannel.State.OPEN) {
            val buffer = DataChannel.Buffer(wrap(message.toByteArray(Charsets.UTF_8)), false)
            dc.send(buffer)
            return
        }
        Log.w(TAG, "Channel '$name' not open; cannot send")
    }

    private fun startPixelDataCapture(width: Int, height: Int) {
        usePixelDataMethod = true
        val source = peerConnectionFactory.createVideoSource(false)
        pixelDataCapturer = PixelDataVideoCapturer(width, height, config.targetFps)
        pixelDataCapturer?.initializePixelCapture(activity, source.capturerObserver)
        pixelDataCapturer?.startCapture(width, height, config.targetFps)
        Log.i(TAG, "Pixel data capturer started")
        videoTrack = peerConnectionFactory.createVideoTrack(TRACK_ID, source)
    }

    private fun buildRtcConfig(): PeerConnection.RTCConfiguration =
        PeerConnection.RTCConfiguration(iceServers).apply {
            sdpSemantics = PeerConnection.SdpSemantics.UNIFIED_PLAN
            enableCpuOveruseDetection = false
            suspendBelowMinBitrate = false
            enableDscp = true
        }

    private fun configureOutboundVideoSender(sender: RtpSender?) {
        if (sender == null) {
            Log.w(TAG, "No outbound sender available for quality tuning")
            return
        }

        try {
            val parameters = sender.parameters ?: run {
                Log.w(TAG, "Outbound sender parameters were null")
                return
            }
            parameters.degradationPreference = RtpParameters.DegradationPreference.MAINTAIN_RESOLUTION

            val encodings = parameters.encodings
            if (encodings == null || encodings.isEmpty()) {
                Log.w(TAG, "Outbound sender encodings were empty")
                return
            }

            for (encoding in encodings) {
                encoding.active = true
                encoding.maxBitrateBps = config.outboundMaxBitrateBps
                encoding.minBitrateBps = config.outboundMinBitrateBps
                encoding.maxFramerate = config.targetFps
                encoding.scaleResolutionDownBy = 1.0
                encoding.bitratePriority = 5.0
            }

            val applied = sender.setParameters(parameters)
            Log.i(
                TAG,
                "Applied outbound quality profile: success=$applied " +
                    "minBitrate=${config.outboundMinBitrateBps} maxBitrate=${config.outboundMaxBitrateBps} " +
                    "targetFps=${config.targetFps} degradation=${parameters.degradationPreference}"
            )
        } catch (e: Exception) {
            Log.e(TAG, "Failed to apply outbound quality profile", e)
        }
    }

    private fun preferH264ForVideoTransceivers() {
        val pc = peerConnection ?: return
        try {
            val capabilities = peerConnectionFactory.getRtpSenderCapabilities(MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO)
            val h264Codecs = capabilities.codecs.filter { codec ->
                codec.mimeType.equals("video/H264", ignoreCase = true)
            }
            if (h264Codecs.isEmpty()) {
                Log.w(TAG, "No H264 sender capabilities found")
                return
            }

            val preferred = ArrayList<RtpCapabilities.CodecCapability>()
            preferred.addAll(h264Codecs)
            preferred.addAll(capabilities.codecs.filterNot { codec ->
                codec.mimeType.equals("video/H264", ignoreCase = true)
            })

            pc.transceivers
                .filter { it.mediaType == MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO }
                .forEach { transceiver ->
                    transceiver.setCodecPreferences(preferred)
                }

            Log.i(TAG, "Applied H264 codec preference to ${pc.transceivers.count { it.mediaType == MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO }} video transceivers")
        } catch (e: Exception) {
            Log.e(TAG, "Failed to apply H264 codec preference", e)
        }
    }

    private fun attachRemoteVideoSink(track: VideoTrack?) {
        if (track == null) {
            Log.w(TAG, "Remote video track was null; cannot attach sink")
            return
        }

        detachRemoteVideoSink()
        val sink = VideoSink { frame ->
            onRemoteVideoFrame(frame)
        }
        track.addSink(sink)
        remoteVideoTrackSink = sink
        Log.i(TAG, "Attached remote video sink")
        UnityBridge.send(unityCallbackGameObject, unityCallbackMethod, """{"type":"remote_video_track","state":"sink-attached"}""")
    }

    private fun detachRemoteVideoSink() {
        val sink = remoteVideoTrackSink ?: return
        val track = peerConnection?.transceivers
            ?.firstOrNull { it.receiver.track()?.kind() == "video" }
            ?.receiver
            ?.track() as? VideoTrack
        if (track != null) {
            try {
                track.removeSink(sink)
            } catch (_: Exception) { }
        }
        remoteVideoTrackSink = null
    }

    private fun onRemoteVideoFrame(frame: VideoFrame) {
        val buffer = frame.buffer
        if (buffer is VideoFrame.TextureBuffer) {
            latestRemoteVideoBufferKind = "texture"
            latestRemoteVideoBufferClass = buffer.javaClass.name ?: "texture"
            latestRemoteVideoTextureId = buffer.textureId
            latestRemoteVideoTextureType = buffer.type.toString()
        } else {
            latestRemoteVideoBufferKind = buffer.javaClass.simpleName ?: "buffer"
            latestRemoteVideoBufferClass = buffer.javaClass.name ?: latestRemoteVideoBufferKind
            latestRemoteVideoTextureId = -1
            latestRemoteVideoTextureType = "none"
        }

        val i420 = frame.buffer.toI420() ?: return
        try {
            val width = i420.width
            val height = i420.height
            val uvWidth = (width + 1) / 2
            val uvHeight = (height + 1) / 2
            val rgba = ByteArray(width * height * 4)
            val expectedByteCount = width * height * 4
            val dataY = i420.dataY
            val dataU = i420.dataU
            val dataV = i420.dataV

            if (lastRemoteTrackWidth > 0 && lastRemoteTrackHeight > 0 &&
                (lastRemoteTrackWidth != width || lastRemoteTrackHeight != height)
            ) {
                remoteResolutionChangeCount += 1
                firstFrameAfterResolutionChange = true
                Log.e(TAG, "Remote benchmark drift detected: previous=${lastRemoteTrackWidth}x${lastRemoteTrackHeight} current=${width}x${height} changes=$remoteResolutionChangeCount")
            }
            lastRemoteTrackWidth = width
            lastRemoteTrackHeight = height

            for (row in 0 until height) {
                val yRow = row * i420.strideY
                val uvRow = (row / 2) * i420.strideU
                val flippedRow = height - 1 - row
                val rgbaRow = flippedRow * width * 4
                for (col in 0 until width) {
                    val yValue = dataY.get(yRow + col).toInt() and 0xFF
                    val uvIndex = uvRow + (col / 2)
                    val uValue = dataU.get(uvIndex).toInt() and 0xFF
                    val vValue = dataV.get(uvIndex).toInt() and 0xFF

                    val c = maxOf(0, yValue - 16)
                    val d = uValue - 128
                    val e = vValue - 128

                    val r = ((298 * c + 409 * e + 128) shr 8).coerceIn(0, 255)
                    val g = ((298 * c - 100 * d - 208 * e + 128) shr 8).coerceIn(0, 255)
                    val b = ((298 * c + 516 * d + 128) shr 8).coerceIn(0, 255)

                    val rgbaOffset = rgbaRow + col * 4
                    rgba[rgbaOffset] = r.toByte()
                    rgba[rgbaOffset + 1] = g.toByte()
                    rgba[rgbaOffset + 2] = b.toByte()
                    rgba[rgbaOffset + 3] = 0xFF.toByte()
                }
            }

            synchronized(remoteVideoFrameLock) {
                latestRemoteVideoFrameData = rgba
                latestRemoteVideoWidth = width
                latestRemoteVideoHeight = height
                latestRemoteVideoRotation = frame.rotation
                latestRemoteVideoTimestampNs = frame.timestampNs
                remoteVideoFrameCounter += 1
                latestRemoteVideoFrameIndex = remoteVideoFrameCounter
            }

            if (rgba.size != expectedByteCount) {
                remoteBadFrameCount += 1
                Log.e(TAG, "Remote bad frame byte count mismatch: actual=${rgba.size} expected=$expectedByteCount badFrames=$remoteBadFrameCount")
            }

            if (!hasReportedRemoteFrame) {
                hasReportedRemoteFrame = true
                UnityBridge.send(
                    unityCallbackGameObject,
                    unityCallbackMethod,
                    """{"type":"remote_video_track","state":"frame-seen","width":$width,"height":$height}"""
                )
            }

            if (firstFrameAfterReconnect || firstFrameAfterTrackRestart || firstFrameAfterResolutionChange) {
                Log.i(
                    TAG,
                    "Remote frame lifecycle: reconnect=$firstFrameAfterReconnect trackRestart=$firstFrameAfterTrackRestart resolutionChange=$firstFrameAfterResolutionChange width=$width height=$height"
                )
                firstFrameAfterReconnect = false
                firstFrameAfterTrackRestart = false
                firstFrameAfterResolutionChange = false
            }
        } catch (e: Exception) {
            Log.e(TAG, "Failed to copy remote video frame", e)
            remoteBadFrameCount += 1
            UnityBridge.send(unityCallbackGameObject, unityCallbackMethod, """{"type":"remote_video_track","state":"frame-copy-failed","message":"${e.javaClass.simpleName}"}""")
        } finally {
            i420.release()
        }
    }

    private fun sendSignal(payload: JSONObject) {
        signalingClient?.send(payload.toString())
    }
    
    private companion object {
        const val TAG = "QuestVisionStreamPlugin"
        const val TRACK_ID = "ARDAMSv0"
        const val STREAM_ID = "ARDAMS"
    }
}
