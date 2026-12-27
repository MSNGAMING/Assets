using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aether.Hud
{
    /// <summary>
    /// Universal HUD & Mobile Controls Layout Persister for Project Aether Engine v3.2.
    /// Captures and restores exact RectTransform anchorMin, anchorMax, anchoredPosition,
    /// sizeDelta, pivot, and localScale for EVERY top-level HUD widget and pedal button across
    /// W17_CMRT_HUD_Canvas and W17_Mobile_Controls_Canvas—so repositioned HUDs and custom pedals
    /// persist seamlessly across Play Mode, Android builds, and every newly added Track scene.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AetherHudLayoutPersister : MonoBehaviour
    {
        public const string PrefsKeyPrefix = "Aether_HudLayout_v1_";

        [Serializable]
        public struct WidgetRectSnapshot
        {
            public string RelativePath;
            public Vector2 AnchorMin;
            public Vector2 AnchorMax;
            public Vector2 AnchoredPosition;
            public Vector2 SizeDelta;
            public Vector2 Pivot;
            public Quaternion LocalRotation;
            public Vector3 LocalScale;
            public bool ActiveSelf;
        }

        [Serializable]
        private sealed class CanvasLayoutBundle
        {
            public string CanvasName;
            public List<WidgetRectSnapshot> Widgets = new List<WidgetRectSnapshot>();
        }

        [Header("Layout Persistence")]
        [SerializeField] private string layoutProfileKey = "";
        [SerializeField] private bool autoLoadOnStart = true;
        [SerializeField, Range(1, 3)] private int captureDepth = 2;
        [SerializeField] private bool restoreActiveState = false;

        private string ResolvedKey =>
            PrefsKeyPrefix + (string.IsNullOrWhiteSpace(layoutProfileKey) ? gameObject.name : layoutProfileKey.Trim());

        private void Start()
        {
            if (autoLoadOnStart)
                LoadSavedLayout();
        }

        /// <summary>
        /// Saves all current child widget positions, anchors, sizes, and scales on this Canvas
        /// to PlayerPrefs (works in both Editor via ContextMenu and Runtime).
        /// </summary>
        [ContextMenu("Aether/Save Current HUD & Pedal Layout")]
        public void SaveCurrentLayout()
        {
            CanvasLayoutBundle bundle = new CanvasLayoutBundle { CanvasName = gameObject.name };
            CaptureRecursive(transform, string.Empty, 0, bundle.Widgets);

            string json = JsonUtility.ToJson(bundle, false);
            PlayerPrefs.SetString(ResolvedKey, json);
            PlayerPrefs.Save();
            Debug.Log($"[AetherHudLayoutPersister] Saved {bundle.Widgets.Count} widget transforms for '{gameObject.name}'.");
        }

        /// <summary>
        /// Restores the saved HUD/Pedal layout if one exists for this Canvas.
        /// </summary>
        [ContextMenu("Aether/Load Saved HUD & Pedal Layout")]
        public bool LoadSavedLayout()
        {
            if (!PlayerPrefs.HasKey(ResolvedKey))
                return false;

            string json = PlayerPrefs.GetString(ResolvedKey, string.Empty);
            if (string.IsNullOrWhiteSpace(json))
                return false;

            CanvasLayoutBundle bundle = null;
            try
            {
                bundle = JsonUtility.FromJson<CanvasLayoutBundle>(json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AetherHudLayoutPersister] Ignoring corrupt layout JSON for '{gameObject.name}': {ex.Message}");
                return false;
            }
            if (bundle == null || bundle.Widgets == null || bundle.Widgets.Count == 0)
                return false;

            int applied = 0;
            for (int i = 0; i < bundle.Widgets.Count; i++)
            {
                WidgetRectSnapshot snap = bundle.Widgets[i];
                if (string.IsNullOrEmpty(snap.RelativePath)) continue;
                if (snap.RelativePath.IndexOf("SafeArea", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                Transform target = transform.Find(snap.RelativePath);
                if (target == null) continue;

                RectTransform rt = target as RectTransform;
                if (rt == null) continue;

                rt.anchorMin = snap.AnchorMin;
                rt.anchorMax = snap.AnchorMax;
                rt.pivot = snap.Pivot;
                rt.sizeDelta = snap.SizeDelta;
                rt.anchoredPosition = snap.AnchoredPosition;
                if (snap.LocalRotation.x != 0f || snap.LocalRotation.y != 0f || snap.LocalRotation.z != 0f || snap.LocalRotation.w != 0f)
                    rt.localRotation = snap.LocalRotation;
                rt.localScale = snap.LocalScale;
                if (restoreActiveState)
                    target.gameObject.SetActive(snap.ActiveSelf);
                applied++;
            }

            return applied > 0;
        }

        [ContextMenu("Aether/Reset Saved HUD & Pedal Layout")]
        public void ClearSavedLayout()
        {
            PlayerPrefs.DeleteKey(ResolvedKey);
            PlayerPrefs.Save();
            Debug.Log($"[AetherHudLayoutPersister] Cleared saved layout for '{gameObject.name}'.");
        }

        public static void SaveAllCanvasesInScene()
        {
            AetherHudLayoutPersister[] all = FindObjectsByType<AetherHudLayoutPersister>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
                all[i].SaveCurrentLayout();
        }

        private void CaptureRecursive(Transform parent, string prefix, int depth, List<WidgetRectSnapshot> output)
        {
            if (depth >= captureDepth) return;

            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                RectTransform rt = child as RectTransform;
                if (rt == null) continue;
                if (string.Equals(child.name, "SafeArea", StringComparison.OrdinalIgnoreCase)) continue;

                string rel = string.IsNullOrEmpty(prefix) ? child.name : (prefix + "/" + child.name);
                output.Add(new WidgetRectSnapshot
                {
                    RelativePath = rel,
                    AnchorMin = rt.anchorMin,
                    AnchorMax = rt.anchorMax,
                    AnchoredPosition = rt.anchoredPosition,
                    SizeDelta = rt.sizeDelta,
                    Pivot = rt.pivot,
                    LocalRotation = rt.localRotation,
                    LocalScale = rt.localScale,
                    ActiveSelf = child.gameObject.activeSelf
                });

                CaptureRecursive(child, rel, depth + 1, output);
            }
        }
    }
}
