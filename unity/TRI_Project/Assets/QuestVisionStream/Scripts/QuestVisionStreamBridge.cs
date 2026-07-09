using System;
using UnityEngine;

namespace QuestVisionStream
{
    public static class QuestVisionStreamBridge
    {
        private static readonly AndroidJavaObject Plugin;

        static QuestVisionStreamBridge()
        {
            try
            {
                Debug.Log("QuestVisionStreamBridge: acquiring Unity activity");
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                Debug.Log($"QuestVisionStreamBridge: activity acquired = {activity != null}");
                Plugin = new AndroidJavaObject(
                    "com.questvisionstream.QuestVisionStreamManager",
                    activity
                );
                Debug.Log($"QuestVisionStreamBridge initialized: plugin created = {Plugin != null}");
            }
            catch (Exception e)
            {
                Debug.LogError("QuestVisionStreamBridge init failed: " + e);
            }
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
            if (Plugin == null)
            {
                Debug.LogError($"QuestVisionStreamBridge: plugin unavailable, cannot call {methodName}");
                return;
            }

            try
            {
                Debug.Log($"QuestVisionStreamBridge: calling {methodName}");
                Plugin.Call(methodName, args);
            }
            catch (Exception e)
            {
                Debug.LogError($"QuestVisionStreamBridge: {methodName} failed: {e}");
            }
        }

        private static T CallPluginWithResult<T>(string methodName, params object[] args)
        {
            if (Plugin == null)
            {
                Debug.LogError($"QuestVisionStreamBridge: plugin unavailable, cannot call {methodName}");
                return default;
            }

            try
            {
                return Plugin.Call<T>(methodName, args);
            }
            catch (Exception e)
            {
                Debug.LogError($"QuestVisionStreamBridge: {methodName} failed: {e}");
                return default;
            }
        }
    }   
}
