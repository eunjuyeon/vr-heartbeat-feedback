using System;
using UnityEngine;

namespace VRHeartbeatStudy
{
    public enum HeartbeatAudioProfile
    {
        Organic_ElevenLabs = 0,
        Stethoscope_PhysioNet = 1,
        Interoceptive_Warm = 2
    }

    /// <summary>
    /// Sample-accurate, physiological dual-stage (S1 "Lub" -> S2 "Dub") heartbeat audio engine.
    /// Schedules round-robin real S1 and S2 clips via AudioSettings.dspTime + PlayScheduled
    /// with a Weissler BPM-adaptive systolic interval so tempo shifts sound organic rather than
    /// sped-up or robotic. Mastered for both headphones and Meta Quest 3S strap speakers.
    /// </summary>
    public class HeartbeatAudioEngine : MonoBehaviour
    {
        public const int ProfileCount = 3;
        public const int ClipsPerStage = 6;
        private const int VoicePoolSize = 4;

        [Header("Profile & Scheduling")]
        [SerializeField] private HeartbeatAudioProfile activeProfile = HeartbeatAudioProfile.Organic_ElevenLabs;

        [Tooltip("Deterministic lookahead in seconds for sample-accurate PlayScheduled pairing.")]
        [Range(0.002f, 0.030f)]
        public float dspScheduleLookaheadSec = 0.005f;

        [Header("Physiological Micro-Humanization")]
        [Tooltip("Subtle beat-to-beat pitch (+/- 1.2%) and gain (+/- 5%) variation to avoid mechanical fatigue.")]
        public bool enableMicroHumanization = true;

        [Range(0f, 0.03f)]
        public float pitchJitterFraction = 0.012f;

        [Range(0f, 0.10f)]
        public float gainJitterFraction = 0.05f;

        [Header("Android / Quest Output Keep-Alive")]
        [Tooltip("Loops an inaudible (-100 dBFS) signal so Unity's audio output suspension never stops the DSP " +
                 "clock during silent baseline phases. Without it, PlayScheduled() beats can stay silent on Quest.")]
        public bool keepAudioOutputAlive = true;

        // Read-only telemetry for verifiers & console
        public HeartbeatAudioProfile ActiveProfile => activeProfile;
        public double LastScheduledS1DspTime { get; private set; } = -1.0;
        public double LastScheduledS2DspTime { get; private set; } = -1.0;
        public float LastSystolicIntervalMs { get; private set; }
        public int LastS1ClipIndex { get; private set; } = -1;
        public int LastS2ClipIndex { get; private set; } = -1;
        public int ScheduledBeatCount { get; private set; }
        public int ActivePlayingVoices
        {
            get
            {
                if (_voices == null) return 0;
                int count = 0;
                for (int i = 0; i < _voices.Length; i++)
                {
                    if (_voices[i] != null && _voices[i].isPlaying) count++;
                }
                return count;
            }
        }

        private static readonly string[] ProfileFolders =
        {
            "Organic_ElevenLabs",
            "Stethoscope_PhysioNet",
            "Interoceptive_Warm"
        };

        private static readonly string[] ProfileDisplayNames =
        {
            "Organic (Cinematic)",
            "Stethoscope (Real)",
            "Warm (Internal)"
        };

        private AudioSource[] _voices;
        private int _nextVoiceIndex;

        private readonly AudioClip[][] _s1Banks = new AudioClip[ProfileCount][];
        private readonly AudioClip[][] _s2Banks = new AudioClip[ProfileCount][];
        private readonly bool[] _bankLoadedFromResources = new bool[ProfileCount];

        // Pre-allocated Fisher-Yates shuffle bags for zero-GC non-repeating round-robin playback
        private readonly int[] _s1Bag = new int[ClipsPerStage];
        private readonly int[] _s2Bag = new int[ClipsPerStage];
        private int _s1BagCursor = ClipsPerStage;
        private int _s2BagCursor = ClipsPerStage;
        private int _prevS1Index = -1;
        private int _prevS2Index = -1;

        private System.Random _rng;
        private bool _initialized;
        private AudioSource _keepAliveSource;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnDisable()
        {
            StopAllScheduledVoices();
        }

        public void EnsureInitialized()
        {
            if (_initialized) return;

            _rng = new System.Random(20261128);
            BuildVoicePool();
            LoadAllBanks();
            EnsureKeepAlive();
            ResetShuffleBags();
            _initialized = true;
        }

        private void BuildVoicePool()
        {
            Transform poolRoot = transform.Find("AudioVoicePool");
            if (poolRoot == null)
            {
                GameObject go = new GameObject("AudioVoicePool");
                go.transform.SetParent(transform, false);
                poolRoot = go.transform;
            }

            AudioSource[] existing = poolRoot.GetComponents<AudioSource>();
            _voices = new AudioSource[VoicePoolSize];
            for (int i = 0; i < VoicePoolSize; i++)
            {
                AudioSource src = i < existing.Length ? existing[i] : poolRoot.gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 0f;
                src.priority = 0; // Highest priority so Unity never virtualizes biofeedback beats
                src.volume = 1f;
                src.pitch = 1f;
                _voices[i] = src;
            }
        }

        private void LoadAllBanks()
        {
            for (int p = 0; p < ProfileCount; p++)
            {
                _s1Banks[p] = new AudioClip[ClipsPerStage];
                _s2Banks[p] = new AudioClip[ClipsPerStage];

                string folder = ProfileFolders[p];
                bool allFound = true;
                for (int i = 0; i < ClipsPerStage; i++)
                {
                    AudioClip s1 = Resources.Load<AudioClip>($"Audio/Heartbeats/{folder}/S1_{i + 1:00}");
                    AudioClip s2 = Resources.Load<AudioClip>($"Audio/Heartbeats/{folder}/S2_{i + 1:00}");
                    if (s1 == null || s2 == null)
                    {
                        allFound = false;
                    }
                    _s1Banks[p][i] = s1;
                    _s2Banks[p][i] = s2;
                }

                _bankLoadedFromResources[p] = allFound;

                // Preload sample data up front (import setting preloadAudioData = off) so the first
                // scheduled beat never races a lazy load.
                for (int i = 0; i < ClipsPerStage; i++)
                {
                    if (_s1Banks[p][i] != null) _s1Banks[p][i].LoadAudioData();
                    if (_s2Banks[p][i] != null) _s2Banks[p][i].LoadAudioData();
                }

                if (!allFound)
                {
                    for (int i = 0; i < ClipsPerStage; i++)
                    {
                        if (_s1Banks[p][i] == null) _s1Banks[p][i] = CreateFallbackSingleValveClip(isS1: true, variant: i);
                        if (_s2Banks[p][i] == null) _s2Banks[p][i] = CreateFallbackSingleValveClip(isS1: false, variant: i);
                    }
                }
            }
        }

        public bool HasLoadedBank(HeartbeatAudioProfile profile)
        {
            EnsureInitialized();
            int idx = Mathf.Clamp((int)profile, 0, ProfileCount - 1);
            return _bankLoadedFromResources[idx];
        }

        public string GetProfileDisplayName(int index)
        {
            int idx = ((index % ProfileCount) + ProfileCount) % ProfileCount;
            return ProfileDisplayNames[idx];
        }

        public void SelectProfile(HeartbeatAudioProfile profile)
        {
            EnsureInitialized();
            activeProfile = profile;
        }

        public void SelectProfile(int index)
        {
            int clamped = ((index % ProfileCount) + ProfileCount) % ProfileCount;
            SelectProfile((HeartbeatAudioProfile)clamped);
        }

        /// <summary>
        /// Computes physiological S1-to-S2 acoustic onset interval (seconds) using Weissler's
        /// electromechanical systole slope (QS2 = 0.546 - 0.0021 * HR), mapped to acoustic S1->S2.
        /// Guarantees clean diastole clearance even at elevated heart rates (+20% of 115+ BPM).
        /// </summary>
        public static float ComputeSystolicIntervalSec(float bpm)
        {
            float clampedBpm = Mathf.Clamp(bpm, 35f, 180f);
            float rrSec = 60f / clampedBpm;
            float weisslerAcousticSec = 0.375f - 0.00175f * Mathf.Clamp(bpm, 40f, 160f);
            return Mathf.Clamp(weisslerAcousticSec, 0.150f, Mathf.Min(0.285f, rrSec * 0.42f));
        }

        public void TriggerHeartbeat(float manipulatedBpm, float masterVolume)
        {
            EnsureInitialized();
            EnsureKeepAlive();

            int profileIdx = Mathf.Clamp((int)activeProfile, 0, ProfileCount - 1);
            int s1Idx = DrawFromBag(_s1Bag, ref _s1BagCursor, ref _prevS1Index);
            int s2Idx = DrawFromBag(_s2Bag, ref _s2BagCursor, ref _prevS2Index);

            AudioClip s1Clip = _s1Banks[profileIdx][s1Idx];
            AudioClip s2Clip = _s2Banks[profileIdx][s2Idx];
            if (s1Clip == null || s2Clip == null) return;

            float clampedBpm = Mathf.Clamp(manipulatedBpm, 35f, 180f);
            float s1ToS2Sec = ComputeSystolicIntervalSec(clampedBpm);

            double dspNow = AudioSettings.dspTime;
            double dspS1 = dspNow + dspScheduleLookaheadSec;
            double dspS2 = dspS1 + s1ToS2Sec;

            float pitchJitterS1 = 1f;
            float pitchJitterS2 = 1f;
            float gainJitterS1 = 1f;
            float gainJitterS2 = 1f;

            if (enableMicroHumanization)
            {
                pitchJitterS1 = 1f + NextSignedUnit() * pitchJitterFraction;
                pitchJitterS2 = 1f + NextSignedUnit() * pitchJitterFraction;
                gainJitterS1 = 1f + NextSignedUnit() * gainJitterFraction;
                gainJitterS2 = 1f + NextSignedUnit() * gainJitterFraction;
            }

            // Subtle physiological S2 crispness scaling under higher arousal (+0% @ 60 BPM -> +8% @ 110+ BPM)
            float arousalT = Mathf.Clamp01((clampedBpm - 60f) / 50f);
            float s2ArousalBoost = Mathf.Lerp(1.0f, 1.08f, arousalT);

            float vol = Mathf.Clamp01(masterVolume);
            ScheduleVoice(s1Clip, dspS1, Mathf.Clamp(vol * gainJitterS1, 0f, 1f), pitchJitterS1);
            ScheduleVoice(s2Clip, dspS2, Mathf.Clamp(vol * gainJitterS2 * s2ArousalBoost, 0f, 1f), pitchJitterS2);

            LastScheduledS1DspTime = dspS1;
            LastScheduledS2DspTime = dspS2;
            LastSystolicIntervalMs = s1ToS2Sec * 1000f;
            LastS1ClipIndex = s1Idx;
            LastS2ClipIndex = s2Idx;
            ScheduledBeatCount++;

            // Device diagnostics (logcat tag Unity): first beat + every 10th beat.
            if (ScheduledBeatCount == 1 || ScheduledBeatCount % 10 == 0)
            {
                Debug.Log($"[HeartbeatAudioEngine] beat#{ScheduledBeatCount} dspTime={dspNow:F3} " +
                          $"realtime={Time.realtimeSinceStartupAsDouble:F3} vol={vol:F2} " +
                          $"s1={s1Clip.name}({s1Clip.loadState}) playingVoices={ActivePlayingVoices} " +
                          $"keepAlive={(_keepAliveSource != null && _keepAliveSource.isPlaying)} " +
                          $"listener={AudioListener.volume:F2}/paused={AudioListener.pause}");
            }
        }

        public void StopAllScheduledVoices()
        {
            if (_voices == null) return;
            for (int i = 0; i < _voices.Length; i++)
            {
                if (_voices[i] != null)
                {
                    _voices[i].Stop();
                }
            }
        }

        private void ScheduleVoice(AudioClip clip, double dspTime, float volume, float pitch)
        {
            AudioSource voice = _voices[_nextVoiceIndex];
            _nextVoiceIndex = (_nextVoiceIndex + 1) % _voices.Length;

            voice.Stop();
            voice.clip = clip;
            voice.volume = volume;
            voice.pitch = pitch;
            voice.PlayScheduled(dspTime);
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused) EnsureKeepAlive();
        }

        /// <summary>
        /// Keeps the Android/Quest audio output (and therefore AudioSettings.dspTime) running permanently.
        /// </summary>
        private void EnsureKeepAlive()
        {
            if (!keepAudioOutputAlive || !Application.isPlaying) return;

            if (_keepAliveSource == null)
            {
                Transform t = transform.Find("AudioKeepAlive");
                GameObject go = t != null ? t.gameObject : new GameObject("AudioKeepAlive");
                go.transform.SetParent(transform, false);
                _keepAliveSource = go.GetComponent<AudioSource>();
                if (_keepAliveSource == null) _keepAliveSource = go.AddComponent<AudioSource>();

                const int rate = 48000;
                float[] data = new float[rate];
                for (int i = 0; i < data.Length; i++)
                {
                    data[i] = (i & 1) == 0 ? 1e-5f : -1e-5f; // -100 dBFS at Nyquist: inaudible
                }
                AudioClip clip = AudioClip.Create("HeartbeatAudioKeepAlive", data.Length, 1, rate, false);
                clip.SetData(data, 0);

                _keepAliveSource.clip = clip;
                _keepAliveSource.loop = true;
                _keepAliveSource.playOnAwake = false;
                _keepAliveSource.spatialBlend = 0f;
                _keepAliveSource.priority = 0;
                _keepAliveSource.volume = 1f;
            }

            if (!_keepAliveSource.isPlaying)
            {
                _keepAliveSource.Play();
            }
        }

        private void ResetShuffleBags()
        {
            for (int i = 0; i < ClipsPerStage; i++)
            {
                _s1Bag[i] = i;
                _s2Bag[i] = i;
            }
            ShuffleBag(_s1Bag, -1);
            ShuffleBag(_s2Bag, -1);
            _s1BagCursor = 0;
            _s2BagCursor = 0;
        }

        private int DrawFromBag(int[] bag, ref int cursor, ref int previousIndex)
        {
            if (cursor >= ClipsPerStage)
            {
                ShuffleBag(bag, previousIndex);
                cursor = 0;
            }
            int picked = bag[cursor++];
            previousIndex = picked;
            return picked;
        }

        private void ShuffleBag(int[] bag, int forbidFirst)
        {
            for (int i = ClipsPerStage - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                int tmp = bag[i];
                bag[i] = bag[j];
                bag[j] = tmp;
            }

            if (forbidFirst >= 0 && bag[0] == forbidFirst && ClipsPerStage > 1)
            {
                int swapIdx = 1 + _rng.Next(ClipsPerStage - 1);
                int tmp = bag[0];
                bag[0] = bag[swapIdx];
                bag[swapIdx] = tmp;
            }
        }

        private float NextSignedUnit()
        {
            return (float)(_rng.NextDouble() * 2.0 - 1.0);
        }

        private static AudioClip CreateFallbackSingleValveClip(bool isS1, int variant)
        {
            const int sampleRate = 48000;
            float duration = isS1 ? 0.14f : 0.12f;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[totalSamples];

            float f0 = (isS1 ? 56f : 72f) + variant * 1.4f;
            float decay = isS1 ? 22f : 27f;
            float amp = isS1 ? 0.90f : 0.70f;

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float attack = Mathf.Clamp01(t / 0.004f);
                float env = attack * Mathf.Exp(-t * decay);
                float body = Mathf.Sin(2f * Mathf.PI * f0 * t) + 0.45f * Mathf.Sin(2f * Mathf.PI * f0 * 2f * t);
                samples[i] = Mathf.Clamp(amp * env * body, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create($"Fallback_{(isS1 ? "S1" : "S2")}_{variant + 1:00}", totalSamples, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
