using System.Collections.Generic;
using UnityEngine;

// Small one-shot sound player for Hollowlight. Clips live in Resources/Hollowlight/SFX
// (built from CC0 recordings, see Assets/Fox/Audio/SFX_CREDITS.md). A pool of sources lets
// sounds overlap with their own pitch and volume, and every play is slightly varied so
// repeated sounds never sound like the same sample twice.
public static class HollowAudio
{
    const string Root = "Hollowlight/SFX/";
    static readonly Dictionary<string, AudioClip> cache = new Dictionary<string, AudioClip>();
    static readonly Dictionary<string, int> lastVariant = new Dictionary<string, int>();
    static AudioSource[] pool; static int next;
    public static float Master = 1f;

    public static AudioClip Clip(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (cache.TryGetValue(name, out var c) && c) return c;
        c = Resources.Load<AudioClip>(Root + name); cache[name] = c; return c;
    }

    static AudioSource Next()
    {
        if (pool == null || pool[0] == null)
        {
            var go = new GameObject("HollowAudio"); pool = new AudioSource[10];
            for (int i = 0; i < pool.Length; i++) { pool[i] = go.AddComponent<AudioSource>(); pool[i].playOnAwake = false; pool[i].spatialBlend = 0f; }
        }
        // prefer a free source; otherwise steal the oldest
        for (int i = 0; i < pool.Length; i++) { var s = pool[(next + i) % pool.Length]; if (!s.isPlaying) { next = (next + i + 1) % pool.Length; return s; } }
        var o = pool[next]; next = (next + 1) % pool.Length; return o;
    }

    /// Plays a clip. With variants > 0 it picks name_1..name_N at random (never the same one twice in a row).
    public static AudioSource Play(string name, float volume = 1f, float pitchJitter = 0.06f, int variants = 0, float pitch = 1f)
    {
        string n = name;
        if (variants > 0)
        {
            int last = lastVariant.TryGetValue(name, out var l) ? l : -1, v;
            do { v = Random.Range(1, variants + 1); } while (variants > 1 && v == last);
            lastVariant[name] = v; n = name + "_" + v;
        }
        return Play(Clip(n), volume * Random.Range(0.88f, 1f), pitch * Random.Range(1f - pitchJitter, 1f + pitchJitter));
    }

    public static AudioSource Play(AudioClip clip, float volume = 1f, float pitch = 1f)
    {
        if (!clip) return null;
        var s = Next(); s.Stop(); s.clip = clip; s.pitch = pitch; s.volume = volume * Master; s.loop = false; s.Play(); return s;
    }

    public static void PlayDelayed(MonoBehaviour host, float delay, string name, float volume = 1f, float jitter = 0.06f, int variants = 0)
    {
        if (host && host.isActiveAndEnabled) host.StartCoroutine(Delayed(delay, name, volume, jitter, variants));
        else Play(name, volume, jitter, variants);
    }
    static System.Collections.IEnumerator Delayed(float d, string n, float v, float j, int k) { yield return new WaitForSeconds(d); Play(n, v, j, k); }
}
