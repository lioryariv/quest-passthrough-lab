using System;
using PassthroughCameraSamples;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestVisionStream
{
    public class StereoPerEyeProjectionRenderer : MonoBehaviour
    {
        private const int LeftStereoLayer = 29;
        private const int RightStereoLayer = 30;

        private enum PlacementMode
        {
            CameraCorrect,
            CameraCurved,
            HeadLockedDebug
        }

        [SerializeField] private QuestVisionStreamEvents questVisionStreamEvents;
        [SerializeField] private StereoPassthroughCameraManager stereoCameraManager;
        [SerializeField] private Shader perEyeShader;
        [SerializeField] private PlacementMode placementMode = PlacementMode.HeadLockedDebug;
        [SerializeField] private float planeDistanceMeters = 1.0f;
        [SerializeField] private float curvedRadiusMeters = 1.0f;
        [SerializeField] private float curvedHorizontalOverfill = 1.4f;
        [SerializeField] private float curvedVerticalOverfill = 1.45f;
        [SerializeField] private int curvedGridColumns = 40;
        [SerializeField] private int curvedGridRows = 28;
        [SerializeField] private float headLockedHorizontalOffsetMeters = 0.18f;
        [SerializeField] private float headLockedVerticalOffsetMeters = 0f;
        [SerializeField] private float headLockedPlaneWidthMeters = 0.4f;
        [SerializeField] private bool centerHeadLockedDebugPlanes = true;
        [SerializeField] private float opacity = 1.0f;
        [SerializeField] private bool hideNativePassthrough;
        [SerializeField] private bool showDebugOverlay = true;
        [SerializeField] private bool flipVertical = false;
        [SerializeField] private bool flipHorizontal;
        [SerializeField] private Color leftEyeTint = new Color(1f, 0.45f, 0.45f, 1f);
        [SerializeField] private Color rightEyeTint = new Color(0.45f, 0.75f, 1f, 1f);

        private GameObject _leftPlane;
        private GameObject _rightPlane;
        private Material _leftMaterial;
        private Material _rightMaterial;
        private Mesh _leftMesh;
        private Mesh _rightMesh;
        private Camera _leftOverlayCamera;
        private Camera _rightOverlayCamera;
        private OVRPassthroughLayer _passthroughLayer;
        private string _status = "booting";
        private Transform _headAnchor;

        private void Start()
        {
            if (questVisionStreamEvents == null)
            {
                questVisionStreamEvents = FindFirstObjectByType<QuestVisionStreamEvents>();
            }

            if (stereoCameraManager == null)
            {
                stereoCameraManager = FindFirstObjectByType<StereoPassthroughCameraManager>();
            }

            if (perEyeShader == null)
            {
                perEyeShader = Shader.Find("QuestVisionStream/PerEyeTexture");
            }

            _headAnchor = FindHeadAnchor();
            EnsureOverlayCameras();
            EnsurePlanes();
            SetPlanesActive(false);
            SetOverlayCamerasActive(false);
            UpdatePassthroughVisibility(false);
        }

        private void Update()
        {
            if (!IsStereoModeActive())
            {
                _status = "stereo mode inactive";
                SetPlanesActive(false);
                SetOverlayCamerasActive(false);
                stereoCameraManager?.StopCapture();
                UpdatePassthroughVisibility(false);
                return;
            }

            if (stereoCameraManager == null)
            {
                _status = "missing StereoPassthroughCameraManager";
                SetPlanesActive(false);
                SetOverlayCamerasActive(false);
                UpdatePassthroughVisibility(false);
                return;
            }

            stereoCameraManager.EnsureStarted();
            EnsureOverlayCameras();
            EnsurePlanes();
            var leftReady = UpdateEyeSurface(PassthroughCameraEye.Left, ref _leftPlane, ref _leftMaterial, ref _leftMesh);
            var rightReady = UpdateEyeSurface(PassthroughCameraEye.Right, ref _rightPlane, ref _rightMaterial, ref _rightMesh);
            var stereoReady = leftReady && rightReady;
            if (!stereoReady)
            {
                _status = leftReady || rightReady
                    ? "waiting for both eye textures"
                    : "waiting for stereo passthrough textures";
            }

            SetOverlayCamerasActive(stereoReady);
            UpdatePassthroughVisibility(stereoReady);
        }

        private void OnDisable()
        {
            SetPlanesActive(false);
            SetOverlayCamerasActive(false);
            stereoCameraManager?.StopCapture();
            if (_passthroughLayer != null)
            {
                _passthroughLayer.hidden = false;
            }
        }

        private void EnsurePlanes()
        {
            if (_leftPlane == null)
            {
                _leftPlane = CreateSurface("StereoLeftSurface", 0f, out _leftMaterial, out _leftMesh);
                _leftPlane.layer = LeftStereoLayer;
            }

            if (_rightPlane == null)
            {
                _rightPlane = CreateSurface("StereoRightSurface", 1f, out _rightMaterial, out _rightMesh);
                _rightPlane.layer = RightStereoLayer;
            }
        }

        private void EnsureOverlayCameras()
        {
            var mainCamera = Camera.main;
            if (mainCamera == null)
            {
                return;
            }

            if (_leftOverlayCamera == null)
            {
                _leftOverlayCamera = CreateOverlayCamera("StereoLeftEyeCamera", mainCamera, StereoTargetEyeMask.Left, LeftStereoLayer);
            }

            if (_rightOverlayCamera == null)
            {
                _rightOverlayCamera = CreateOverlayCamera("StereoRightEyeCamera", mainCamera, StereoTargetEyeMask.Right, RightStereoLayer);
            }

            SyncOverlayCamera(_leftOverlayCamera, mainCamera, LeftStereoLayer);
            SyncOverlayCamera(_rightOverlayCamera, mainCamera, RightStereoLayer);
            HideStereoLayersFromOtherCameras();
        }

        private static Camera CreateOverlayCamera(
            string name,
            Camera referenceCamera,
            StereoTargetEyeMask targetEye,
            int cullingLayer)
        {
            var cameraObject = new GameObject(name);
            cameraObject.transform.SetParent(referenceCamera.transform, false);
            cameraObject.transform.localPosition = Vector3.zero;
            cameraObject.transform.localRotation = Quaternion.identity;

            var camera = cameraObject.AddComponent<Camera>();
            camera.stereoTargetEye = targetEye;
            camera.cullingMask = 1 << cullingLayer;
            camera.clearFlags = CameraClearFlags.Depth;
            camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            camera.depth = referenceCamera.depth + 10f;
            camera.enabled = false;
            return camera;
        }

        private static void SyncOverlayCamera(Camera overlayCamera, Camera referenceCamera, int cullingLayer)
        {
            if (overlayCamera == null || referenceCamera == null)
            {
                return;
            }

            overlayCamera.nearClipPlane = referenceCamera.nearClipPlane;
            overlayCamera.farClipPlane = referenceCamera.farClipPlane;
            overlayCamera.fieldOfView = referenceCamera.fieldOfView;
            overlayCamera.orthographic = false;
            overlayCamera.clearFlags = CameraClearFlags.Depth;
            overlayCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            overlayCamera.cullingMask = 1 << cullingLayer;
        }

        private void HideStereoLayersFromOtherCameras()
        {
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                if (camera == null || camera == _leftOverlayCamera || camera == _rightOverlayCamera)
                {
                    continue;
                }

                camera.cullingMask &= ~(1 << LeftStereoLayer);
                camera.cullingMask &= ~(1 << RightStereoLayer);
            }
        }

        private GameObject CreateSurface(string name, float eyeIndex, out Material material, out Mesh mesh)
        {
            var surface = new GameObject(name);
            surface.transform.SetParent(transform, false);

            var filter = surface.AddComponent<MeshFilter>();
            var renderer = surface.AddComponent<MeshRenderer>();
            mesh = new Mesh
            {
                name = $"{name}_Mesh"
            };
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
            ApplyQuadMesh(mesh);

            material = new Material(perEyeShader);
            material.name = $"{name}_Material";
            material.SetFloat("_EyeIndex", eyeIndex);
            material.SetFloat("_Opacity", opacity);
            material.SetColor("_Tint", Color.white);
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return surface;
        }

        private bool UpdateEyeSurface(
            PassthroughCameraEye eye,
            ref GameObject plane,
            ref Material material,
            ref Mesh mesh)
        {
            if (plane == null || material == null || mesh == null)
            {
                return false;
            }

            var texture = GetTextureForEyeOrFallback(eye, out var usedFallbackTexture);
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
            var activePlacementMode = GetActivePlacementMode();
            var planeTransform = plane.transform;
            if (activePlacementMode == PlacementMode.HeadLockedDebug)
            {
                ApplyQuadMesh(mesh);
                UpdateHeadLockedPlane(eye, planeTransform, intrinsics);
                _status = usedFallbackTexture
                    ? "stereo head-locked debug active (mono fallback)"
                    : "stereo head-locked debug active";
            }
            else if (activePlacementMode == PlacementMode.CameraCurved)
            {
                var pose = PassthroughCameraUtils.GetCameraPoseInWorld(eye);
                planeTransform.position = pose.position + GetHeadRecenteringOffset(pose.position);
                planeTransform.rotation = pose.rotation;
                planeTransform.localScale = Vector3.one;
                RebuildCurvedMesh(mesh, intrinsics);
                _status = usedFallbackTexture
                    ? "stereo camera-curved debug active (mono fallback)"
                    : "stereo camera-curved debug active";
            }
            else
            {
                ApplyQuadMesh(mesh);
                var pose = PassthroughCameraUtils.GetCameraPoseInWorld(eye);
                var presentedOrigin = pose.position + GetHeadRecenteringOffset(pose.position);
                planeTransform.position = presentedOrigin + pose.rotation * Vector3.forward * planeDistanceMeters;
                planeTransform.rotation = pose.rotation;
                planeTransform.localScale = ComputePlaneScale(eye, intrinsics, planeDistanceMeters);
                _status = usedFallbackTexture
                    ? "stereo camera-correct planes active (mono fallback)"
                    : "stereo camera-correct planes active";
            }
            return true;
        }

        private WebCamTexture GetTextureForEyeOrFallback(PassthroughCameraEye eye, out bool usedFallbackTexture)
        {
            usedFallbackTexture = false;

            var texture = stereoCameraManager.GetTextureForEye(eye);
            if (texture != null && texture.isPlaying && texture.width > 32 && texture.height > 32)
            {
                return texture;
            }

            var fallbackEye = eye == PassthroughCameraEye.Left
                ? PassthroughCameraEye.Right
                : PassthroughCameraEye.Left;
            var fallbackTexture = stereoCameraManager.GetTextureForEye(fallbackEye);
            if (fallbackTexture != null &&
                fallbackTexture.isPlaying &&
                fallbackTexture.width > 32 &&
                fallbackTexture.height > 32)
            {
                usedFallbackTexture = true;
                return fallbackTexture;
            }

            return null;
        }

        private void RebuildCurvedMesh(Mesh mesh, PassthroughCameraIntrinsics intrinsics)
        {
            var columns = Mathf.Max(2, curvedGridColumns);
            var rows = Mathf.Max(2, curvedGridRows);
            var vertexColumns = columns + 1;
            var vertexRows = rows + 1;
            var vertices = new Vector3[vertexColumns * vertexRows];
            var uvs = new Vector2[vertexColumns * vertexRows];
            var triangles = new int[columns * rows * 6];
            var width = Mathf.Max(1, intrinsics.Resolution.x - 1);
            var height = Mathf.Max(1, intrinsics.Resolution.y - 1);
            var radius = Mathf.Max(0.2f, curvedRadiusMeters);
            var projectionDistance = Mathf.Max(0.1f, planeDistanceMeters);

            var triangleIndex = 0;
            for (var row = 0; row < vertexRows; row++)
            {
                for (var column = 0; column < vertexColumns; column++)
                {
                    var vertexIndex = row * vertexColumns + column;
                    var u = column / (float)columns;
                    var v = row / (float)rows;
                    uvs[vertexIndex] = new Vector2(u, 1f - v);

                    var rayV = 1f - v;
                    var pixel = new Vector2Int(
                        Mathf.RoundToInt(u * width),
                        Mathf.RoundToInt(rayV * height));
                    var cameraPlanePoint = ImagePointToCameraPlanePoint(intrinsics, pixel, projectionDistance);
                    vertices[vertexIndex] = BendCameraPlanePointOntoCylinder(
                        cameraPlanePoint,
                        radius,
                        curvedHorizontalOverfill,
                        curvedVerticalOverfill);

                    if (row == rows || column == columns)
                    {
                        continue;
                    }

                    var bottomLeft = vertexIndex;
                    var bottomRight = vertexIndex + 1;
                    var topLeft = vertexIndex + vertexColumns;
                    var topRight = topLeft + 1;

                    triangles[triangleIndex++] = bottomLeft;
                    triangles[triangleIndex++] = topLeft;
                    triangles[triangleIndex++] = topRight;
                    triangles[triangleIndex++] = bottomLeft;
                    triangles[triangleIndex++] = topRight;
                    triangles[triangleIndex++] = bottomRight;
                }
            }

            mesh.Clear();
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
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

        private static Vector3 GetHeadRecenteringOffset(Vector3 passthroughCameraPosition)
        {
            var headAnchor = FindHeadAnchor();
            if (headAnchor == null)
            {
                return Vector3.zero;
            }

            return headAnchor.position - passthroughCameraPosition;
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

        private static void ApplyQuadMesh(Mesh mesh)
        {
            if (mesh == null)
            {
                return;
            }

            mesh.Clear();
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            };
            mesh.triangles = new[] { 0, 2, 3, 0, 3, 1 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private static Vector3 ImagePointToCameraPlanePoint(
            PassthroughCameraIntrinsics intrinsics,
            Vector2Int pixel,
            float planeDistanceMeters)
        {
            var fx = Mathf.Max(0.0001f, intrinsics.FocalLength.x);
            var fy = Mathf.Max(0.0001f, intrinsics.FocalLength.y);
            var cx = intrinsics.PrincipalPoint.x;
            var cy = intrinsics.PrincipalPoint.y;

            var x = (pixel.x - cx) / fx;
            var y = (pixel.y - cy) / fy;
            return new Vector3(x * planeDistanceMeters, y * planeDistanceMeters, planeDistanceMeters);
        }

        private static Vector3 BendCameraPlanePointOntoCylinder(
            Vector3 cameraPlanePoint,
            float radius,
            float horizontalOverfill,
            float verticalOverfill)
        {
            var safeRadius = Mathf.Max(0.2f, radius);
            var horizontalScale = Mathf.Max(0.5f, horizontalOverfill);
            var verticalScale = Mathf.Max(0.5f, verticalOverfill);
            var horizontalAngle = (cameraPlanePoint.x * horizontalScale) / safeRadius;
            var x = Mathf.Sin(horizontalAngle) * safeRadius;
            var y = cameraPlanePoint.y * verticalScale;
            var z = Mathf.Cos(horizontalAngle) * safeRadius;
            return new Vector3(x, y, z);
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

        private void SetOverlayCamerasActive(bool active)
        {
            if (_leftOverlayCamera != null)
            {
                _leftOverlayCamera.enabled = active;
            }

            if (_rightOverlayCamera != null)
            {
                _rightOverlayCamera.enabled = active;
            }
        }

        private void OnGUI()
        {
            if (!showDebugOverlay || !IsStereoModeActive())
            {
                return;
            }

            var leftTexture = stereoCameraManager != null ? stereoCameraManager.LeftTexture : null;
            var rightTexture = stereoCameraManager != null ? stereoCameraManager.RightTexture : null;
            var text =
                "Stereo Per-Eye Projection\n" +
                $"Status: {_status}\n" +
                $"Placement: {GetActivePlacementMode()}\n" +
                $"Left texture: {DescribeTexture(leftTexture)}\n" +
                $"Right texture: {DescribeTexture(rightTexture)}\n" +
                $"Left tint: {DescribeColor(leftEyeTint)} | Right tint: {DescribeColor(rightEyeTint)}\n" +
                $"Plane distance: {planeDistanceMeters:F2} m | Curved radius: {curvedRadiusMeters:F2} m\n" +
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

        private bool IsStereoModeActive()
        {
            return questVisionStreamEvents != null &&
                   (questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.StereoPerEyePassthrough ||
                    questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.StereoPerEyeCurvedPassthrough);
        }

        private PlacementMode GetActivePlacementMode()
        {
            if (questVisionStreamEvents == null)
            {
                return placementMode;
            }

            return questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.StereoPerEyeCurvedPassthrough
                ? PlacementMode.CameraCurved
                : questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.StereoPerEyePassthrough
                    ? PlacementMode.CameraCorrect
                    : placementMode;
        }
    }
}
