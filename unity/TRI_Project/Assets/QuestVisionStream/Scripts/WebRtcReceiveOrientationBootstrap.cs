using Unity.WebRTC;
using UnityEngine;

namespace QuestVisionStream
{
    /// <summary>
    /// Configures Unity.WebRTC before any scene component can negotiate a remote track.
    /// Unity creates each receive renderer with this value only once, at track creation.
    /// </summary>
    internal static class WebRtcReceiveOrientationBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ConfigureReceiveOrientation()
        {
            // The server flips outgoing return frames before encoding. Setting this false
            // at app startup ensures Unity.WebRTC renders that orientation unchanged.
            VideoStreamTrack.NeedReceivedVideoFlipVertically = false;
        }
    }
}
