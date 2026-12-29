using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Aether.Sim
{
    [Serializable]
    public sealed class AetherClipMapping
    {
        public string clipId;
        public string layerType;       // OnThrottle, OffThrottle, Turbo, TractionControl, TyreSkid, TyreRolling, Wind, Bodywork, Startup, TurboFlutter, Backfire
        public float startRpm;
        public float endRpm;
        public float fadeInRpm;
        public float fadeOutRpm;
        public float autopitchRefRpm;
        public float volumeGain = 1f;
        public bool loop = true;
        public int fsb5SampleIndex;
        public long fsb5AlignedOffsetBytes;
    }

    [Serializable]
    public sealed class AetherAudioMapping
    {
        public string format = "AetherAudioPack";
        public int version = 1;
        public string carId;
        public string sourceBank;
        public bool enableBackfires;
        public float masterVolume = 0.88f;
        public float engineVolume = 0.78f;
        public List<AetherClipMapping> clips = new List<AetherClipMapping>();
    }

    public sealed class AetherLoadedAudioPack : IDisposable
    {
        public AetherAudioMapping Mapping { get; internal set; }
        public Dictionary<string, AudioClip> Clips { get; } = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);

        public AudioClip GetClip(string clipId)
        {
            if (string.IsNullOrEmpty(clipId)) return null;
            Clips.TryGetValue(clipId, out AudioClip c);
            return c;
        }

        public void Dispose()
        {
            foreach (var kv in Clips)
            {
                if (kv.Value != null)
                    UnityEngine.Object.Destroy(kv.Value);
            }
            Clips.Clear();
        }
    }

    /// <summary>
    /// Runtime reader & writer for Aether's proprietary '.aetheraud' binary audio pack format.
    /// Zero FMOD runtime dependency — loads both custom RPM/layer mappings and PCM16 audio
    /// streams directly into native Unity AudioClips in memory.
    /// </summary>
    public static class AetherAudioPackLoader
    {
        public const ushort FormatVersion = 1;
        public const ushort FlagPcm16 = 1 << 0;
        public const ushort FlagOgg   = 1 << 1;
        public const ushort FlagXor   = 1 << 2;

        public const byte CodecPcm16 = 0;
        public const byte CodecOgg   = 1;
        public const byte CodecWav   = 2;

        private static readonly byte[] Magic = { (byte)'A', (byte)'E', (byte)'T', (byte)'H' };
        private static readonly byte[] XorKey = Encoding.ASCII.GetBytes("AETHER_SYNTHONIC_2026_F1_SIM");

        public static byte[] XorTransform(byte[] input)
        {
            byte[] output = new byte[input.Length];
            int kl = XorKey.Length;
            for (int i = 0; i < input.Length; i++)
                output[i] = (byte)(input[i] ^ XorKey[i % kl]);
            return output;
        }

        public static AetherLoadedAudioPack LoadFromResources(string resourcePathWithoutExtension)
        {
            TextAsset asset = Resources.Load<TextAsset>(resourcePathWithoutExtension);
            if (asset == null)
            {
                Debug.LogWarning($"[AetherAudioPack] Resource '{resourcePathWithoutExtension}' not found.");
                return null;
            }
            byte[] bytes = asset.bytes;
            Resources.UnloadAsset(asset);
            return LoadFromBytes(bytes);
        }

        public static AetherLoadedAudioPack LoadFromFile(string fullPath)
        {
            if (!File.Exists(fullPath))
            {
                Debug.LogWarning($"[AetherAudioPack] File '{fullPath}' not found.");
                return null;
            }
            return LoadFromBytes(File.ReadAllBytes(fullPath));
        }

        public static AetherLoadedAudioPack LoadFromBytes(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length < 16)
                throw new InvalidDataException("Invalid .aetheraud pack (file too small).");

            using (MemoryStream ms = new MemoryStream(rawBytes, writable: false))
            using (BinaryReader br = new BinaryReader(ms, Encoding.UTF8))
            {
                byte[] magic = br.ReadBytes(4);
                if (magic[0] != Magic[0] || magic[1] != Magic[1] || magic[2] != Magic[2] || magic[3] != Magic[3])
                    throw new InvalidDataException("Invalid .aetheraud magic header (expected 'AETH').");

                ushort version = br.ReadUInt16();
                ushort flags = br.ReadUInt16();
                uint mappingLen = br.ReadUInt32();
                uint clipCount = br.ReadUInt32();

                if (version != FormatVersion)
                    throw new InvalidDataException($"Unsupported .aetheraud version {version}.");

                long remaining = rawBytes.Length - ms.Position;
                if (mappingLen > (ulong)remaining)
                    throw new InvalidDataException("Corrupt .aetheraud mapping length exceeds file size.");

                byte[] mapBytes = br.ReadBytes((int)mappingLen);
                if ((flags & FlagXor) != 0)
                    mapBytes = XorTransform(mapBytes);

                string json = Encoding.UTF8.GetString(mapBytes);
                AetherAudioMapping mapping = JsonUtility.FromJson<AetherAudioMapping>(json);

                if (clipCount > 2048)
                    throw new InvalidDataException($"Invalid .aetheraud clipCount ({clipCount}).");

                var entries = new List<(string id, byte codec, uint sr, ushort ch, uint scount, ulong off, uint len)>((int)clipCount);
                for (int i = 0; i < clipCount; i++)
                {
                    if (ms.Position + 4 > rawBytes.Length)
                        throw new InvalidDataException("Unexpected EOF in .aetheraud clip directory.");
                    uint rawIdLen = br.ReadUInt32();
                    if (rawIdLen > 1024 || ms.Position + rawIdLen + 23 > rawBytes.Length)
                        throw new InvalidDataException("Corrupt .aetheraud clip entry header.");
                    int idLen = (int)rawIdLen;
                    string cid = Encoding.UTF8.GetString(br.ReadBytes(idLen));
                    byte codec = br.ReadByte();
                    uint sr = br.ReadUInt32();
                    ushort ch = br.ReadUInt16();
                    uint scount = br.ReadUInt32();
                    ulong dataOff = br.ReadUInt64();
                    uint dataLen = br.ReadUInt32();
                    entries.Add((cid, codec, sr, ch, scount, dataOff, dataLen));
                }

                long blobStart = ms.Position;
                AetherLoadedAudioPack pack = new AetherLoadedAudioPack { Mapping = mapping };
                try
                {
                    foreach (var e in entries)
                    {
                        if (e.codec != CodecPcm16)
                        {
                            Debug.LogWarning($"[AetherAudioPack] Clip '{e.id}' uses codec {e.codec} (non-PCM16); rebuild pack as PCM16 for zero-dependency runtime loading.");
                            continue;
                        }

                        if (e.len < 2 || e.ch < 1 || e.ch > 8 || e.sr < 1 || e.sr > 384000)
                        {
                            Debug.LogWarning($"[AetherAudioPack] Skipping '{e.id}': invalid header (len={e.len}, ch={e.ch}, sr={e.sr}).");
                            continue;
                        }

                        ulong blobRemaining = rawBytes.Length > blobStart ? (ulong)(rawBytes.Length - blobStart) : 0UL;
                        if (e.off > blobRemaining || e.len > blobRemaining - e.off)
                            continue;
                        long absPos = blobStart + (long)e.off;

                        int channels = e.ch;
                        int frameBytes = 2 * channels;
                        if (e.len % (ulong)frameBytes != 0UL)
                        {
                            Debug.LogWarning($"[AetherAudioPack] Clip '{e.id}' has unaligned PCM16 length {e.len} for {channels} ch; truncating partial frame.");
                        }
                        int frames = (int)(e.len / (ulong)frameBytes);
                        if (frames <= 0) continue;

                        // Downmix multi-channel cockpit samples to balanced centered mono so L/R ears
                        // receive equal energy (fixes right-ear bias on asymmetric AC FMOD mic recordings)
                        float[] pcmMono = new float[frames];
                        const float invScale = 1f / 32768f;
                        float invCh = 1f / channels;
                        int byteIdx = (int)absPos;
                        for (int fr = 0; fr < frames; fr++)
                        {
                            float sum = 0f;
                            for (int ch = 0; ch < channels; ch++)
                            {
                                short sample = (short)(rawBytes[byteIdx] | (rawBytes[byteIdx + 1] << 8));
                                sum += sample * invScale;
                                byteIdx += 2;
                            }
                            pcmMono[fr] = sum * invCh;
                        }

                        AudioClip clip = AudioClip.Create(e.id, frames, 1, (int)e.sr, stream: false);
                        clip.SetData(pcmMono, 0);
                        pack.Clips[e.id] = clip;
                    }

                    return pack;
                }
                catch
                {
                    pack.Dispose();
                    throw;
                }
            }
        }
    }
}
