#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Aether.Sim;
using UnityEditor;
using UnityEngine;

namespace Aether.EditorTools
{
    /// <summary>
    /// Aether Audio Studio — Unity Editor tool to:
    /// 1. Import ANY FMOD Studio .bank file, rip out its embedded FSB5 binary, and parse
    ///    every clip with exact * 16 byte-offset alignment (rawOffset * 16 per FSB5 spec).
    /// 2. Edit Aether's custom RPM / layer telemetry mapping table interactively.
    /// 3. Package audio clips + mapping into ONE proprietary '.aetheraud.bytes' binary pack
    ///    (either directly from a PCM16 .bank or from any Unity AudioClip folder).
    /// </summary>
    public sealed class AetherAudioPackEditorWindow : EditorWindow
    {
        private static readonly string[] LayerOptions =
        {
            "OnThrottle", "OffThrottle", "Turbo", "TractionControl",
            "TyreSkid", "TyreRolling", "Wind", "Bodywork",
            "Startup", "TurboFlutter", "Backfire"
        };

        private static readonly int[] Fsb5FreqTable =
        {
            0, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000, 96000
        };

        private sealed class RippedFsb5Sample
        {
            public int Index;
            public string Name;
            public int SampleRate;
            public int Channels;
            public int PcmSamples;
            public long AlignedOffset; // rawOffset * 16 (FSB5 spec)
            public int DataLength;
            public byte[] RawPayload;
        }

        private string bankPath = "";
        private string clipFolderPath = "Assets/Resources/W17_Audio";
        private string carId = "W17_Mercedes_W15";
        private string outputPackPath = "Assets/Resources/W17_Audio/W17_Mercedes_W15.aetheraud.bytes";
        private bool enableBackfires = false;
        private bool xorProtectHeader = true;

        private string statusMessage = "Select an FMOD .bank file OR a Unity AudioClip folder to begin.";
        private int lastFsb5CodecMode = -1;
        private byte[] rippedFsb5Binary;
        private readonly List<RippedFsb5Sample> rippedSamples = new List<RippedFsb5Sample>();
        private readonly List<AetherClipMapping> editableMappings = new List<AetherClipMapping>();
        private readonly List<AudioClip> folderClips = new List<AudioClip>();
        private Vector2 scrollPos;

        [MenuItem("Tools/Aether Engine/4. Audio Studio (.bank -> .aetheraud)", false, 4)]
        public static void OpenWindow()
        {
            var win = GetWindow<AetherAudioPackEditorWindow>("Aether Audio Studio");
            win.minSize = new Vector2(780f, 520f);
            win.Show();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("AETHER AUDIO STUDIO — FMOD .bank Ripper & Proprietary .aetheraud Packer", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(statusMessage, MessageType.Info);

            EditorGUILayout.Space(6);
            carId = EditorGUILayout.TextField("Car ID", carId);
            outputPackPath = EditorGUILayout.TextField("Output .aetheraud Path", outputPackPath);

            EditorGUILayout.BeginHorizontal();
            enableBackfires = EditorGUILayout.ToggleLeft("Enable Backfires", enableBackfires, GUILayout.Width(160));
            xorProtectHeader = EditorGUILayout.ToggleLeft("XOR-Protect Mapping Header", xorProtectHeader, GUILayout.Width(220));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Source A: Rip Any FMOD .bank File (Exact *16 Offset Alignment)", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            bankPath = EditorGUILayout.TextField("FMOD .bank Path", bankPath);
            if (GUILayout.Button("Browse...", GUILayout.Width(85)))
            {
                string p = EditorUtility.OpenFilePanel("Select FMOD .bank File", "", "bank");
                if (!string.IsNullOrEmpty(p)) bankPath = p;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("1. Scan & Rip FSB5 (*16 Aligned)", GUILayout.Height(28)))
                ScanAndRipBank();
            using (new EditorGUI.DisabledScope(rippedFsb5Binary == null))
            {
                if (GUILayout.Button("Save Raw Ripped .fsb", GUILayout.Height(28), GUILayout.Width(180)))
                    SaveRippedFsbBinary();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Source B: Pack Unity AudioClip Folder Directly (Zero External Tools)", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            clipFolderPath = EditorGUILayout.TextField("Unity Folder", clipFolderPath);
            if (GUILayout.Button("Load Clips From Folder", GUILayout.Width(170)))
                LoadClipsFromUnityFolder();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(10);
            DrawMappingTable();

            EditorGUILayout.Space(8);
            using (new EditorGUI.DisabledScope(editableMappings.Count == 0))
            {
                if (GUILayout.Button("BUILD PROPRIETARY .aetheraud.bytes PACK", GUILayout.Height(36)))
                    BuildProprietaryPack();
            }
        }

        private void DrawMappingTable()
        {
            EditorGUILayout.LabelField($"Aether Telemetry Mapping Table ({editableMappings.Count} clips)", EditorStyles.boldLabel);
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos, GUILayout.MinHeight(190));

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("Clip ID", GUILayout.Width(165));
            GUILayout.Label("Layer Type", GUILayout.Width(115));
            GUILayout.Label("Start", GUILayout.Width(58));
            GUILayout.Label("End", GUILayout.Width(58));
            GUILayout.Label("RefRPM", GUILayout.Width(62));
            GUILayout.Label("Gain", GUILayout.Width(48));
            GUILayout.Label("Loop", GUILayout.Width(38));
            GUILayout.Label("*16 Offset", GUILayout.Width(90));
            EditorGUILayout.EndHorizontal();

            for (int i = 0; i < editableMappings.Count; i++)
            {
                AetherClipMapping m = editableMappings[i];
                EditorGUILayout.BeginHorizontal();
                m.clipId = EditorGUILayout.TextField(m.clipId, GUILayout.Width(165));
                int curLayer = Mathf.Max(0, Array.IndexOf(LayerOptions, m.layerType));
                int newLayer = EditorGUILayout.Popup(curLayer, LayerOptions, GUILayout.Width(115));
                m.layerType = LayerOptions[newLayer];
                m.startRpm = EditorGUILayout.FloatField(m.startRpm, GUILayout.Width(58));
                m.endRpm = EditorGUILayout.FloatField(m.endRpm, GUILayout.Width(58));
                m.autopitchRefRpm = EditorGUILayout.FloatField(m.autopitchRefRpm, GUILayout.Width(62));
                m.volumeGain = EditorGUILayout.FloatField(m.volumeGain, GUILayout.Width(48));
                m.loop = EditorGUILayout.Toggle(m.loop, GUILayout.Width(38));
                GUILayout.Label($"0x{m.fsb5AlignedOffsetBytes:X}", GUILayout.Width(90));
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndScrollView();
        }

        // =====================================================================
        // PURE-C# FMOD .bank FSB5 BINARY RIPPER + EXACT *16 OFFSET PARSER
        // =====================================================================
        private void ScanAndRipBank()
        {
            if (string.IsNullOrEmpty(bankPath) || !File.Exists(bankPath))
            {
                statusMessage = "ERROR: Please select a valid .bank file first.";
                return;
            }

            byte[] bank = File.ReadAllBytes(bankPath);
            int fsbIdx = FindBytes(bank, new byte[] { (byte)'F', (byte)'S', (byte)'B', (byte)'5' }, 0);
            if (fsbIdx < 0 || fsbIdx + 60 > bank.Length)
            {
                statusMessage = "ERROR: No embedded 'FSB5' binary found in this .bank file.";
                return;
            }

            uint version = BitConverter.ToUInt32(bank, fsbIdx + 4);
            uint numSamples = BitConverter.ToUInt32(bank, fsbIdx + 8);
            uint shdrSize = BitConverter.ToUInt32(bank, fsbIdx + 12);
            uint nameSize = BitConverter.ToUInt32(bank, fsbIdx + 16);
            uint dataSize = BitConverter.ToUInt32(bank, fsbIdx + 20);
            uint mode = BitConverter.ToUInt32(bank, fsbIdx + 24);
            int headerLen = version == 1 ? 60 : 64;
            if (numSamples > 4096)
            {
                statusMessage = $"ERROR: Corrupt FSB5 header (numSamples={numSamples} > 4096).";
                return;
            }
            long totalLenL = (long)headerLen + shdrSize + nameSize + dataSize;
            long availLen = bank.Length - (long)fsbIdx;
            if (totalLenL <= headerLen || totalLenL > availLen)
                totalLenL = availLen;
            int totalLen = (int)Math.Min(totalLenL, int.MaxValue);

            rippedFsb5Binary = new byte[totalLen];
            Buffer.BlockCopy(bank, fsbIdx, rippedFsb5Binary, 0, totalLen);
            lastFsb5CodecMode = (int)mode;

            long shdrStartL = headerLen;
            long nameStartL = Math.Min(rippedFsb5Binary.Length, shdrStartL + shdrSize);
            long dataStartL = Math.Min(rippedFsb5Binary.Length, nameStartL + nameSize);
            int shdrStart = (int)shdrStartL;
            int nameStart = (int)nameStartL;
            int dataStart = (int)dataStartL;

            int nameEnd = dataStart;
            string[] names = new string[numSamples];
            for (int i = 0; i < (int)numSamples; i++)
            {
                if (nameSize > 0 && (long)nameStart + (long)i * 4L + 4L <= nameEnd)
                {
                    uint rel = BitConverter.ToUInt32(rippedFsb5Binary, nameStart + i * 4);
                    long absL = (long)nameStart + rel;
                    if (absL >= nameStart && absL < nameEnd)
                    {
                        int abs = (int)absL;
                        int end = abs;
                        while (end < nameEnd && rippedFsb5Binary[end] != 0) end++;
                        names[i] = Encoding.UTF8.GetString(rippedFsb5Binary, abs, Math.Max(0, end - abs));
                    }
                    else
                    {
                        names[i] = $"sample_{i:000}";
                    }
                }
                else
                {
                    names[i] = $"sample_{i:000}";
                }
            }

            rippedSamples.Clear();
            folderClips.Clear();
            editableMappings.Clear();

            int cur = shdrStart;
            for (int i = 0; i < numSamples && cur + 8 <= nameStart; i++)
            {
                ulong meta = BitConverter.ToUInt64(rippedFsb5Binary, cur);
                cur += 8;

                bool hasNext = (meta & 1UL) != 0;
                int freqIdx = (int)((meta >> 1) & 0xFUL);
                int channels = ((meta >> 5) & 1UL) != 0 ? 2 : 1;
                long rawOffset = (long)((meta >> 6) & ((1UL << 28) - 1UL));
                long alignedOffset = rawOffset * 16L; // FSB5 spec stores sample offsets 16-byte aligned (<< 4)
                int pcmSamples = (int)((meta >> 34) & ((1UL << 30) - 1UL));
                int sr = (freqIdx >= 0 && freqIdx < Fsb5FreqTable.Length && Fsb5FreqTable[freqIdx] > 0) ? Fsb5FreqTable[freqIdx] : 48000;

                while (hasNext && cur + 4 <= nameStart)
                {
                    uint chunk = BitConverter.ToUInt32(rippedFsb5Binary, cur);
                    cur += 4;
                    hasNext = (chunk & 1U) != 0;
                    int chunkSize = (int)((chunk >> 1) & 0xFFFFFFU);
                    int chunkType = (int)((chunk >> 25) & 0x7FU);
                    if (chunkType == 1 && chunkSize >= 1 && cur < rippedFsb5Binary.Length)
                        channels = rippedFsb5Binary[cur];
                    else if (chunkType == 2 && chunkSize >= 4 && cur + 4 <= rippedFsb5Binary.Length)
                        sr = (int)BitConverter.ToUInt32(rippedFsb5Binary, cur);
                    cur += chunkSize;
                }

                rippedSamples.Add(new RippedFsb5Sample
                {
                    Index = i,
                    Name = names[i],
                    SampleRate = sr,
                    Channels = channels,
                    PcmSamples = pcmSamples,
                    AlignedOffset = alignedOffset,
                });
            }

            for (int i = 0; i < rippedSamples.Count; i++)
            {
                long nextOff = (i + 1 < rippedSamples.Count) ? rippedSamples[i + 1].AlignedOffset : dataSize;
                long spanLen = Math.Max(0L, nextOff - rippedSamples[i].AlignedOffset);
                if (mode == 2 && rippedSamples[i].PcmSamples > 0)
                {
                    long exactPcmBytes = (long)rippedSamples[i].PcmSamples * Math.Max(1, rippedSamples[i].Channels) * 2L;
                    if (exactPcmBytes > 0 && exactPcmBytes < spanLen)
                        spanLen = exactPcmBytes;
                }
                int len = (int)Math.Min(int.MaxValue, spanLen);
                rippedSamples[i].DataLength = len;
                long absData = dataStart + rippedSamples[i].AlignedOffset;
                if (absData >= dataStart && absData + len <= rippedFsb5Binary.Length && len > 0)
                {
                    rippedSamples[i].RawPayload = new byte[len];
                    Buffer.BlockCopy(rippedFsb5Binary, (int)absData, rippedSamples[i].RawPayload, 0, len);
                }

                editableMappings.Add(InferMapping(rippedSamples[i].Name, i, rippedSamples[i].AlignedOffset));
            }

            string codecName = mode == 2 ? "PCM16 (Direct C# Pack Ready!)" : (mode == 15 ? "FSB5 Vorbis (Save .fsb or use AetherBankToPackTool.py)" : $"Codec #{mode}");
            statusMessage = $"Ripped FSB5 @ 0x{fsbIdx:X} | {rippedSamples.Count} samples (*16 aligned) | Codec: {codecName}";
        }

        private void SaveRippedFsbBinary()
        {
            if (rippedFsb5Binary == null) return;
            string p = EditorUtility.SaveFilePanel("Save Ripped FSB5 Binary", "", carId + ".fsb", "fsb");
            if (!string.IsNullOrEmpty(p))
            {
                File.WriteAllBytes(p, rippedFsb5Binary);
                statusMessage = $"Saved raw FSB5 binary ({rippedFsb5Binary.Length / 1024f:F1} KB) -> {p}";
            }
        }

        private void LoadClipsFromUnityFolder()
        {
            if (!AssetDatabase.IsValidFolder(clipFolderPath))
            {
                statusMessage = $"ERROR: Folder '{clipFolderPath}' does not exist in Assets.";
                return;
            }

            rippedSamples.Clear();
            folderClips.Clear();
            editableMappings.Clear();

            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { clipFolderPath });
            Array.Sort(guids, (a, b) => string.CompareOrdinal(AssetDatabase.GUIDToAssetPath(a), AssetDatabase.GUIDToAssetPath(b)));
            int idx = 0;
            foreach (string g in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null) continue;
                folderClips.Add(clip);
                editableMappings.Add(InferMapping(clip.name, idx++, 0));
            }

            statusMessage = $"Loaded {folderClips.Count} Unity AudioClips from '{clipFolderPath}'. Ready to build PCM16 .aetheraud.bytes!";
        }

        private void BuildProprietaryPack()
        {
            var mapping = new AetherAudioMapping
            {
                format = "AetherAudioPack",
                version = AetherAudioPackLoader.FormatVersion,
                carId = carId,
                sourceBank = folderClips.Count > 0 ? clipFolderPath : Path.GetFileName(bankPath),
                enableBackfires = enableBackfires,
                masterVolume = 0.88f,
                engineVolume = 0.78f,
                clips = new List<AetherClipMapping>(editableMappings),
            };

            var payloads = new List<(string id, byte codec, uint sr, ushort ch, uint scount, byte[] bytes)>();

            if (folderClips.Count > 0)
            {
                for (int i = 0; i < folderClips.Count; i++)
                {
                    AudioClip c = folderClips[i];
                    if (c == null || c.samples <= 0 || c.channels <= 0)
                        continue;
                    if (c.loadType != AudioClipLoadType.DecompressOnLoad)
                    {
                        statusMessage = $"ERROR: '{c.name}' must use Load Type = Decompress On Load before packing.";
                        Debug.LogError($"[AetherAudioPack] {statusMessage}");
                        return;
                    }
                    c.LoadAudioData();
                    float[] data = new float[c.samples * c.channels];
                    if (!c.GetData(data, 0))
                    {
                        statusMessage = $"ERROR: GetData() failed for '{c.name}'; refusing to pack silent zeros.";
                        Debug.LogError($"[AetherAudioPack] {statusMessage}");
                        return;
                    }
                    byte[] pcm16 = new byte[data.Length * 2];
                    for (int s = 0; s < data.Length; s++)
                    {
                        short v = (short)Mathf.Clamp(Mathf.RoundToInt(data[s] * 32767f), -32768, 32767);
                        pcm16[s * 2] = (byte)(v & 0xFF);
                        pcm16[s * 2 + 1] = (byte)((v >> 8) & 0xFF);
                    }
                    payloads.Add((editableMappings[i].clipId, AetherAudioPackLoader.CodecPcm16, (uint)c.frequency, (ushort)c.channels, (uint)c.samples, pcm16));
                }
            }
            else if (rippedSamples.Count > 0)
            {
                if (lastFsb5CodecMode != 2)
                {
                    EditorUtility.DisplayDialog(
                        "FSB5 Vorbis Bank Detected",
                        "This .bank uses FMOD Vorbis compression (Codec 15). Run 'AetherBankToPackTool.py --bank <file.bank>' " +
                        "(or load your extracted .ogg/.wav clips via Source B) to build the PCM16 .aetheraud.bytes pack.",
                        "OK");
                    return;
                }

                for (int i = 0; i < rippedSamples.Count; i++)
                {
                    var s = rippedSamples[i];
                    if (s.RawPayload == null || s.RawPayload.Length == 0) continue;
                    payloads.Add((editableMappings[i].clipId, AetherAudioPackLoader.CodecPcm16, (uint)s.SampleRate, (ushort)s.Channels, (uint)s.PcmSamples, s.RawPayload));
                }
            }

            if (payloads.Count == 0)
            {
                statusMessage = "ERROR: No audio payloads to pack.";
                return;
            }

            byte[] mapBytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(mapping));
            ushort flags = AetherAudioPackLoader.FlagPcm16;
            if (xorProtectHeader)
            {
                flags |= AetherAudioPackLoader.FlagXor;
                mapBytes = AetherAudioPackLoader.XorTransform(mapBytes);
            }

            if (!outputPackPath.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase))
                outputPackPath += ".bytes";

            string dir = Path.GetDirectoryName(outputPackPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            using (FileStream fs = File.Create(outputPackPath))
            using (BinaryWriter bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                bw.Write(new byte[] { (byte)'A', (byte)'E', (byte)'T', (byte)'H' });
                bw.Write(AetherAudioPackLoader.FormatVersion);
                bw.Write(flags);
                bw.Write((uint)mapBytes.Length);
                bw.Write((uint)payloads.Count);
                bw.Write(mapBytes);

                ulong off = 0;
                foreach (var p in payloads)
                {
                    byte[] idBytes = Encoding.UTF8.GetBytes(p.id);
                    bw.Write((uint)idBytes.Length);
                    bw.Write(idBytes);
                    bw.Write(p.codec);
                    bw.Write(p.sr);
                    bw.Write(p.ch);
                    bw.Write(p.scount);
                    bw.Write(off);
                    bw.Write((uint)p.bytes.Length);
                    off += (ulong)p.bytes.Length;
                }

                foreach (var p in payloads)
                    bw.Write(p.bytes);
            }

            AssetDatabase.Refresh();
            float kb = new FileInfo(outputPackPath).Length / 1024f;
            statusMessage = $"SUCCESS! Built proprietary '{outputPackPath}' ({payloads.Count} clips, {kb:F1} KB).";
            Debug.Log($"[Aether Audio Studio] {statusMessage}");
        }

        private static int FindBytes(byte[] haystack, byte[] needle, int start)
        {
            for (int i = start; i <= haystack.Length - needle.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { ok = false; break; }
                }
                if (ok) return i;
            }
            return -1;
        }

        private static bool HasToken(string lowerName, string token)
        {
            if (string.IsNullOrEmpty(lowerName) || string.IsNullOrEmpty(token)) return false;
            int idx = 0;
            while ((idx = lowerName.IndexOf(token, idx, StringComparison.Ordinal)) >= 0)
            {
                bool leftOk = idx == 0 || !char.IsLetterOrDigit(lowerName[idx - 1]);
                int end = idx + token.Length;
                bool rightOk = end >= lowerName.Length || !char.IsLetterOrDigit(lowerName[end]);
                if (leftOk && rightOk) return true;
                idx += 1;
            }
            return false;
        }

        private static AetherClipMapping InferMapping(string clipId, int idx, long alignedOffset)
        {
            string n = (clipId ?? "").ToLowerInvariant();
            var m = new AetherClipMapping
            {
                clipId = clipId,
                layerType = "OnThrottle",
                startRpm = 0f,
                endRpm = 20000f,
                fadeInRpm = 400f,
                fadeOutRpm = 400f,
                autopitchRefRpm = 0f,
                volumeGain = 1f,
                loop = true,
                fsb5SampleIndex = idx,
                fsb5AlignedOffsetBytes = alignedOffset,
            };

            if (HasToken(n, "backfire"))      { m.layerType = "Backfire"; m.loop = false; }
            else if (HasToken(n, "startup"))  { m.layerType = "Startup"; m.loop = false; }
            else if (HasToken(n, "flutter"))  { m.layerType = "TurboFlutter"; m.loop = false; }
            else if (HasToken(n, "turbo"))    { m.layerType = "Turbo"; }
            else if (HasToken(n, "traction")) { m.layerType = "TractionControl"; }
            else if (HasToken(n, "skid"))     { m.layerType = "TyreSkid"; }
            else if (HasToken(n, "rolling"))  { m.layerType = "TyreRolling"; }
            else if (HasToken(n, "wind"))     { m.layerType = "Wind"; }
            else if (HasToken(n, "bodywork")) { m.layerType = "Bodywork"; }
            else if (HasToken(n, "off") || HasToken(n, "downshift"))
            {
                m.layerType = "OffThrottle";
                if (HasToken(n, "very_low"))       { m.startRpm = 4200; m.endRpm = 6800;  m.autopitchRefRpm = 6300; }
                else if (HasToken(n, "low"))       { m.startRpm = 6200; m.endRpm = 8600;  m.autopitchRefRpm = 8200; }
                else if (HasToken(n, "mid"))       { m.startRpm = 8000; m.endRpm = 9800;  m.autopitchRefRpm = 9100; }
                else if (HasToken(n, "high"))      { m.startRpm = 9204; m.endRpm = 10800; m.autopitchRefRpm = 10700; }
                else if (HasToken(n, "downshift")) { m.startRpm = 10600; m.endRpm = 20000; m.autopitchRefRpm = 10700; }
            }
            else
            {
                m.layerType = "OnThrottle";
                if (HasToken(n, "second_phase"))   { m.startRpm = 2000; m.endRpm = 3200;  m.autopitchRefRpm = 0; }
                else if (HasToken(n, "idle"))      { m.startRpm = 3200; m.endRpm = 4600;  m.autopitchRefRpm = 4000; }
                else if (HasToken(n, "low"))       { m.startRpm = 4200; m.endRpm = 8600;  m.autopitchRefRpm = 6500; }
                else if (HasToken(n, "mid"))       { m.startRpm = 7400; m.endRpm = 10200; m.autopitchRefRpm = 10000; }
                else if (HasToken(n, "upshift"))   { m.startRpm = 9800; m.endRpm = 11600; m.autopitchRefRpm = 10390; }
                else if (HasToken(n, "very_high")) { m.startRpm = 11200; m.endRpm = 20000; m.autopitchRefRpm = 12000; }
            }
            return m;
        }
    }
}
#endif
