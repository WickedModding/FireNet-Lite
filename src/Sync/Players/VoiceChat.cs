using System;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UltrakillFullMP.Sync.Players
{
    internal static class ImaAdpcmCodec
    {
        private static readonly int[] IndexTable =
        {
            -1, -1, -1, -1, 2, 4, 6, 8,
            -1, -1, -1, -1, 2, 4, 6, 8
        };

        private static readonly int[] StepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17,
            19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
            50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
            130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
            337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
            876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
            2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
            5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        };

        public static int Encode(float[] pcm, int offset, int count, byte[] outBytes, ref int predictor, ref int stepIndex, out short headerPredictor, out byte headerStepIndex)
        {
            if (count <= 0)
            {
                headerPredictor = (short)predictor;
                headerStepIndex = (byte)stepIndex;
                return 0;
            }

            // Self-contained frame header: first sample initializes predictor
            int firstSample = FloatToPcm16(pcm[offset]);
            predictor = firstSample;
            stepIndex = Mathf.Clamp(stepIndex, 0, 88);
            headerPredictor = (short)predictor;
            headerStepIndex = (byte)stepIndex;

            int outLen = (count + 1) >> 1;
            int outIdx = 0;
            int pred = predictor;
            int idx = stepIndex;

            for (int i = 0; i < count; i++)
            {
                int sample = FloatToPcm16(pcm[offset + i]);
                int step = StepTable[idx];
                int diff = sample - pred;
                int code = 0;
                if (diff < 0)
                {
                    code = 8;
                    diff = -diff;
                }

                int delta = step >> 3;
                if (diff >= step) { code |= 4; diff -= step; delta += step; }
                step >>= 1;
                if (diff >= step) { code |= 2; diff -= step; delta += step; }
                step >>= 1;
                if (diff >= step) { code |= 1; delta += step; }

                if ((code & 8) != 0) pred -= delta;
                else pred += delta;
                if (pred > 32767) pred = 32767;
                else if (pred < -32768) pred = -32768;

                idx += IndexTable[code];
                if (idx < 0) idx = 0;
                else if (idx > 88) idx = 88;

                if ((i & 1) == 0)
                {
                    outBytes[outIdx] = (byte)(code & 0x0F);
                }
                else
                {
                    outBytes[outIdx] |= (byte)((code & 0x0F) << 4);
                    outIdx++;
                }
            }

            predictor = pred;
            stepIndex = idx;
            return outLen;
        }

        public static int Decode(byte[] adpcm, int byteCount, int sampleCount, short headerPredictor, byte headerStepIndex, float[] outPcm)
        {
            if (sampleCount <= 0 || byteCount <= 0 || outPcm == null) return 0;
            int count = Mathf.Min(sampleCount, Mathf.Min(outPcm.Length, byteCount * 2));
            int pred = headerPredictor;
            int idx = Mathf.Clamp(headerStepIndex, 0, 88);

            for (int i = 0; i < count; i++)
            {
                byte b = adpcm[i >> 1];
                int code = (i & 1) == 0 ? (b & 0x0F) : ((b >> 4) & 0x0F);
                int step = StepTable[idx];
                int delta = step >> 3;
                if ((code & 4) != 0) delta += step;
                if ((code & 2) != 0) delta += step >> 1;
                if ((code & 1) != 0) delta += step >> 2;

                if ((code & 8) != 0) pred -= delta;
                else pred += delta;
                if (pred > 32767) pred = 32767;
                else if (pred < -32768) pred = -32768;

                idx += IndexTable[code];
                if (idx < 0) idx = 0;
                else if (idx > 88) idx = 88;

                outPcm[i] = pred * (1f / 32768f);
            }
            return count;
        }

        private static int FloatToPcm16(float s)
        {
            if (s > 1f) s = 1f;
            else if (s < -1f) s = -1f;
            int v = (int)(s * 32767f);
            if (v > 32767) return 32767;
            if (v < -32768) return -32768;
            return v;
        }
    }

    public sealed class VoiceStreamPlayer : MonoBehaviour
    {
        private const int RingSize = 16384; // ~1.02s at 16 kHz (power of 2)
        private const int RingMask = RingSize - 1;
        private const int PreBufferSamples = 960; // ~60 ms jitter cushion

        private readonly float[] _ring = new float[RingSize];
        private int _writePos;
        private int _readPos;
        private double _readFrac;
        private bool _playing;
        private float _lastSample;
        private int _inputSampleRate = 16000;
        private int _outputSampleRate = 48000;
        private volatile float _volume = 1.0f;

        public AudioSource Source { get; private set; }
        public float Volume { get => _volume; set => _volume = Mathf.Clamp(value, 0f, 2f); }
        public int InputSampleRate { get => _inputSampleRate; set => _inputSampleRate = Mathf.Clamp(value, 8000, 48000); }

        private void Awake()
        {
            _outputSampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            Source = gameObject.AddComponent<AudioSource>();
            Source.playOnAwake = false;
            Source.loop = true;
            Source.spatialBlend = 0f;
            Source.minDistance = 4f;
            Source.maxDistance = 45f;
            Source.rolloffMode = AudioRolloffMode.Linear;
            Source.ignoreListenerPause = true;
            Source.volume = 1f;

            // Silent carrier clip so OnAudioFilterRead runs continuously in Unity's audio thread
            AudioClip carrier = AudioClip.Create("UKMP_VoiceCarrier", 4096, 1, _outputSampleRate, false);
            carrier.hideFlags = HideFlags.HideAndDontSave;
            Source.clip = carrier;
            Source.Play();
        }

        public void PushSamples(float[] samples, int count, int sampleRate)
        {
            if (samples == null || count <= 0) return;
            _inputSampleRate = Mathf.Clamp(sampleRate, 8000, 48000);

            int r = Volatile.Read(ref _readPos);
            int w = Volatile.Read(ref _writePos);
            int avail = (w - r) & RingMask;

            // Prevent overrun if audio thread stalled: drop oldest samples cleanly
            if (avail + count >= RingSize - 64)
            {
                int skip = (avail + count) - (RingSize - 256);
                if (skip > 0)
                {
                    r = (r + skip) & RingMask;
                    Volatile.Write(ref _readPos, r);
                }
            }

            for (int i = 0; i < count; i++)
            {
                _ring[w] = samples[i];
                w = (w + 1) & RingMask;
            }
            Volatile.Write(ref _writePos, w);
        }

        public void Clear()
        {
            int w = Volatile.Read(ref _writePos);
            Volatile.Write(ref _readPos, w);
            _playing = false;
            _readFrac = 0.0;
            _lastSample = 0f;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (data == null || data.Length == 0 || channels <= 0) return;
            int frames = data.Length / channels;
            int w = Volatile.Read(ref _writePos);
            int r = Volatile.Read(ref _readPos);
            int avail = (w - r) & RingMask;

            if (!_playing)
            {
                if (avail < PreBufferSamples)
                {
                    // Output silence until pre-buffer fills
                    for (int i = 0; i < data.Length; i++) data[i] = 0f;
                    return;
                }
                _playing = true;
                _readFrac = 0.0;
            }

            double step = (double)_inputSampleRate / Math.Max(8000, _outputSampleRate);
            float vol = _volume;

            for (int f = 0; f < frames; f++)
            {
                float sample;
                if (avail >= 2)
                {
                    float s0 = _ring[r];
                    float s1 = _ring[(r + 1) & RingMask];
                    sample = s0 + (float)_readFrac * (s1 - s0);
                    _lastSample = sample;

                    _readFrac += step;
                    int adv = (int)_readFrac;
                    if (adv > 0)
                    {
                        if (adv > avail - 1) adv = avail - 1;
                        r = (r + adv) & RingMask;
                        avail -= adv;
                        _readFrac -= adv;
                    }
                }
                else
                {
                    // Smooth decay to zero on underrun to avoid clicks
                    _lastSample *= 0.92f;
                    sample = _lastSample;
                    if (Math.Abs(_lastSample) < 0.0005f)
                    {
                        _lastSample = 0f;
                        _playing = false;
                    }
                }

                float outVal = Mathf.Clamp(sample * vol, -1f, 1f);
                int baseIdx = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    data[baseIdx + c] = outVal;
                }
            }

            Volatile.Write(ref _readPos, r);
        }

        private void OnDestroy()
        {
            if (Source != null && Source.clip != null)
            {
                Destroy(Source.clip);
            }
        }
    }

    public struct VoiceSpeakerInfo
    {
        public string Name;
        public Color32 AccentColor;
        public bool IsLocal;
        public bool IsMuted;
        public string Tag;
        public float Level;
    }

    public sealed class VoiceChatManager
    {
        public const int SampleRate = 16000;
        public const int FrameSamples = 640; // 40 ms @ 16 kHz -> 320 bytes IMA ADPCM
        private const int MicBufferSeconds = 2;
        private const float PttReleaseTailSec = 0.18f;
        private const float SpeakingHoldSec = 0.35f;

        private sealed class PeerVoiceChannel
        {
            public byte PeerId;
            public GameObject Go;
            public VoiceStreamPlayer Player;
            public ushort LastSeq;
            public bool HasSeq;
            public float LastRxTime = -100f;
            public float SmoothedRms;
        }

        private readonly SessionManager _session;
        private readonly PlayerSyncManager _players;
        private readonly Dictionary<byte, PeerVoiceChannel> _peers = new Dictionary<byte, PeerVoiceChannel>();

        // Mic capture state
        private AudioClip _micClip;
        private string _activeMicDevice;
        private bool _micStarted;
        private bool _loggedNoMic;
        private int _micLastReadPos;
        private readonly float[] _micReadBuf = new float[FrameSamples * 4];
        private readonly float[] _frameAccum = new float[FrameSamples];
        private int _frameAccumCount;
        private readonly byte[] _encodeBuf = new byte[(FrameSamples + 1) / 2 + 8];
        private readonly float[] _decodeBuf = new float[FrameSamples * 2];
        private int _encPredictor;
        private int _encStepIndex;
        private ushort _txSeq;

        // Activation state
        private bool _toggleTalking;
        private float _pttReleaseUntil = -100f;
        private bool _isTransmitting;
        private float _localMicRms;

        // Telemetry for UI & AutoTest
        public bool IsTransmitting => _isTransmitting;
        public bool IsToggleActive => _toggleTalking;
        public bool HasMicrophone => _micStarted || (Microphone.devices != null && Microphone.devices.Length > 0);
        public string ActiveMicDevice => _activeMicDevice ?? "";
        public float LocalMicLevel => _localMicRms;
        public int PacketsSent { get; private set; }
        public int PacketsReceived { get; private set; }
        public float LastDecodedRms { get; private set; }
        public bool IsRebindingKey { get; set; }

        public bool VoiceEnabled
        {
            get => Plugin.ModCfg == null || Plugin.ModCfg.VoiceEnabled.Value;
            set
            {
                if (Plugin.ModCfg != null) Plugin.ModCfg.VoiceEnabled.Value = value;
                if (!value)
                {
                    _toggleTalking = false;
                    _isTransmitting = false;
                    StopMicrophone();
                }
            }
        }

        public VoiceActivationMode ActivationMode
        {
            get => Plugin.ModCfg != null ? Plugin.ModCfg.VoiceMode.Value : VoiceActivationMode.PushToTalk;
            set
            {
                if (Plugin.ModCfg != null) Plugin.ModCfg.VoiceMode.Value = value;
                _toggleTalking = false;
                _pttReleaseUntil = -100f;
            }
        }

        public KeyCode VoiceKey
        {
            get => Plugin.ModCfg != null ? Plugin.ModCfg.VoiceKey.Value : KeyCode.V;
            set { if (Plugin.ModCfg != null) Plugin.ModCfg.VoiceKey.Value = value; }
        }

        public float VoiceVolume
        {
            get => Plugin.ModCfg != null ? Mathf.Clamp(Plugin.ModCfg.VoiceVolume.Value, 0f, 2f) : 1f;
            set
            {
                float v = Mathf.Clamp(value, 0f, 2f);
                if (Plugin.ModCfg != null) Plugin.ModCfg.VoiceVolume.Value = v;
                foreach (var kv in _peers)
                {
                    if (kv.Value?.Player != null) kv.Value.Player.Volume = v;
                }
            }
        }

        public bool Proximity3D
        {
            get => Plugin.ModCfg != null && Plugin.ModCfg.VoiceProximity.Value;
            set
            {
                if (Plugin.ModCfg != null) Plugin.ModCfg.VoiceProximity.Value = value;
                UpdatePeerSpatialModes();
            }
        }

        public string SelectedMicDevice
        {
            get => Plugin.ModCfg != null ? (Plugin.ModCfg.VoiceMicDevice.Value ?? "") : "";
            set
            {
                string next = value ?? "";
                if (Plugin.ModCfg != null) Plugin.ModCfg.VoiceMicDevice.Value = next;
                if (_micStarted && _activeMicDevice != next)
                {
                    StopMicrophone();
                }
            }
        }

        public VoiceChatManager(SessionManager session, PlayerSyncManager players)
        {
            _session = session;
            _players = players;
            _session.RegisterHandler(PacketType.VoiceData, OnVoiceDataReceived);
            _session.OnPlayerLeft += HandlePlayerLeft;
            _session.OnSessionChanged += HandleSessionChanged;
        }

        public void OnSceneLoaded()
        {
            // Keep peer voice channels alive across scene loads (DontDestroyOnLoad), just clear stale audio buffers
            foreach (var kv in _peers)
            {
                kv.Value?.Player?.Clear();
            }
        }

        private void HandlePlayerLeft(byte peerId, string reason)
        {
            if (_peers.TryGetValue(peerId, out PeerVoiceChannel ch))
            {
                if (ch?.Go != null) UnityEngine.Object.Destroy(ch.Go);
                _peers.Remove(peerId);
            }
        }

        private void HandleSessionChanged()
        {
            if (!_session.IsActive)
            {
                _toggleTalking = false;
                _isTransmitting = false;
                StopMicrophone();
                DestroyAllPeers();
            }
        }

        public static string[] GetAvailableMicrophones()
        {
            try
            {
                string[] devs = Microphone.devices;
                return devs ?? new string[0];
            }
            catch
            {
                return new string[0];
            }
        }

        private bool IsTextInputFocused()
        {
            if (IsRebindingKey) return true;
            if (MpRuntime.Instance?.UI != null && MpRuntime.Instance.UI.IsChatOpen) return true;
            EventSystem es = EventSystem.current;
            if (es != null && es.currentSelectedGameObject != null)
            {
                TMP_InputField tmp = es.currentSelectedGameObject.GetComponent<TMP_InputField>();
                if (tmp != null && tmp.isFocused) return true;
                UnityEngine.UI.InputField legacy = es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>();
                if (legacy != null && legacy.isFocused) return true;
            }
            return false;
        }

        public void Update()
        {
            bool connected = _session.IsConnected;
            bool enabled = VoiceEnabled;

            if (!connected || !enabled)
            {
                _isTransmitting = false;
                _localMicRms = 0f;
                if (_micStarted) StopMicrophone();
                return;
            }

            // Update 3D spatial positions of active speakers
            UpdatePeerSpatialModes();

            // Handle Push-to-Talk vs Toggle-to-Talk input
            bool blockInput = IsTextInputFocused() || (MpRuntime.Instance?.UI?.IsPanelOpen == true);
            KeyCode key = VoiceKey;
            float now = Time.realtimeSinceStartup;

            if (ActivationMode == VoiceActivationMode.PushToTalk)
            {
                _toggleTalking = false;
                bool held = !blockInput && key != KeyCode.None && Input.GetKey(key);
                if (held)
                {
                    _pttReleaseUntil = now + PttReleaseTailSec;
                }
                _isTransmitting = held || now < _pttReleaseUntil;
            }
            else
            {
                if (!blockInput && key != KeyCode.None && Input.GetKeyDown(key))
                {
                    _toggleTalking = !_toggleTalking;
                }
                _isTransmitting = _toggleTalking;
            }

            if (_isTransmitting)
            {
                EnsureMicrophoneStarted();
                if (_micStarted)
                {
                    PumpMicrophoneAndSend();
                }
            }
            else
            {
                _localMicRms = Mathf.Lerp(_localMicRms, 0f, Time.unscaledDeltaTime * 12f);
                // Keep read cursor up-to-date while muted so unmuting never sends stale buffered audio
                if (_micStarted && _micClip != null)
                {
                    int pos = GetSafeMicPosition();
                    if (pos >= 0) _micLastReadPos = pos;
                    _frameAccumCount = 0;
                }
            }
        }

        private void EnsureMicrophoneStarted()
        {
            if (_micStarted && _micClip != null) return;
            try
            {
                string[] devices = Microphone.devices;
                if (devices == null || devices.Length == 0)
                {
                    if (!_loggedNoMic)
                    {
                        _loggedNoMic = true;
                        Plugin.Log?.LogInfo("[Voice] No microphone detected; receive-only mode active.");
                    }
                    return;
                }

                string desired = SelectedMicDevice;
                string deviceToUse = null; // null = system default
                if (!string.IsNullOrEmpty(desired))
                {
                    for (int i = 0; i < devices.Length; i++)
                    {
                        if (string.Equals(devices[i], desired, StringComparison.OrdinalIgnoreCase))
                        {
                            deviceToUse = devices[i];
                            break;
                        }
                    }
                }

                _micClip = Microphone.Start(deviceToUse, true, MicBufferSeconds, SampleRate);
                if (_micClip == null)
                {
                    Plugin.Log?.LogWarning($"[Voice] Microphone.Start returned null for '{deviceToUse ?? "Default"}'.");
                    return;
                }
                _activeMicDevice = deviceToUse ?? "";
                _micStarted = true;
                _loggedNoMic = false;
                _micLastReadPos = 0;
                _frameAccumCount = 0;
                _encPredictor = 0;
                _encStepIndex = 0;
                Plugin.Log?.LogInfo($"[Voice] Microphone started: '{(string.IsNullOrEmpty(_activeMicDevice) ? "Default" : _activeMicDevice)}' ({SampleRate} Hz).");
            }
            catch (Exception ex)
            {
                if (!_loggedNoMic)
                {
                    _loggedNoMic = true;
                    Plugin.Log?.LogWarning($"[Voice] Failed to start microphone: {ex.Message}");
                }
            }
        }

        private int GetSafeMicPosition()
        {
            try
            {
                string dev = string.IsNullOrEmpty(_activeMicDevice) ? null : _activeMicDevice;
                return Microphone.GetPosition(dev);
            }
            catch
            {
                return -1;
            }
        }

        private void StopMicrophone()
        {
            if (!_micStarted) return;
            try
            {
                string dev = string.IsNullOrEmpty(_activeMicDevice) ? null : _activeMicDevice;
                if (Microphone.IsRecording(dev))
                    Microphone.End(dev);
            }
            catch { }
            if (_micClip != null)
            {
                UnityEngine.Object.Destroy(_micClip);
                _micClip = null;
            }
            _micStarted = false;
            _micLastReadPos = 0;
            _frameAccumCount = 0;
            _localMicRms = 0f;
        }

        private void PumpMicrophoneAndSend()
        {
            if (_micClip == null) return;
            int totalSamples = _micClip.samples;
            if (totalSamples <= 0) return;

            int curPos = GetSafeMicPosition();
            if (curPos < 0 || curPos == _micLastReadPos) return;

            int available = curPos >= _micLastReadPos
                ? (curPos - _micLastReadPos)
                : (totalSamples - _micLastReadPos + curPos);

            if (available <= 0) return;
            // Cap catch-up to avoid huge burst after a hitch
            if (available > FrameSamples * 4)
            {
                _micLastReadPos = (curPos - FrameSamples * 2 + totalSamples) % totalSamples;
                available = FrameSamples * 2;
            }

            int channels = Mathf.Max(1, _micClip.channels);
            int maxFramesPerRead = Mathf.Max(1, _micReadBuf.Length / channels);

            while (available > 0)
            {
                int framesToRead = Mathf.Min(available, maxFramesPerRead);
                _micClip.GetData(_micReadBuf, _micLastReadPos);

                for (int i = 0; i < framesToRead; i++)
                {
                    float s = channels == 1 ? _micReadBuf[i] : 0.5f * (_micReadBuf[i * channels] + _micReadBuf[i * channels + 1]);
                    _frameAccum[_frameAccumCount++] = s;
                    if (_frameAccumCount >= FrameSamples)
                    {
                        SendEncodedFrame(_frameAccum, FrameSamples);
                        _frameAccumCount = 0;
                    }
                }

                _micLastReadPos = (_micLastReadPos + framesToRead) % totalSamples;
                available -= framesToRead;
            }
        }

        private void SendEncodedFrame(float[] pcm, int sampleCount)
        {
            // Compute RMS level for HUD indicator
            double sumSq = 0.0;
            for (int i = 0; i < sampleCount; i++) sumSq += pcm[i] * pcm[i];
            float rms = (float)Math.Sqrt(sumSq / Math.Max(1, sampleCount));
            _localMicRms = Mathf.Lerp(_localMicRms, rms, 0.5f);

            int byteLen = ImaAdpcmCodec.Encode(pcm, 0, sampleCount, _encodeBuf, ref _encPredictor, ref _encStepIndex, out short hdrPred, out byte hdrIdx);
            if (byteLen <= 0) return;

            byte myId = _session.LocalPlayerId;
            ushort seq = ++_txSeq;
            PacketsSent++;

            _session.Broadcast(PacketType.VoiceData, DeliveryChannel.Unreliable, w =>
            {
                w.WriteByte(myId);
                w.WriteUShort(seq);
                w.WriteUShort((ushort)SampleRate);
                w.WriteByte(1); // IMA ADPCM
                w.WriteShort(hdrPred);
                w.WriteByte(hdrIdx);
                w.WriteUShort((ushort)sampleCount);
                w.WriteBytes(_encodeBuf, 0, byteLen);
            });
        }

        // Used by automated 2-window test to exercise real IMA ADPCM encode -> UDP -> decode -> ring buffer pipeline
        public void SendSyntheticVoiceFrame(float freqHz = 440f, float amplitude = 0.45f)
        {
            if (!_session.IsConnected || !VoiceEnabled) return;
            float[] tone = new float[FrameSamples];
            double phaseStep = 2.0 * Math.PI * freqHz / SampleRate;
            double basePhase = _txSeq * FrameSamples * phaseStep;
            for (int i = 0; i < FrameSamples; i++)
            {
                tone[i] = (float)(Math.Sin(basePhase + i * phaseStep) * amplitude);
            }
            SendEncodedFrame(tone, FrameSamples);
        }

        private void OnVoiceDataReceived(byte fromPeer, NetReader r)
        {
            byte senderId = r.ReadByte();
            ushort seq = r.ReadUShort();
            ushort sampleRate = r.ReadUShort();
            byte codec = r.ReadByte();
            short hdrPred = r.ReadShort();
            byte hdrIdx = r.ReadByte();
            ushort sampleCount = r.ReadUShort();
            if (sampleCount == 0 || sampleCount > _decodeBuf.Length)
                return;

            byte[] payload = r.ReadBytes();
            if (payload == null || payload.Length == 0 || payload.Length > 1024)
                return;

            // Host relays voice packets to all other connected clients
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.VoiceData, DeliveryChannel.Unreliable, w =>
                {
                    w.WriteByte(senderId);
                    w.WriteUShort(seq);
                    w.WriteUShort(sampleRate);
                    w.WriteByte(codec);
                    w.WriteShort(hdrPred);
                    w.WriteByte(hdrIdx);
                    w.WriteUShort(sampleCount);
                    w.WriteBytes(payload, 0, payload.Length);
                }, fromPeer);
            }

            if (senderId == _session.LocalPlayerId || !VoiceEnabled)
                return;

            if (codec != 1) return;

            PeerVoiceChannel ch = GetOrCreatePeerChannel(senderId);
            if (ch == null || ch.Player == null) return;

            // Drop out-of-order / old voice packets
            if (ch.HasSeq && !SeqMath.IsNewer(seq, ch.LastSeq))
            {
                // Allow wrap-around or long silence reset (> 2s)
                if (Time.realtimeSinceStartup - ch.LastRxTime < 2.0f)
                    return;
            }
            ch.HasSeq = true;
            ch.LastSeq = seq;
            ch.LastRxTime = Time.realtimeSinceStartup;

            int decoded = ImaAdpcmCodec.Decode(payload, payload.Length, sampleCount, hdrPred, hdrIdx, _decodeBuf);
            if (decoded <= 0) return;

            double sumSq = 0.0;
            for (int i = 0; i < decoded; i++) sumSq += _decodeBuf[i] * _decodeBuf[i];
            float rms = (float)Math.Sqrt(sumSq / decoded);
            ch.SmoothedRms = Mathf.Lerp(ch.SmoothedRms, rms, 0.5f);
            LastDecodedRms = rms;
            PacketsReceived++;

            ch.Player.Volume = VoiceVolume;
            ch.Player.PushSamples(_decodeBuf, decoded, sampleRate);
        }

        private PeerVoiceChannel GetOrCreatePeerChannel(byte peerId)
        {
            if (_peers.TryGetValue(peerId, out PeerVoiceChannel existing) && existing != null && existing.Go != null)
                return existing;

            GameObject go = new GameObject($"UKMP_VoicePeer_{peerId}");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            VoiceStreamPlayer player = go.AddComponent<VoiceStreamPlayer>();
            player.Volume = VoiceVolume;
            var ch = new PeerVoiceChannel
            {
                PeerId = peerId,
                Go = go,
                Player = player
            };
            _peers[peerId] = ch;
            return ch;
        }

        private void UpdatePeerSpatialModes()
        {
            bool prox = Proximity3D;
            float vol = VoiceVolume;
            foreach (var kv in _peers)
            {
                PeerVoiceChannel ch = kv.Value;
                if (ch?.Player?.Source == null) continue;
                ch.Player.Volume = vol;

                if (prox && _players != null && _players.Avatars.TryGetValue(kv.Key, out RemotePlayerAvatar av) && av != null && av.gameObject.activeInHierarchy)
                {
                    ch.Go.transform.position = av.GetLookOrigin();
                    ch.Player.Source.spatialBlend = 1f;
                }
                else
                {
                    ch.Player.Source.spatialBlend = 0f;
                }
            }
        }

        public bool IsPeerSpeaking(byte peerId)
        {
            if (peerId == _session.LocalPlayerId) return _isTransmitting;
            if (_peers.TryGetValue(peerId, out PeerVoiceChannel ch) && ch != null)
            {
                return (Time.realtimeSinceStartup - ch.LastRxTime) <= SpeakingHoldSec;
            }
            return false;
        }

        public void GetVoiceBadges(List<VoiceSpeakerInfo> outBadges)
        {
            outBadges.Clear();
            if (!_session.IsConnected || !VoiceEnabled) return;

            float now = Time.realtimeSinceStartup;
            if (_isTransmitting)
            {
                string me = string.IsNullOrEmpty(_session.LocalPlayerName) ? "YOU" : _session.LocalPlayerName;
                outBadges.Add(new VoiceSpeakerInfo
                {
                    Name = me,
                    AccentColor = new Color32(0xFF, 0xFF, 0xFF, 0xFF),
                    IsLocal = true,
                    IsMuted = false,
                    Tag = "",
                    Level = Mathf.Clamp01(_localMicRms * 4.5f)
                });
            }

            foreach (var kv in _peers)
            {
                PeerVoiceChannel ch = kv.Value;
                if (ch == null || (now - ch.LastRxTime) > SpeakingHoldSec) continue;
                string name = $"P{kv.Key}";
                Color32 col = new Color32(0x00, 0xD4, 0xFF, 0xFF);
                if (_session.Players.TryGetValue(kv.Key, out PlayerInfo p))
                {
                    if (!string.IsNullOrEmpty(p.Name)) name = p.Name;
                    col = p.WingColor;
                }
                outBadges.Add(new VoiceSpeakerInfo
                {
                    Name = name,
                    AccentColor = col,
                    IsLocal = false,
                    IsMuted = false,
                    Tag = "",
                    Level = Mathf.Clamp01(ch.SmoothedRms * 4.5f)
                });
            }
        }

        public void GetActiveSpeakers(List<string> outLines)
        {
            outLines.Clear();
            if (!_session.IsConnected || !VoiceEnabled) return;

            float now = Time.realtimeSinceStartup;
            if (_isTransmitting)
            {
                string modeTag = ActivationMode == VoiceActivationMode.PushToTalk ? "PTT" : "MIC";
                string me = string.IsNullOrEmpty(_session.LocalPlayerName) ? "YOU" : _session.LocalPlayerName;
                outLines.Add($"<color=#3CE878>[{modeTag}] {me}</color>");
            }
            else if (ActivationMode == VoiceActivationMode.ToggleToTalk)
            {
                outLines.Add($"<color=#999999>[MUTED - {FormatKeyName(VoiceKey)}]</color>");
            }

            foreach (var kv in _peers)
            {
                PeerVoiceChannel ch = kv.Value;
                if (ch == null || (now - ch.LastRxTime) > SpeakingHoldSec) continue;
                string name = $"P{kv.Key}";
                string hex = "00D4FF";
                if (_session.Players.TryGetValue(kv.Key, out PlayerInfo p))
                {
                    if (!string.IsNullOrEmpty(p.Name)) name = p.Name;
                    hex = ColorUtility.ToHtmlStringRGB(p.WingColor);
                }
                outLines.Add($"<color=#{hex}>[SPEAKING] {name}</color>");
            }
        }

        public static string FormatKeyName(KeyCode key)
        {
            if (key == KeyCode.None) return "NONE";
            string s = key.ToString();
            if (s.StartsWith("Alpha") && s.Length == 6) return s.Substring(5);
            if (s == "Mouse0") return "LMB";
            if (s == "Mouse1") return "RMB";
            if (s == "Mouse2") return "MMB";
            if (s == "Mouse3") return "MOUSE 4";
            if (s == "Mouse4") return "MOUSE 5";
            return s.ToUpperInvariant();
        }

        private void DestroyAllPeers()
        {
            foreach (var kv in _peers)
            {
                if (kv.Value?.Go != null) UnityEngine.Object.Destroy(kv.Value.Go);
            }
            _peers.Clear();
        }

        public void Dispose()
        {
            StopMicrophone();
            DestroyAllPeers();
        }
    }
}
