using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Aether.Sim
{
    /// <summary>
    /// Phase 4 Lightweight Runtime Mobile Profiling Badge (toggle with F4 or Inspector).
    /// Displays live FPS, frame time (ms), and active platform/physics Hz with near-zero overhead.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17RuntimePerfHud : MonoBehaviour
    {
        [SerializeField] private bool showPerfBadge = false;
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key toggleKey = Key.F4;
#endif
        [SerializeField] private KeyCode legacyToggleKey = KeyCode.F4;

        private float smoothedDt = 0.0167f;
        private GUIStyle badgeStyle;

        private void Awake()
        {
            useGUILayout = false;
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && kb[toggleKey].wasPressedThisFrame)
            {
                showPerfBadge = !showPerfBadge;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(legacyToggleKey))
            {
                showPerfBadge = !showPerfBadge;
            }
#endif

            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f && dt < 0.25f)
            {
                smoothedDt = Mathf.Lerp(smoothedDt, dt, 0.08f);
            }
#endif
        }

        private void OnGUI()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!showPerfBadge) return;

            if (badgeStyle == null)
            {
                badgeStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleLeft
                };
                badgeStyle.normal.textColor = new Color(0f, 1f, 0.52f, 1f);
            }

            float fps = 1f / Mathf.Max(0.0001f, smoothedDt);
            float ms = smoothedDt * 1000f;
            int physHz = Mathf.RoundToInt(1f / Mathf.Max(0.0005f, Time.fixedDeltaTime));

            Matrix4x4 prevMatrix = GUI.matrix;
            float uiScale = Mathf.Clamp(Screen.height / 720f, 0.85f, 2.2f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(uiScale, uiScale, 1f));
            GUI.Box(
                new Rect(14f, 14f, 230f, 26f),
                $" {fps:F0} FPS ({ms:F1} ms) | Fixed {physHz} Hz",
                badgeStyle);
            GUI.matrix = prevMatrix;
#endif
        }
    }
}
