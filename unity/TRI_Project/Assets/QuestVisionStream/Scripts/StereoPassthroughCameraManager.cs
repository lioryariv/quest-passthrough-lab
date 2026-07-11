using System.Collections;
using PassthroughCameraSamples;
using UnityEngine;

namespace QuestVisionStream
{
    public class StereoPassthroughCameraManager : MonoBehaviour
    {
        [SerializeField] private PassthroughCameraPermissions cameraPermissions;
        [SerializeField] private WebCamTextureManager primaryCameraManager;
        [SerializeField] private Vector2Int requestedResolution;
        [SerializeField] private bool startOnEnable = true;
        private WebCamTexture _leftTexture;
        private WebCamTexture _rightTexture;

        public WebCamTexture LeftTexture => GetTextureForEye(PassthroughCameraEye.Left);
        public WebCamTexture RightTexture => GetTextureForEye(PassthroughCameraEye.Right);
        public bool IsReady => IsTextureReady(LeftTexture) && IsTextureReady(RightTexture);
        public Vector2Int LeftResolution => DescribeResolution(LeftTexture);
        public Vector2Int RightResolution => DescribeResolution(RightTexture);

        private Coroutine _initializeCoroutine;
        private bool _askedForPermissions;

        private void Awake()
        {
            if (cameraPermissions == null)
            {
                cameraPermissions = GetComponent<PassthroughCameraPermissions>();
            }

            if (primaryCameraManager == null)
            {
                primaryCameraManager = FindFirstObjectByType<WebCamTextureManager>();
            }

            AskPermissionsIfNeeded();
        }

        private void OnEnable()
        {
            if (startOnEnable)
            {
                StartInitializationIfNeeded();
            }
        }

        private void Update()
        {
            if (!startOnEnable || IsReady)
            {
                return;
            }

            if (PassthroughCameraPermissions.HasCameraPermission == true)
            {
                StartInitializationIfNeeded();
            }
        }

        private void OnDisable()
        {
            StopCapture();
        }

        public WebCamTexture GetTextureForEye(PassthroughCameraEye eye)
        {
            var primaryTexture = GetPrimaryTextureForEye(eye);
            if (primaryTexture != null)
            {
                return primaryTexture;
            }

            return eye == PassthroughCameraEye.Left ? _leftTexture : _rightTexture;
        }

        public void EnsureStarted()
        {
            StartInitializationIfNeeded();
        }

        public void StopCapture()
        {
            if (_initializeCoroutine != null)
            {
                StopCoroutine(_initializeCoroutine);
                _initializeCoroutine = null;
            }

            StopAndDestroyTexture(ref _leftTexture);
            StopAndDestroyTexture(ref _rightTexture);
        }

        private void AskPermissionsIfNeeded()
        {
            if (_askedForPermissions || cameraPermissions == null)
            {
                return;
            }

            cameraPermissions.AskCameraPermissions();
            _askedForPermissions = true;
        }

        private void StartInitializationIfNeeded()
        {
            if (_initializeCoroutine != null || IsReady)
            {
                return;
            }

            AskPermissionsIfNeeded();
            _initializeCoroutine = StartCoroutine(InitializeStereoTextures());
        }

        private IEnumerator InitializeStereoTextures()
        {
            if (!PassthroughCameraUtils.IsSupported)
            {
                Debug.LogError("StereoPassthroughCameraManager: passthrough camera API is not supported on this device.");
                _initializeCoroutine = null;
                yield break;
            }

            while (PassthroughCameraPermissions.HasCameraPermission != true)
            {
                yield return null;
            }

            var passthroughLayer = FindFirstObjectByType<OVRPassthroughLayer>();
            if (passthroughLayer == null || !PassthroughCameraUtils.IsPassthroughEnabled())
            {
                Debug.LogError("StereoPassthroughCameraManager: passthrough must be enabled before starting stereo capture.");
                _initializeCoroutine = null;
                yield break;
            }

#if !UNITY_6000_OR_NEWER
            yield return new WaitForEndOfFrame();
#endif

            while (true)
            {
                var devices = WebCamTexture.devices;
                if (!PassthroughCameraUtils.EnsureInitialized())
                {
                    yield return null;
                    continue;
                }

                if (!TryCreateTextureForEye(PassthroughCameraEye.Left, devices, ref _leftTexture) ||
                    !TryCreateTextureForEye(PassthroughCameraEye.Right, devices, ref _rightTexture))
                {
                    yield return null;
                    continue;
                }

                Debug.Log(
                    "StereoPassthroughCameraManager: stereo passthrough ready " +
                    $"left={DescribeTexture(LeftTexture)} right={DescribeTexture(RightTexture)}");
                _initializeCoroutine = null;
                yield break;
            }
        }

        private bool TryCreateTextureForEye(
            PassthroughCameraEye eye,
            WebCamDevice[] devices,
            ref WebCamTexture targetTexture)
        {
            var primaryTexture = GetPrimaryTextureForEye(eye);
            if (primaryTexture != null)
            {
                return IsTextureReady(primaryTexture);
            }

            if (targetTexture != null)
            {
                return targetTexture.isPlaying;
            }

            if (!PassthroughCameraUtils.CameraEyeToCameraIdMap.TryGetValue(eye, out var cameraData))
            {
                Debug.LogWarning($"StereoPassthroughCameraManager: no camera mapping found for {eye}");
                return false;
            }

            if (cameraData.index < 0 || cameraData.index >= devices.Length)
            {
                Debug.LogWarning(
                    $"StereoPassthroughCameraManager: device index {cameraData.index} is out of range for {eye}. " +
                    $"Available devices={devices.Length}");
                return false;
            }

            var desiredResolution = requestedResolution == Vector2Int.zero
                ? PassthroughCameraUtils.GetCameraIntrinsics(eye).Resolution
                : requestedResolution;

            var deviceName = devices[cameraData.index].name;
            targetTexture = new WebCamTexture(deviceName, desiredResolution.x, desiredResolution.y);
            targetTexture.Play();

            Debug.Log(
                $"StereoPassthroughCameraManager: started {eye} texture using '{deviceName}' " +
                $"requested={desiredResolution.x}x{desiredResolution.y} actual={targetTexture.width}x{targetTexture.height}");
            return true;
        }

        private static void StopAndDestroyTexture(ref WebCamTexture texture)
        {
            if (texture == null)
            {
                return;
            }

            if (texture.isPlaying)
            {
                texture.Stop();
            }

            Destroy(texture);
            texture = null;
        }

        private WebCamTexture GetPrimaryTextureForEye(PassthroughCameraEye eye)
        {
            return primaryCameraManager != null &&
                   primaryCameraManager.Eye == eye &&
                   primaryCameraManager.WebCamTexture != null
                ? primaryCameraManager.WebCamTexture
                : null;
        }

        private static bool IsTextureReady(WebCamTexture texture)
        {
            return texture != null && texture.isPlaying && texture.width > 32 && texture.height > 32;
        }

        private static Vector2Int DescribeResolution(WebCamTexture texture)
        {
            return texture == null ? Vector2Int.zero : new Vector2Int(texture.width, texture.height);
        }

        private static string DescribeTexture(WebCamTexture texture)
        {
            return texture == null ? "none" : $"{texture.width}x{texture.height}";
        }
    }
}
