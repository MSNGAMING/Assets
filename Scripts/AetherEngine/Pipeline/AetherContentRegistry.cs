using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aether.Pipeline
{
    [Serializable]
    public sealed class AetherRegisteredCar
    {
        public string carId;
        public string displayName;
        public string brand = "";
        public string carClass = "F1 2026";
        public string powerWeightSpec = "768 kg  •  400 kW ICE + 350 kW MGU-K  •  1.02 kg/kW";
        public string drivetrainSpec = "RWD  •  8-Speed Seamless (15 ms)  •  Active Aero Z/X";
        public string previewResourcePath = ""; // Copied from AC skins/<skin>/preview.jpg
        public string badgeResourcePath = "";   // Copied from AC ui/badge.png
        public string liveryResourcePath = "";  // Copied from AC skins/<skin>/livery.png
        public GameObject carPrefab;
    }

    [Serializable]
    public sealed class AetherRegisteredTrack
    {
        public string displayName;
        public string sceneName;
        public string country = "Circuit";
        public string circuitLength = "Custom";
        public string cornersLabel = "Track";
        public string mapResourcePath = "";     // Copied from AC map.png (used for minimap + menu preview)
        public string previewResourcePath = ""; // Copied from AC ui/preview.png
        public string outlineResourcePath = ""; // Copied from AC ui/outline.png

        // Exact Kunos Assetto Corsa data/map.ini projection parameters
        public bool hasMapIni;
        public float mapWidth;
        public float mapHeight;
        public float mapXOffset;
        public float mapZOffset;
        public float mapScaleFactor = 1f;
        public float mapMargin = 20f;
    }

    /// <summary>
    /// Central multi-car & multi-track catalog stored at Assets/Resources/AetherContentRegistry.asset.
    /// Automatically populated by Aether KN5 Studio (with AC map.png, map.ini, ui_track.json, ui_car.json,
    /// ui/badge.png, and skins/*/preview.jpg) and read at runtime by W17MainMenuController,
    /// W17CmrtTrackMapWidget, and W17GameSessionManager.
    /// </summary>
    [CreateAssetMenu(fileName = "AetherContentRegistry", menuName = "Aether Engine/Content Registry")]
    public sealed class AetherContentRegistry : ScriptableObject
    {
        public const string ResourcePath = "AetherContentRegistry";

        public List<AetherRegisteredCar> cars = new List<AetherRegisteredCar>();
        public List<AetherRegisteredTrack> tracks = new List<AetherRegisteredTrack>();

        public static AetherContentRegistry LoadRuntime()
        {
            return Resources.Load<AetherContentRegistry>(ResourcePath);
        }

        public AetherRegisteredCar FindCar(string carId)
        {
            if (string.IsNullOrEmpty(carId) || cars == null) return null;
            for (int i = 0; i < cars.Count; i++)
            {
                if (cars[i] != null && string.Equals(cars[i].carId, carId, StringComparison.OrdinalIgnoreCase))
                    return cars[i];
            }
            return null;
        }

        public AetherRegisteredTrack FindTrackByScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName) || tracks == null) return null;
            for (int i = 0; i < tracks.Count; i++)
            {
                if (tracks[i] != null &&
                    (string.Equals(tracks[i].sceneName, sceneName, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(tracks[i].displayName, sceneName, StringComparison.OrdinalIgnoreCase)))
                    return tracks[i];
            }
            // Fuzzy fallback if scene name contains registered track key (e.g. "Assen_GP" matches "Assen")
            string lower = sceneName.ToLowerInvariant();
            for (int i = 0; i < tracks.Count; i++)
            {
                var t = tracks[i];
                if (t == null) continue;
                if ((!string.IsNullOrEmpty(t.sceneName) && lower.Contains(t.sceneName.ToLowerInvariant())) ||
                    (!string.IsNullOrEmpty(t.displayName) && lower.Contains(t.displayName.ToLowerInvariant())))
                    return t;
            }
            return null;
        }
    }
}
