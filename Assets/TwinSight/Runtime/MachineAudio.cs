using UnityEngine;

namespace TwinSight
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class MachineAudio : MonoBehaviour
    {
        public MachineSimulation machine;
        AudioSource source;

        void Awake()
        {
            source = GetComponent<AudioSource>();
            const int rate = 22050;
            const int seconds = 2;
            var samples = new float[rate * seconds];
            uint noise = 17;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = i / (float)rate;
                noise = noise * 1664525u + 1013904223u;
                float n = ((noise >> 9) / 8388607f - 1f) * .018f;
                float rollerPulse = Mathf.Sign(Mathf.Sin(t * 2f * Mathf.PI * 8f)) * .025f;
                samples[i] = Mathf.Sin(t * 2f * Mathf.PI * 58f) * .25f
                           + Mathf.Sin(t * 2f * Mathf.PI * 116f) * .12f
                           + Mathf.Sin(t * 2f * Mathf.PI * 232f) * .035f
                           + Mathf.Sin(t * 2f * Mathf.PI * 14f) * .05f + rollerPulse + n;
            }
            var clip = AudioClip.Create("Procedural industrial motor", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            source.clip = clip;
            source.loop = true;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2.5f;
            source.maxDistance = 25f;
            source.playOnAwake = true;
            source.volume = 0f;
            source.Play();
        }

        void Update()
        {
            float speed = machine == null || machine.operatingRpm <= 0f ? 0f : Mathf.Clamp01(machine.CurrentRpm / machine.operatingRpm);
            source.volume = Mathf.MoveTowards(source.volume, speed * .72f, Time.deltaTime * 1.1f);
            source.pitch = .72f + speed * .38f;
        }
    }
}
