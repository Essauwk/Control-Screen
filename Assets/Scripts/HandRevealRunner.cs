using System.Collections;
using System.Linq;
using Mediapipe.Tasks.Vision.HandLandmarker;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mediapipe.Unity.Sample.HandLandmarkDetection
{
    /// <summary>
    /// Extended HandLandmarkerRunner that:
    /// - Exposes camera device selection directly in the Inspector
    /// - Forwards hand landmark results to HandMaskController
    /// - Supports up to 4 simultaneous hands
    /// </summary>
    public class HandRevealRunner : VisionTaskApiRunner<HandLandmarker>
    {
        [Header("Hand Reveal References")]
        [SerializeField] private HandMaskController _handMaskController;
        [SerializeField] private UnityEngine.UI.RawImage _cameraPreviewImage;

        [Header("Camera Source")]
        [Tooltip("Select which webcam device to use. Populated at runtime.")]
        [SerializeField] private int _selectedCameraIndex = 0;

        [Tooltip("Camera names detected on this machine (read-only, refreshed in Editor)")]
        [SerializeField] private string[] _availableCameraNames = new string[0];

        [Header("Hand Detection Config")]
        [Tooltip("Max number of simultaneous hands to track (1-4)")]
        [SerializeField, Range(1, 4)] private int _numHands = 4;

        [Tooltip("Minimum confidence to detect a hand")]
        [SerializeField, Range(0f, 1f)] private float _minHandDetectionConfidence = 0.5f;

        [Tooltip("Minimum confidence that a hand is present")]
        [SerializeField, Range(0f, 1f)] private float _minHandPresenceConfidence = 0.5f;

        [Tooltip("Minimum tracking confidence")]
        [SerializeField, Range(0f, 1f)] private float _minTrackingConfidence = 0.5f;

        // Internal config
        private Experimental.TextureFramePool _textureFramePool;
        public readonly HandLandmarkDetectionConfig config = new HandLandmarkDetectionConfig();

        // ── Inspector helper (Editor only) ─────────────────────────────────────
#if UNITY_EDITOR
        /// <summary>Called from the custom editor to refresh camera list.</summary>
        public void RefreshCameraList()
        {
            _availableCameraNames = WebCamTexture.devices.Select(d => d.name).ToArray();
            if (_selectedCameraIndex >= _availableCameraNames.Length)
                _selectedCameraIndex = 0;
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif

        // ── Runner ─────────────────────────────────────────────────────────────

        public override void Stop()
        {
            base.Stop();
            _textureFramePool?.Dispose();
            _textureFramePool = null;
        }

        protected override IEnumerator Run()
        {
            // Apply Inspector settings to config
            config.NumHands                    = _numHands;
            config.MinHandDetectionConfidence  = _minHandDetectionConfidence;
            config.MinHandPresenceConfidence   = _minHandPresenceConfidence;
            config.MinTrackingConfidence       = _minTrackingConfidence;

            Debug.Log($"[HandRevealRunner] Delegate = {config.Delegate}");
            Debug.Log($"[HandRevealRunner] NumHands = {config.NumHands}");
            Debug.Log($"[HandRevealRunner] Running Mode = {config.RunningMode}");

            yield return AssetLoader.PrepareAssetAsync(config.ModelPath);

            var options = config.GetHandLandmarkerOptions(
                config.RunningMode == Tasks.Vision.Core.RunningMode.LIVE_STREAM
                    ? OnHandLandmarkDetectionOutput
                    : null
            );

            taskApi = HandLandmarker.CreateFromOptions(options, GpuManager.GpuResources);
            var imageSource = ImageSourceProvider.ImageSource;

            // ── Camera Selection ───────────────────────────────────────────────
            var devices = WebCamTexture.devices;
            if (devices.Length > 0)
            {
                int clampedIndex = Mathf.Clamp(_selectedCameraIndex, 0, devices.Length - 1);
                Debug.Log($"[HandRevealRunner] Using camera [{clampedIndex}]: {devices[clampedIndex].name}");
                imageSource.SelectSource(clampedIndex);
            }
            else
            {
                Debug.LogWarning("[HandRevealRunner] No webcam devices found!");
            }

            yield return imageSource.Play();

            if (!imageSource.isPrepared)
            {
                Debug.LogError("[HandRevealRunner] Failed to start ImageSource, exiting...");
                yield break;
            }

            _textureFramePool = new Experimental.TextureFramePool(
                imageSource.textureWidth,
                imageSource.textureHeight,
                TextureFormat.RGBA32,
                10
            );

            screen.Initialize(imageSource);

            // Feed camera texture to preview UI
            if (_cameraPreviewImage != null)
                _cameraPreviewImage.texture = imageSource.GetCurrentTexture();

            var transformationOptions   = imageSource.GetTransformationOptions();
            var flipHorizontally        = transformationOptions.flipHorizontally;
            var flipVertically          = transformationOptions.flipVertically;
            var imageProcessingOptions  = new Tasks.Vision.Core.ImageProcessingOptions(
                rotationDegrees: (int)transformationOptions.rotationAngle
            );

            AsyncGPUReadbackRequest req  = default;
            var waitUntilReqDone         = new WaitUntil(() => req.done);
            var waitForEndOfFrame        = new WaitForEndOfFrame();
            var result                   = HandLandmarkerResult.Alloc(options.numHands);

            var canUseGpuImage = SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3
                                 && GpuManager.GpuResources != null;
            using var glContext = canUseGpuImage ? GpuManager.GetGlContext() : null;

            var imageSize = new Vector2Int(imageSource.textureWidth, imageSource.textureHeight);

            while (true)
            {
                if (isPaused)
                    yield return new WaitWhile(() => isPaused);

                if (!_textureFramePool.TryGetTextureFrame(out var textureFrame))
                {
                    yield return new WaitForEndOfFrame();
                    continue;
                }

                Image image;
                switch (config.ImageReadMode)
                {
                    case ImageReadMode.GPU:
                        if (!canUseGpuImage) throw new System.Exception("GPU read not supported");
                        textureFrame.ReadTextureOnGPU(imageSource.GetCurrentTexture(), flipHorizontally, flipVertically);
                        image = textureFrame.BuildGPUImage(glContext);
                        yield return waitForEndOfFrame;
                        break;

                    case ImageReadMode.CPU:
                        yield return waitForEndOfFrame;
                        textureFrame.ReadTextureOnCPU(imageSource.GetCurrentTexture(), flipHorizontally, flipVertically);
                        image = textureFrame.BuildCPUImage();
                        textureFrame.Release();
                        break;

                    case ImageReadMode.CPUAsync:
                    default:
                        req = textureFrame.ReadTextureAsync(imageSource.GetCurrentTexture(), flipHorizontally, flipVertically);
                        yield return waitUntilReqDone;
                        if (req.hasError)
                        {
                            Debug.LogWarning("[HandRevealRunner] Failed to read texture from image source");
                            continue;
                        }
                        image = textureFrame.BuildCPUImage();
                        textureFrame.Release();
                        break;
                }

                switch (taskApi.runningMode)
                {
                    case Tasks.Vision.Core.RunningMode.IMAGE:
                        if (taskApi.TryDetect(image, imageProcessingOptions, ref result))
                            _handMaskController?.OnHandLandmarkResult(result, imageSize);
                        else
                            _handMaskController?.OnHandLandmarkResult(default, imageSize);
                        break;

                    case Tasks.Vision.Core.RunningMode.VIDEO:
                        if (taskApi.TryDetectForVideo(image, GetCurrentTimestampMillisec(), imageProcessingOptions, ref result))
                            _handMaskController?.OnHandLandmarkResult(result, imageSize);
                        else
                            _handMaskController?.OnHandLandmarkResult(default, imageSize);
                        break;

                    case Tasks.Vision.Core.RunningMode.LIVE_STREAM:
                        taskApi.DetectAsync(image, GetCurrentTimestampMillisec(), imageProcessingOptions);
                        break;
                }
            }
        }

        private void OnHandLandmarkDetectionOutput(HandLandmarkerResult result, Image image, long timestamp)
        {
            var imageSize = new Vector2Int(
                ImageSourceProvider.ImageSource.textureWidth,
                ImageSourceProvider.ImageSource.textureHeight
            );
            _handMaskController?.OnHandLandmarkResult(result, imageSize);
        }
    }
}
