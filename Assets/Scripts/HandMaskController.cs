using System.Collections;
using Mediapipe.Tasks.Vision.HandLandmarker;
using UnityEngine;
using UnityEngine.Video;
using UColor = UnityEngine.Color;
using UScreen = UnityEngine.Screen;
using UImage  = UnityEngine.UI.RawImage;
using UIImage = UnityEngine.UI.Image;
using URT     = UnityEngine.RenderTexture;

namespace Mediapipe.Unity.Sample.HandLandmarkDetection
{
    /// <summary>
    /// Renders the user's MaskShape sprite at each detected hand position
    /// onto a RenderTexture (using GL), then feeds that RT to the photo shader.
    ///
    /// The EXACT shape of the Image/Sprite placed on MaskShape in the Hierarchy
    /// is what appears as the mask — no procedural generation.
    ///
    /// Hand openness scales the mask size: fully open = MaskShape's full size,
    /// fully closed = mask disappears + video pauses.
    /// </summary>
    public class HandMaskController : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────────

        [Header("Layers")]
        [Tooltip("The RawImage that shows the photo (must use HandRevealMask material)")]
        [SerializeField] private UImage _photoImage;

        [Header("Video")]
        [SerializeField] private VideoPlayer _videoPlayer;

        [Header("Camera Preview")]
        [SerializeField] private UImage _cameraPreviewImage;

        [Header("Mask Shape Reference")]
        [Tooltip("Drag 'MaskShape' from the Hierarchy here. Its Image sprite = the mask shape. Its RectTransform size = the MAXIMUM mask size.")]
        [SerializeField] private RectTransform _maskShapeTemplate;

        [Header("Openness Thresholds")]
        [Tooltip("Above this openness → video plays + mask shows at full size")]
        [SerializeField, Range(0f, 1f)] private float _openThreshold  = 0.55f;
        [Tooltip("Below this openness → video stops + mask collapses")]
        [SerializeField, Range(0f, 1f)] private float _closeThreshold = 0.25f;
        [Tooltip("Minimum mask size fraction when hand just starts opening")]
        [SerializeField, Range(0f, 0.5f)] private float _minSizeFraction = 0.05f;
        [Tooltip("How fast mask size and position transitions animate")]
        [SerializeField] private float _smoothSpeed = 8f;

        // ── Shader prop IDs ────────────────────────────────────────────────────
        static readonly int PropMaskTex = Shader.PropertyToID("_MaskTex");

        // ── Internal state ─────────────────────────────────────────────────────
        private Material _maskMaterial;     // cloned photo material
        private Material _bakerMaterial;    // for GL-drawing the sprite to the RT
        private URT _maskRT;                // the baked mask RT

        private Vector4[] _current = new Vector4[4];
        private Vector4[] _target  = new Vector4[4];
        private bool _videoPrepared = false;  // set from background thread, consumed on main thread
        // Cached template metrics (updated every frame)
        private float    _tplHalfW_UV;  // half-width  of template in 0-1 UV
        private float    _tplHalfH_UV;  // half-height of template in 0-1 UV
        private Vector2  _spriteUV0;    // sprite bottom-left UV inside atlas
        private Vector2  _spriteUV1;    // sprite top-right  UV inside atlas
        private Texture  _shapeTex;     // sprite's texture (may be an atlas)

        // ── Landmark indices ───────────────────────────────────────────────────
        static readonly int[] TipIdx  = { 8, 12, 16, 20 };
        static readonly int[] BaseIdx = { 5,  9, 13, 17 };
        const int WRIST = 0;

        // ──────────────────────────────────────────────────────────────────────
        private void Awake()
        {
            // Clone photo material
            if (_photoImage?.material != null)
            {
                _maskMaterial = new Material(_photoImage.material);
                _photoImage.material = _maskMaterial;
            }

            // Init arrays
            for (int i = 0; i < 4; i++)
            {
                _current[i] = new Vector4(0.5f, 0.5f, 0f, 0f);
                _target[i]  = new Vector4(0.5f, 0.5f, 0f, 0f);
            }

            // Video: prepare immediately so RenderTexture fills on frame 1
            if (_videoPlayer != null)
            {
                _videoPlayer.isLooping    = true;
                _videoPlayer.playOnAwake  = false;
                _videoPlayer.prepareCompleted += OnVideoPrepared;
                _videoPlayer.loopPointReached += (vp) => { vp.time = 0; vp.Play(); }; // Guarantee loop
                _videoPlayer.Prepare();
            }
        }

        private void Start()
        {
            // Create mask RT (ARGB32 for wide compatibility)
            _maskRT = new URT(UScreen.width, UScreen.height, 0, RenderTextureFormat.ARGB32);
            _maskRT.name   = "HandMaskRT";
            _maskRT.Create();

            // Feed mask RT to the photo material
            _maskMaterial?.SetTexture(PropMaskTex, _maskRT);

            // Create GL baker material from the hidden shader
            var bakerShader = Shader.Find("Hidden/MaskBaker");
            if (bakerShader == null)
            {
                Debug.LogError("[HandMaskController] Hidden/MaskBaker shader not found!");
                return;
            }
            _bakerMaterial = new Material(bakerShader);

            // Cache sprite info from the template Image
            RefreshTextureInfo();
        }

        // Called on background thread — only set a flag!
        private void OnVideoPrepared(VideoPlayer vp)
        {
            // We just let it play continuously now, no need for the flag anymore,
            // but we can call Play from the main thread via Update just to be safe.
            _videoPrepared = true;
        }

        // ──────────────────────────────────────────────────────────────────────
        private void RefreshTextureInfo()
        {
            if (_maskShapeTemplate == null) return;

            var img = _maskShapeTemplate.GetComponent<UImage>();
            if (img?.texture == null)
            {
                // No texture → use a white square as the shape
                _shapeTex  = Texture2D.whiteTexture;
                _spriteUV0 = Vector2.zero;
                _spriteUV1 = Vector2.one;
                return;
            }

            _shapeTex = img.texture;

            // RawImage uses uvRect
            var r       = img.uvRect;
            _spriteUV0  = new Vector2(r.xMin, r.yMin);
            _spriteUV1  = new Vector2(r.xMax, r.yMax);
        }


        private void Update()
        {
            // Handle video prepare completion (must be done on main thread)
            if (_videoPrepared)
            {
                _videoPrepared = false;
                // Video is prepared — play it and NEVER stop it!
                _videoPlayer?.Play();
            }

            // Refresh texture in case user changes it at runtime
            RefreshTextureInfo();

            // Compute template half-size in 0-1 UV space from screen pixels
            if (_maskShapeTemplate != null && UScreen.width > 0 && UScreen.height > 0)
            {
                var corners = new Vector3[4];
                _maskShapeTemplate.GetWorldCorners(corners);
                // ScreenSpaceOverlay: world corners ARE screen pixels
                float w = Mathf.Abs(corners[2].x - corners[0].x);
                float h = Mathf.Abs(corners[2].y - corners[0].y);
                _tplHalfW_UV = w * 0.5f / UScreen.width;
                _tplHalfH_UV = h * 0.5f / UScreen.height;
            }

            // Smooth transitions
            for (int i = 0; i < 4; i++)
                _current[i] = Vector4.Lerp(_current[i], _target[i], Time.deltaTime * _smoothSpeed);
        }

        private void LateUpdate()
        {
            BakeMaskRT();
        }

        // ── GL Mask Baking ─────────────────────────────────────────────────────
        private void BakeMaskRT()
        {
            if (_maskRT == null || _bakerMaterial == null || _shapeTex == null) return;

            // Resize RT if screen changed
            if (_maskRT.width != UScreen.width || _maskRT.height != UScreen.height)
            {
                _maskRT.Release();
                _maskRT.width  = UScreen.width;
                _maskRT.height = UScreen.height;
                _maskRT.Create();
                _maskMaterial?.SetTexture(PropMaskTex, _maskRT);
            }

            var prevRT = URT.active;
            URT.active = _maskRT;

            // Clear to black (= no mask anywhere)
            GL.Clear(false, true, UColor.black);

            GL.PushMatrix();
            // GL.LoadOrtho: (0,0) = bottom-left,  (1,1) = top-right
            GL.LoadOrtho();

            _bakerMaterial.mainTexture = _shapeTex;
            _bakerMaterial.SetPass(0);

            for (int h = 0; h < 4; h++)
            {
                float sizeT = _current[h].z;   // 0 = hidden, 1 = full size
                if (sizeT < 0.001f) continue;

                float uvX = _current[h].x;
                float uvY = _current[h].y;
                float hw  = _tplHalfW_UV * sizeT;
                float hh  = _tplHalfH_UV * sizeT;

                float u0 = _spriteUV0.x, v0 = _spriteUV0.y;
                float u1 = _spriteUV1.x, v1 = _spriteUV1.y;

                GL.Begin(GL.QUADS);
                GL.Color(UColor.white);
                GL.TexCoord2(u0, v0);  GL.Vertex3(uvX - hw, uvY - hh, 0);
                GL.TexCoord2(u1, v0);  GL.Vertex3(uvX + hw, uvY - hh, 0);
                GL.TexCoord2(u1, v1);  GL.Vertex3(uvX + hw, uvY + hh, 0);
                GL.TexCoord2(u0, v1);  GL.Vertex3(uvX - hw, uvY + hh, 0);
                GL.End();
            }

            GL.PopMatrix();
            URT.active = prevRT;
        }

        // ── MediaPipe Callback ─────────────────────────────────────────────────
        public void OnHandLandmarkResult(HandLandmarkerResult result, Vector2Int imageSize)
        {
            if (result.handLandmarks == null || result.handLandmarks.Count == 0)
            {
                for (int i = 0; i < 4; i++) _target[i].z = 0f;
                return;
            }

            int count = Mathf.Min(result.handLandmarks.Count, 4);
            bool anyOpen = false;

            for (int h = 0; h < count; h++)
            {
                var lm = result.handLandmarks[h];

                // ── Palm center (wrist + 4 MCPs) ──
                float cx = 0f, cy = 0f;
                int[] palm = { 0, 5, 9, 13, 17 };
                foreach (int pi in palm) { cx += lm.landmarks[pi].x; cy += lm.landmarks[pi].y; }
                cx /= palm.Length;
                cy /= palm.Length;

                float uvX = cx;
                float uvY = 1f - cy;   // flip Y (MediaPipe top=0, UV bottom=0)

                // ── Openness ──
                float openness = ComputeOpenness(lm);
                float t        = Mathf.InverseLerp(_closeThreshold, _openThreshold, openness);
                float sizeT    = Mathf.Lerp(_minSizeFraction, 1f, t);

                _target[h] = new Vector4(uvX, uvY, sizeT, 0f);
                if (openness >= _openThreshold) anyOpen = true;
            }

            // Hide unused slots
            for (int h = count; h < 4; h++) _target[h].z = 0f;
        }

        // ── Hand Openness ──────────────────────────────────────────────────────
        private float ComputeOpenness(Mediapipe.Tasks.Components.Containers.NormalizedLandmarks lm)
        {
            float size = Vector2.Distance(
                new Vector2(lm.landmarks[WRIST].x, lm.landmarks[WRIST].y),
                new Vector2(lm.landmarks[9].x,     lm.landmarks[9].y));

            if (size < 0.001f) return 0f;

            float total = 0f;
            for (int f = 0; f < TipIdx.Length; f++)
                total += Vector2.Distance(
                    new Vector2(lm.landmarks[TipIdx[f]].x,  lm.landmarks[TipIdx[f]].y),
                    new Vector2(lm.landmarks[BaseIdx[f]].x, lm.landmarks[BaseIdx[f]].y)) / size;

            return total / TipIdx.Length;
        }

        // ──────────────────────────────────────────────────────────────────────
        private void OnDestroy()
        {
            if (_maskMaterial  != null) Destroy(_maskMaterial);
            if (_bakerMaterial != null) Destroy(_bakerMaterial);
            if (_maskRT        != null) { _maskRT.Release(); Destroy(_maskRT); }
        }
    }
}
