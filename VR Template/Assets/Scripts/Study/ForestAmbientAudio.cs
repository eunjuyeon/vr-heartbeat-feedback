using UnityEngine;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Subtle procedural forest-breeze ambience that gently fades out during Audio
    /// heartbeat conditions so acoustic biofeedback cues remain completely unmasked.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class ForestAmbientAudio : MonoBehaviour
    {
        [Header("Ambience Settings")]
        public bool enableAmbience = true;
        [Range(0f, 0.25f)]
        public float baseVolume = 0.055f;
        [Range(0f, 0.1f)]
        public float duckedVolumeDuringAudioCondition = 0.0f;
        public float fadeSpeed = 2.5f;

        private AudioSource _audioSource;
        private bool _duckedForAudio;

        private void Awake()
        {
            _audioSource = GetComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.loop = true;
            _audioSource.spatialBlend = 0f;
            _audioSource.volume = 0f;
            _audioSource.clip = CreateSeamlessBreezeClip();
        }

        private void Start()
        {
            if (_audioSource != null && _audioSource.clip != null)
            {
                _audioSource.Play();
            }
        }

        public void SetDuckedForAudioFeedback(bool ducked)
        {
            _duckedForAudio = ducked;
        }

        private void Update()
        {
            if (_audioSource == null) return;

            float targetVolume = enableAmbience
                ? (_duckedForAudio ? duckedVolumeDuringAudioCondition : baseVolume)
                : 0f;

            _audioSource.volume = Mathf.MoveTowards(_audioSource.volume, targetVolume, Time.unscaledDeltaTime * fadeSpeed);
        }

        private static AudioClip CreateSeamlessBreezeClip()
        {
            const int sampleRate = 22050;
            const float durationSec = 8.0f;
            int totalSamples = Mathf.RoundToInt(sampleRate * durationSec);
            float[] raw = new float[totalSamples];

            // Deterministic pink/brownish filtered noise buffer
            System.Random rng = new System.Random(1337);
            float b0 = 0f, b1 = 0f, b2 = 0f;
            for (int i = 0; i < totalSamples; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                b0 = 0.994f * b0 + white * 0.025f;
                b1 = 0.985f * b1 + b0 * 0.06f;
                b2 = 0.94f * b2 + b1 * 0.15f;
                raw[i] = b2;
            }

            // Crossfade wrap boundaries so the 8-second loop is strictly seamless
            int blendSamples = sampleRate / 2;
            float[] loop = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                float sample = raw[i];
                if (i < blendSamples)
                {
                    float w = (float)i / blendSamples;
                    int tailIdx = totalSamples - blendSamples + i;
                    sample = Mathf.Lerp(raw[tailIdx], raw[i], w);
                }

                // Gentle periodic breeze swell (2 and 3 cycles per 8s loop)
                float phase = (float)i / totalSamples;
                float swell = 0.72f
                    + 0.18f * Mathf.Sin(phase * Mathf.PI * 4f)
                    + 0.10f * Mathf.Sin(phase * Mathf.PI * 6f + 1.1f);

                loop[i] = Mathf.Clamp(sample * swell * 2.4f, -0.8f, 0.8f);
            }

            AudioClip clip = AudioClip.Create("Procedural_ForestBreeze", totalSamples, 1, sampleRate, false);
            clip.SetData(loop, 0);
            return clip;
        }
    }
}
