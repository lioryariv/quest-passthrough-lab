using System.Collections;
using PassthroughCameraSamples;
using UnityEngine;

namespace QuestVisionStream
{
    public class StereoPassthroughCameraManager : MonoBehaviour
    {
        [SerializeField] private PassthroughCameraPermissions cameraPermissions;
        [SerializeField] private Vector2Int requestedResolution;
        [SerializeField] private bool startOnEnable = true;
        private WebCamTexture _leftTexture;
        private WebCamTexture _rightTexture;

        public WebCamTexture LeftTexture => _leftTexture;
        public WebCamTexture RightTexture => _rightTexture;
        public bool IsReady => _leftTexture != null && _rightTexture != null;
        public Vector2Int LeftResolution => _leftTexture == null ? Vector2Int.zero : new Vector2Int(_leftTexture.width, _leftTexture.height);
        public Vector2Int RightResolution => _rightTexture == null ? Vector2Int.zero : new Vector2Int(_rightTexture.width, _rightTexture.height);

        private Coroutine _initializeCoroutine;
        private bool _askedForPermissions;

        private void Awake()
        {
            if (cameraPermissions == null)
            {
                cameraPermissions = GetComponent<PassthroughCameraPermissions>();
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
            if (_initializeCoroutine != null)
            {
                StopCoroutine(_initializeCoroutine);
                _initializeCoroutine = null;
            }

            StopAndDestroyTexture(ref _leftTexture);
            StopAndDestroyTexture(ref _rightTexture);
        }

        public WebCamTexture GetTextureForEye(PassthroughCameraEye eye)
        {
            return eye == PassthroughCameraEye.Left ? _leftTexture : _rightTexture;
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
                    $"left={_leftTexture.width}x{_leftTexture.height} right={_rightTexture.width}x{_rightTexture.height}");
                _initializeCoroutine = null;
                yield break;
            }
        }

        private bool TryCreateTextureForEye(
            PassthroughCameraEye eye,
            WebCamDevice[] devices,
            ref WebCamTexture targetTexture)
        {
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
    }
}
