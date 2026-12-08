using UnityEngine;

// Zvuk trube za vozila u prometu (isti generator kao truba auta igrača u CarAudio):
// dva tona u velikoj terci, pilasti valovi kroz meko rezanje. Jedan zajednički clip,
// a svako vozilo ga pušta malo drugačijom visinom (pitch).
public static class HornSound
{
    const int SampleRate = 44100;
    static AudioClip clip;

    public static AudioClip Clip
    {
        get
        {
            if (clip != null) return clip;
            int n = SampleRate;   // 1 s = cijeli broj perioda oba tona, petlja bez klika
            var data = new float[n];
            float lp = 0f, peak = 0.0001f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SampleRate;
                float s1 = 2f * Mathf.Repeat(t * 420f, 1f) - 1f;
                float s2 = 2f * Mathf.Repeat(t * 525f, 1f) - 1f;
                float v = (float)System.Math.Tanh(2.2f * (s1 + 0.85f * s2));
                lp += (v - lp) * 0.35f;
                data[i] = lp;
                peak = Mathf.Max(peak, Mathf.Abs(lp));
            }
            for (int i = 0; i < n; i++) data[i] *= 0.9f / peak;
            clip = AudioClip.Create("TrafficHorn", n, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
