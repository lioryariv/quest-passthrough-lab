using System;
using System.Collections.Generic;
using UnityEngine;

namespace QuestVisionStream
{
    public static class QuestVisionStreamBridge
    {
        private static AndroidJavaObject _plugin;
        private static float _lastInitAttemptRealtime;
        private static float _lastUnavailableLogRealtime;
        private static string _lastInitFailure;
        private static readonly HashSet<string> UnsupportedMethods = new HashSet<string>();

        private static bool EnsurePlugin()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_plugin != null)
            {
                return true;
            }

            var now = Time.realtimeSinceStartup;
            if (_lastInitAttemptRealtime > 0f && (now - _lastInitAttemptRealtime) < 0.5f)
            {
                return false;
            }

            _lastInitAttemptRealtime = now;

            try
            {
                Debug.Log("QuestVisionStreamBridge: acquiring Unity activity");
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                Debug.Log($"QuestVisionStreamBridge: activity acquired = {activity != null}");

                if (activity == null)
                {
                    _lastInitFailure = "UnityPlayer.currentActivity was null";
                    return false;
                }

                _plugin = new AndroidJavaObject(
                    "com.questvisionstream.QuestVisionStreamManager",
                    activity
                );
                _lastInitFailure = null;
                Debug.Log($"QuestVisionStreamBridge initialized: plugin created = {_plugin != null}");
                return _plugin != null;
            }
            catch (Exception e)
            {
                _lastInitFailure = e.ToString();
                Debug.LogError("QuestVisionStreamBridge init failed: " + e);
                _plugin = null;
                return false;
            }
#else
            return false;
#endif
        }

        public static void ConnectToSignalingServer(string url)
        {
            CallPlugin("connectToSignalingServer", url);
        }

        public static void SetExternalTexture(IntPtr texPtr, int width, int height)
        {
            CallPlugin("setExternalTexture", (long)texPtr, width, height);
        }

        public static void SetTargetFps(int fps)
        {
            CallPlugin("setTargetFps", fps);
        }

        public static void SetDesiredResolution(int width, int height)
        {
            CallPlugin("setDesiredResolution", width, height);
        }

        public static void CreateOffer()
        {
            CallPlugin("createOffer");
        }

        public static void SetIceServers(string[] iceServers)
        {
            var javaList = new AndroidJavaObject("java.util.ArrayList");
            foreach (var s in iceServers)
            {
                javaList.Call<bool>("add", s);
            }
            CallPlugin("setIceServers", javaList);
        }

        public static void UpdateFrameData(byte[] pixelData, int width, int height)
        {
            CallPlugin("updateFrameData", pixelData, width, height);
        }
        
        public static void UpdateFrameDataYuv(byte[] yData, byte[] uData, byte[] vData, int width, int height)
        {
            CallPlugin("updateFrameDataYUV", yData, uData, vData, width, height);
        }

        public static void SetUnityMessageTarget(string gameObjectName, string methodName)
        {
            CallPlugin("setUnityMessageTarget", gameObjectName, methodName);
        }

        public static void SendDataChannelMessage(string message)
        {
            CallPlugin("sendDataChannelMessage", message);
        }

        public static void CreateCustomDataChannel(string name)
        {
            CallPlugin("createCustomDataChannel", name);
        }

        public static void SendDataChannelMessageOn(string channel, string message)
        {
            CallPlugin("sendDataChannelMessageOn", channel, message);
        }

        public static void AddTurnServer(string turnServerUrl, string turnUsername, string turnCredential)
        {
            CallPlugin("addTurnServer", turnServerUrl, turnUsername, turnCredential);
        }

        public static string GetLatestRemoteVideoFrameInfo()
        {
            return CallPluginWithResult<string>("getLatestRemoteVideoFrameInfo") ?? string.Empty;
        }

        public static byte[] ConsumeLatestRemoteVideoFrameRgba()
        {
            return CallPluginWithResult<byte[]>("consumeLatestRemoteVideoFrameRgba");
        }

        public static string GetLatestDataChannelFrameInfo()
        {
            return CallPluginWithResult<string>("getLatestDataChannelFrameInfo") ?? string.Empty;
        }

        public static byte[] ConsumeLatestDataChannelFrameBytes()
        {
            return CallPluginWithResult<byte[]>("consumeLatestDataChannelFrameBytes");
        }

        public static bool HasRemoteVideoTrack()
        {
            return CallPluginWithResult<bool>("hasRemoteVideoTrack");
        }

        public static long GetRemoteVideoFrameCount()
        {
            return CallPluginWithResult<long>("getRemoteVideoFrameCount");
        }

        public static int GetRemoteVideoFrameWidth()
        {
            return CallPluginWithResult<int>("getRemoteVideoFrameWidth");
        }

        public static int GetRemoteVideoFrameHeight()
        {
            return CallPluginWithResult<int>("getRemoteVideoFrameHeight");
        }

        public static byte[] GetLatestRemoteVideoFrameRgba()
        {
            return CallPluginWithResult<byte[]>("getLatestRemoteVideoFrameRgba");
        }

        public static string GetCaptureDiagnosticsJson()
        {
            return CallPluginWithResult<string>("getCaptureDiagnosticsJson") ?? string.Empty;
        }

        private static void CallPlugin(string methodName, params object[] args)
        {
            if (UnsupportedMethods.Contains(methodName))
            {
                return;
            }

            if (!EnsurePlugin())
            {
                LogPluginUnavailable(methodName);
                return;
            }

            try
            {
                Debug.Log($"QuestVisionStreamBridge: calling {methodName}");
                _plugin.Call(methodName, args);
            }
            catch (Exception e)
            {
                if (HandleOptionalMethodFailure(methodName, e))
                {
                    return;
                }

                Debug.LogError($"QuestVisionStreamBridge: {methodName} failed: {e}");
                _plugin = null;
            }
        }

        private static T CallPluginWithResult<T>(string methodName, params object[] args)
        {
            if (UnsupportedMethods.Contains(methodName))
            {
                return default;
            }

            if (!EnsurePlugin())
            {
                LogPluginUnavailable(methodName);
                return default;
            }

            try
            {
                return _plugin.Call<T>(methodName, args);
            }
            catch (Exception e)
            {
                if (HandleOptionalMethodFailure(methodName, e))
                {
                    return default;
                }

                Debug.LogError($"QuestVisionStreamBridge: {methodName} failed: {e}");
                _plugin = null;
                return default;
            }
        }

        private static bool HandleOptionalMethodFailure(string methodName, Exception exception)
        {
            var message = exception?.ToString() ?? string.Empty;
            if (!message.Contains("NoSuchMethod", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (UnsupportedMethods.Add(methodName))
            {
                Debug.LogWarning($"QuestVisionStreamBridge: Android plugin does not expose optional method {methodName}; continuing without it.");
            }

            return true;
        }

        private static void LogPluginUnavailable(string methodName)
        {
            var now = Time.realtimeSinceStartup;
            if (_lastUnavailableLogRealtime > 0f && (now - _lastUnavailableLogRealtime) < 1f)
            {
                return;
            }

            _lastUnavailableLogRealtime = now;
            if (string.IsNullOrWhiteSpace(_lastInitFailure))
            {
                Debug.LogError($"QuestVisionStreamBridge: plugin unavailable, cannot call {methodName}");
            }
            else
            {
                Debug.LogError($"QuestVisionStreamBridge: plugin unavailable, cannot call {methodName}. Last init failure: {_lastInitFailure}");
            }
        }
    }   
}
