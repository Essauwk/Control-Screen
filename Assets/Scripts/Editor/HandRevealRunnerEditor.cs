#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Linq;

namespace Mediapipe.Unity.Sample.HandLandmarkDetection
{
    /// <summary>
    /// Custom Inspector for HandRevealRunner.
    /// Shows a dropdown of all connected webcam devices
    /// so the user can pick the correct camera before pressing Play.
    /// </summary>
    [CustomEditor(typeof(HandRevealRunner))]
    public class HandRevealRunnerEditor : Editor
    {
        // Serialized property names (must match field names in HandRevealRunner)
        private SerializedProperty _handMaskController;
        private SerializedProperty _cameraPreviewImage;
        private SerializedProperty _selectedCameraIndex;
        private SerializedProperty _availableCameraNames;
        private SerializedProperty _numHands;
        private SerializedProperty _minHandDetectionConfidence;
        private SerializedProperty _minHandPresenceConfidence;
        private SerializedProperty _minTrackingConfidence;
        private SerializedProperty _bootstrapPrefab;  // from BaseRunner
        private SerializedProperty _screen;           // from VisionTaskApiRunner

        // Cached camera list
        private string[] _cameraDisplayNames = new string[0];
        private bool _camerasLoaded = false;

        private void OnEnable()
        {
            _handMaskController            = serializedObject.FindProperty("_handMaskController");
            _cameraPreviewImage            = serializedObject.FindProperty("_cameraPreviewImage");
            _selectedCameraIndex           = serializedObject.FindProperty("_selectedCameraIndex");
            _availableCameraNames          = serializedObject.FindProperty("_availableCameraNames");
            _numHands                      = serializedObject.FindProperty("_numHands");
            _minHandDetectionConfidence    = serializedObject.FindProperty("_minHandDetectionConfidence");
            _minHandPresenceConfidence     = serializedObject.FindProperty("_minHandPresenceConfidence");
            _minTrackingConfidence         = serializedObject.FindProperty("_minTrackingConfidence");
            _bootstrapPrefab               = serializedObject.FindProperty("_bootstrapPrefab");
            _screen                        = serializedObject.FindProperty("screen");

            RefreshCameraList();
        }

        private void RefreshCameraList()
        {
            var devices = WebCamTexture.devices;
            if (devices.Length == 0)
            {
                _cameraDisplayNames = new[] { "No cameras found" };
            }
            else
            {
                _cameraDisplayNames = devices
                    .Select((d, i) => $"[{i}]  {d.name}")
                    .ToArray();
            }
            _camerasLoaded = true;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            // ── MediaPipe Base Fields ──────────────────────────────────────────
            EditorGUILayout.LabelField("MediaPipe Base", EditorStyles.boldLabel);
            if (_bootstrapPrefab != null)
                EditorGUILayout.PropertyField(_bootstrapPrefab, new GUIContent("Bootstrap Prefab"));
            if (_screen != null)
                EditorGUILayout.PropertyField(_screen, new GUIContent("Screen (MediaPipe)"));

            EditorGUILayout.Space(6);

            // ── Hand Reveal References ─────────────────────────────────────────
            EditorGUILayout.LabelField("Hand Reveal References", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_handMaskController,  new GUIContent("Hand Mask Controller"));
            EditorGUILayout.PropertyField(_cameraPreviewImage,  new GUIContent("Camera Preview Image"));

            EditorGUILayout.Space(6);

            // ── Camera Source Selection ────────────────────────────────────────
            EditorGUILayout.LabelField("📷  Camera Source", EditorStyles.boldLabel);

            if (!_camerasLoaded)
                RefreshCameraList();

            using (new EditorGUILayout.HorizontalScope())
            {
                int currentIndex = Mathf.Clamp(_selectedCameraIndex.intValue, 0, _cameraDisplayNames.Length - 1);
                int newIndex = EditorGUILayout.Popup(
                    new GUIContent("Active Camera", "Select which webcam to use for hand detection"),
                    currentIndex,
                    _cameraDisplayNames
                );

                if (newIndex != currentIndex)
                    _selectedCameraIndex.intValue = newIndex;

                if (GUILayout.Button("↻ Refresh", GUILayout.Width(70)))
                {
                    RefreshCameraList();
                    // Also call the runtime helper
                    ((HandRevealRunner)target).RefreshCameraList();
                }
            }

            // Show currently selected camera name
            var devices = WebCamTexture.devices;
            if (devices.Length > 0)
            {
                int idx = Mathf.Clamp(_selectedCameraIndex.intValue, 0, devices.Length - 1);
                EditorGUILayout.HelpBox(
                    $"Selected: {devices[idx].name}\n" +
                    $"Front Facing: {devices[idx].isFrontFacing}\n" +
                    $"Total cameras found: {devices.Length}",
                    MessageType.Info
                );
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "No cameras detected. Make sure your external camera is connected, then click ↻ Refresh.",
                    MessageType.Warning
                );
            }

            EditorGUILayout.Space(6);

            // ── Hand Detection Settings ────────────────────────────────────────
            EditorGUILayout.LabelField("🖐  Hand Detection Settings", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_numHands,                   new GUIContent("Max Hands (1-4)"));
            EditorGUILayout.PropertyField(_minHandDetectionConfidence,  new GUIContent("Detection Confidence"));
            EditorGUILayout.PropertyField(_minHandPresenceConfidence,   new GUIContent("Presence Confidence"));
            EditorGUILayout.PropertyField(_minTrackingConfidence,       new GUIContent("Tracking Confidence"));

            serializedObject.ApplyModifiedProperties();
        }
    }
}
#endif
