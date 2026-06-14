using UnityEngine;
using UnityEngine.UI;
using UColor = UnityEngine.Color;

namespace Mediapipe.Unity.Sample.HandLandmarkDetection
{
    /// <summary>
    /// Attach to the MaskShape GameObject in the hierarchy.
    /// Draws a live preview of the jagged-circle mask shape in the Scene View
    /// so you can see exactly what the mask will look like while resizing.
    /// At runtime this component does nothing — it's a pure editor helper.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(RectTransform))]
    public class MaskShapeVisualizer : MonoBehaviour
    {
        [Header("Preview Style")]
        [Tooltip("Color of the gizmo outline drawn in Scene View")]
        [SerializeField] private float _previewR = 1f;
        [SerializeField] private float _previewG = 0.6f;
        [SerializeField] private float _previewB = 0.1f;
        [SerializeField] private float _previewA = 0.85f;

        [Tooltip("Number of segments for the jagged circle preview")]
        [SerializeField, Range(32, 128)] private int _segments = 64;
        [Tooltip("Noise strength — should match the shader Noise Strength property")]
        [SerializeField, Range(0f, 0.5f)] private float _noiseStrength = 0.18f;
        [Tooltip("Noise scale — should match the shader Noise Scale property")]
        [SerializeField, Range(1f, 20f)]  private float _noiseScale = 8f;

        private RectTransform _rt;

        private void Awake()    => _rt = GetComponent<RectTransform>();
        private void OnEnable() => _rt = GetComponent<RectTransform>();

        // Make the object orange-transparent in Editor, invisible at runtime
        private void Update()
        {
            var graphic = GetComponent<Graphic>();
            if (graphic == null) return;
#if UNITY_EDITOR
            graphic.color = Application.isPlaying
                ? new UColor(0, 0, 0, 0)
                : new UColor(1f, 0.5f, 0.1f, 0.25f);
#else
            graphic.color = new UColor(0, 0, 0, 0);
#endif
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (_rt == null) _rt = GetComponent<RectTransform>();
            if (_rt == null) return;

            var corners = new Vector3[4];
            _rt.GetWorldCorners(corners);
            Vector3 center  = (corners[0] + corners[2]) * 0.5f;
            float   radiusW = Vector3.Distance(corners[0], corners[3]) * 0.5f;
            float   radiusH = Vector3.Distance(corners[0], corners[1]) * 0.5f;
            float   radius  = Mathf.Max(radiusW, radiusH);

            UnityEditor.Handles.color = new UColor(_previewR, _previewG, _previewB, _previewA);

            // Draw jagged circle using same noise logic as the shader
            Vector3 prev = Vector3.zero;
            for (int s = 0; s <= _segments; s++)
            {
                float   t      = (float)s / _segments;
                float   angle  = t * Mathf.PI * 2f;
                float   n      = SmoothNoise(new Vector2(Mathf.Cos(angle) * _noiseScale,
                                                          Mathf.Sin(angle) * _noiseScale));
                float   r      = radius * (1f + (n - 0.5f) * 2f * _noiseStrength);
                Vector3 pt     = center + new Vector3(Mathf.Cos(angle) * r,
                                                       Mathf.Sin(angle) * r, 0);
                if (s > 0) UnityEditor.Handles.DrawLine(prev, pt);
                prev = pt;
            }

            // Size label
            UnityEditor.Handles.Label(
                center + Vector3.up * (radius + 12),
                $"✦ MaskShape  {_rt.rect.width:0} × {_rt.rect.height:0} px  (MAX size)"
            );
        }

        private static float Hash(Vector2 p)
        {
            p = new Vector2(p.x - Mathf.Floor(p.x / 127.1f) * 127.1f,
                            p.y - Mathf.Floor(p.y / 311.7f) * 311.7f);
            float dot = p.x * p.x + p.x * p.y + p.y * p.y + 19.19f;
            return Mathf.Abs((p.x * dot) % 1f);
        }

        private static float SmoothNoise(Vector2 p)
        {
            Vector2 i = new Vector2(Mathf.Floor(p.x), Mathf.Floor(p.y));
            Vector2 f = p - i;
            Vector2 u = new Vector2(f.x * f.x * (3f - 2f * f.x),
                                    f.y * f.y * (3f - 2f * f.y));
            float a = Hash(i),
                  b = Hash(i + new Vector2(1, 0)),
                  c = Hash(i + new Vector2(0, 1)),
                  d = Hash(i + new Vector2(1, 1));
            return Mathf.Lerp(Mathf.Lerp(a, b, u.x), Mathf.Lerp(c, d, u.x), u.y);
        }
#endif
    }
}
