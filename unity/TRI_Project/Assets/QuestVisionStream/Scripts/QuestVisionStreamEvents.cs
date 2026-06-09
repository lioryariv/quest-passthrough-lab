using UnityEngine;

using UnityEngine.Events;

namespace QuestVisionStream
{
    public class QuestVisionStreamEvents : MonoBehaviour
    {
        public static string LastEventMessage { get; private set; } = "No QuestVisionStream events yet";

        public UnityEvent onConnectionStarted;
        public UnityEvent onConnectionClosed;
        public UnityEvent onVideoStreamStarted;
        public UnityEvent<string> onDetectionsJson;

        public void OnPeerConnectionStarted(string _)
        {
            LastEventMessage = "Peer connection started";
            Debug.Log("QuestVisionStreamEvents: Peer connection started");
            onConnectionStarted?.Invoke();
        }

        public void OnPeerConnectionClosed(string _)
        {
            LastEventMessage = "Peer connection closed";
            Debug.LogWarning("QuestVisionStreamEvents: Peer connection closed");
            onConnectionClosed?.Invoke();
        }

        public void OnVideoStarted(string _)
        {
            LastEventMessage = "Video stream started";
            Debug.Log("QuestVisionStreamEvents: Video stream started");
            onVideoStreamStarted?.Invoke();
        }

        public void OnDetections(string json)
        {
            LastEventMessage = $"Detections received ({json?.Length ?? 0} chars)";
            Debug.Log($"QuestVisionStreamEvents: detections payload received ({json?.Length ?? 0} chars)");
            onDetectionsJson?.Invoke(json);
        }
    } 
}


