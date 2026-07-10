using System;
using PassthroughCameraSamples;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestVisionStream
{
    public class StereoPerEyeProjectionRenderer : MonoBehaviour
    {
        private enum PlacementMode
        {
            CameraCorrect,
            HeadLockedDebug
        }

        [SerializeField] private StereoPassthroughCameraManager stereoCameraManager;
        [SerializeField] private Shader perEyeShader;
        [SerializeField] private PlacementMode placementMode = PlacementMode.HeadLockedDebug;
        [SerializeField] private float planeDistanceMeters = 1.0f;
        [SerializeField] private float headLockedHorizontalOffsetMeters = 0.18f;
        [SerializeField] private float headLockedVerticalOffsetMeters = 0f;
        [SerializeField] private float headLockedPlaneWidthMeters = 0.4f;
        [SerializeField] private bool centerHeadLockedDebugPlanes = true;
        [SerializeField] private float opacity = 1.0f;
        [SerializeField] private bool hideNativePassthrough = true;
        [SerializeField] private bool showDebugOverlay = true;
        [SerializeField] private bool flipVertical = true;
        [SerializeField] private bool flipHorizontal;
        [SerializeField] private Color leftEyeTint = new Color(1f, 0.45f, 0.45f, 1f);
        [SerializeField] private Color rightEyeTint = new Color(0.45f, 0.75f, 1f, 1f);

        private GameObject _leftPlane;
        private GameObject _rightPlane;
        private Material _leftMaterial;
        private Material _rightMaterial;
        private OVRPassthroughLayer _passthroughLayer;
        private string _status = "booting";
        private Transform _headAnchor;

        private void Start()
        {
            if (stereoCameraManager == null)
            {
                stereoCameraManager = FindFirstObjectByType<StereoPassthroughCameraManager>();
            }

            if (perEyeShader == null)
            {
                perEyeShader = Shader.Find("QuestVisionStream/PerEyeTexture");
            }

            _headAnchor = FindHeadAnchor();
            EnsurePlanes();
            UpdatePassthroughVisibility(false);
        }

        private void Update()
        {
            if (stereoCameraManager == null)
            {
                _status = "missing StereoPassthroughCameraManager";
                SetPlanesActive(false);
                UpdatePassthroughVisibility(false);
                return;
            }

            EnsurePlanes();
            var leftReady = UpdateEyePlane(PassthroughCameraEye.Left, ref _leftPlane, ref _leftMaterial);
            var rightReady = UpdateEyePlane(PassthroughCameraEye.Right, ref _rightPlane, ref _rightMaterial);
            var stereoReady = leftReady && rightReady;
            if (!stereoReady)
            {
                _status = leftReady || rightReady
                    ? "waiting for both eye textures"
                    : "waiting for stereo passthrough textures";
            }

            UpdatePassthroughVisibility(stereoReady);
        }

        private void OnDisable()
        {
            if (_passthroughLayer != null)
            {
                _passthroughLayer.hidden = false;
            }
        }

        private void EnsurePlanes()
        {
            if (_leftPlane == null)
            {
                _leftPlane = CreatePlane("StereoLeftPlane", 0f, out _leftMaterial);
            }

            if (_rightPlane == null)
            {
                _rightPlane = CreatePlane("StereoRightPlane", 1f, out _rightMaterial);
            }
        }

        private GameObject CreatePlane(string name, float eyeIndex, out Material material)
        {
            var plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            plane.name = name;
            plane.transform.SetParent(transform, false);

            var collider = plane.GetComponent<Collider>();
            if (collider != null)
            {
                Destroy(collider);
            }

            var renderer = plane.GetComponent<MeshRenderer>();
            material = new Material(perEyeShader);
            material.name = $"{name}_Material";
            material.SetFloat("_EyeIndex", eyeIndex);
            material.SetFloat("_Opacity", opacity);
            material.SetColor("_Tint", Color.white);
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return plane;
        }

        private bool UpdateEyePlane(PassthroughCameraEye eye, ref GameObject plane, ref Material material)
        {
            if (plane == null || material == null)
            {
                return false;
            }

            var texture = stereoCameraManager.GetTextureForEye(eye);
            if (texture == null || !texture.isPlaying || texture.width <= 32 || texture.height <= 32)
            {
                plane.SetActive(false);
                return false;
            }

            plane.SetActive(true);
            material.mainTexture = texture;
            material.mainTextureScale = new Vector2(flipHorizontal ? -1f : 1f, flipVertical ? -1f : 1f);
            material.mainTextureOffset = new Vector2(flipHorizontal ? 1f : 0f, flipVertical ? 1f : 0f);
            material.SetFloat("_Opacity", opacity);
            material.SetColor("_Tint", eye == PassthroughCameraEye.Left ? leftEyeTint : rightEyeTint);

            var intrinsics = PassthroughCameraUtils.GetCameraIntrinsics(eye);
            var planeTransform = plane.transform;
            if (placementMode == PlacementMode.HeadLockedDebug)
            {
                UpdateHeadLockedPlane(eye, planeTransform, intrinsics);
                _status = "stereo head-locked debug active";
            }
            else
            {
                var pose = PassthroughCameraUtils.GetCameraPoseInWorld(eye);
                planeTransform.position = pose.position + pose.rotation * Vector3.forward * planeDistanceMeters;
                planeTransform.rotation = pose.rotation;
                planeTransform.localScale = ComputePlaneScale(eye, intrinsics, planeDistanceMeters);
                _status = "stereo camera-correct planes active";
            }
            return true;
        }

        private void UpdateHeadLockedPlane(PassthroughCameraEye eye, Transform planeTransform, PassthroughCameraIntrinsics intrinsics)
        {
            if (_headAnchor == null)
            {
                _headAnchor = FindHeadAnchor();
            }

            if (_headAnchor == null)
            {
                planeTransform.position = transform.position + Vector3.forward * planeDistanceMeters;
                planeTransform.rotation = transform.rotation;
            }
            else
            {
                var horizontalSign = eye == PassthroughCameraEye.Left ? -1f : 1f;
                planeTransform.position =
                    _headAnchor.position +
                    _headAnchor.forward * planeDistanceMeters +
                    _headAnchor.right * (centerHeadLockedDebugPlanes ? 0f : horizontalSign * headLockedHorizontalOffsetMeters) +
                    _headAnchor.up * headLockedVerticalOffsetMeters;
                planeTransform.rotation = _headAnchor.rotation;
            }

            var aspect = intrinsics.Resolution.y > 0
                ? (float)intrinsics.Resolution.x / intrinsics.Resolution.y
                : 1f;
            planeTransform.localScale = new Vector3(
                headLockedPlaneWidthMeters,
                headLockedPlaneWidthMeters / Mathf.Max(0.01f, aspect),
                1f);
        }

        private static Transform FindHeadAnchor()
        {
            var centerEye = GameObject.Find("CenterEyeAnchor");
            if (centerEye != null)
            {
                return centerEye.transform;
            }

            return Camera.main != null ? Camera.main.transform : null;
        }

        private static Vector3 ComputePlaneScale(
            PassthroughCameraEye eye,
            PassthroughCameraIntrinsics intrinsics,
            float distanceMeters)
        {
            var resolution = intrinsics.Resolution;
            var centerY = Mathf.RoundToInt(resolution.y * 0.5f);
            var centerX = Mathf.RoundToInt(resolution.x * 0.5f);

            var leftRay = PassthroughCameraUtils.ScreenPointToRayInCamera(eye, new Vector2Int(0, centerY));
            var rightRay = PassthroughCameraUtils.ScreenPointToRayInCamera(eye, new Vector2Int(resolution.x, centerY));
            var bottomRay = PassthroughCameraUtils.ScreenPointToRayInCamera(eye, new Vector2Int(centerX, 0));
            var topRay = PassthroughCameraUtils.ScreenPointToRayInCamera(eye, new Vector2Int(centerX, resolution.y));

            var horizontalFovRad = Vector3.Angle(leftRay.direction, rightRay.direction) * Mathf.Deg2Rad;
            var verticalFovRad = Vector3.Angle(bottomRay.direction, topRay.direction) * Mathf.Deg2Rad;

            var width = 2f * distanceMeters * Mathf.Tan(horizontalFovRad * 0.5f);
            var height = 2f * distanceMeters * Mathf.Tan(verticalFovRad * 0.5f);
            return new Vector3(width, height, 1f);
        }

        private void UpdatePassthroughVisibility(bool stereoReady)
        {
            if (_passthroughLayer == null)
            {
                _passthroughLayer = FindFirstObjectByType<OVRPassthroughLayer>();
            }

            if (_passthroughLayer == null)
            {
                return;
            }

            _passthroughLayer.hidden = hideNativePassthrough && stereoReady;
        }

        private void SetPlanesActive(bool active)
        {
            if (_leftPlane != null)
            {
                _leftPlane.SetActive(active);
            }

            if (_rightPlane != null)
            {
                _rightPlane.SetActive(active);
            }
        }

        private void OnGUI()
        {
            if (!showDebugOverlay)
            {
                return;
            }

            var leftTexture = stereoCameraManager != null ? stereoCameraManager.LeftTexture : null;
            var rightTexture = stereoCameraManager != null ? stereoCameraManager.RightTexture : null;
            var text =
                "Stereo Per-Eye Projection\n" +
                $"Status: {_status}\n" +
                $"Placement: {placementMode}\n" +
                $"Left texture: {DescribeTexture(leftTexture)}\n" +
                $"Right texture: {DescribeTexture(rightTexture)}\n" +
                $"Left tint: {DescribeColor(leftEyeTint)} | Right tint: {DescribeColor(rightEyeTint)}\n" +
                $"Plane distance: {planeDistanceMeters:F2} m\n" +
                $"Native passthrough hidden: {hideNativePassthrough}";

            GUI.Box(new Rect(20, 40, 1050, 210), text);
        }

        private static string DescribeTexture(WebCamTexture texture)
        {
            return texture == null ? "none" : $"{texture.width}x{texture.height} playing={texture.isPlaying}";
        }

        private static string DescribeColor(Color color)
        {
            return $"{color.r:F2},{color.g:F2},{color.b:F2}";
        }
    }
}
