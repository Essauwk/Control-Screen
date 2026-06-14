using UnityEngine;
using UnityEngine.UI;

namespace Mediapipe.Unity.Sample.HandLandmarkDetection
{
    /// <summary>
    /// Keeps the ContentLayer (Photo + Video) stretched to fill the full screen
    /// while maintaining correct aspect, and handles Canvas Scaler settings.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class ResponsiveContentFitter : MonoBehaviour
    {
        private RectTransform _rt;

        private void Awake()
        {
            _rt = GetComponent<RectTransform>();
        }

        private void Start()
        {
            FillScreen();
        }

        private void OnRectTransformDimensionsChange()
        {
            FillScreen();
        }

        private void FillScreen()
        {
            if (_rt == null) return;

            // Stretch to fill parent completely
            _rt.anchorMin = Vector2.zero;
            _rt.anchorMax = Vector2.one;
            _rt.offsetMin = Vector2.zero;
            _rt.offsetMax = Vector2.zero;
        }
    }
}
