using UnityEngine;

// The Glow Pulse shockwave: a single dry-brush stroke of light that sweeps outward (painted texture,
// random rotation, slightly uneven), a soft bloom at the centre, a light flash and a few drifting motes.
public class GlowPulseRing : MonoBehaviour
{
    static Material addMat;
    public float radius = 6f, life = 0.75f;
    SpriteRenderer sr, sr2, core; Light flash; float t, spin, squash;

    public static void Spawn(Vector3 pos, float radius)
    {
        var go = new GameObject("GlowPulseRing");
        go.transform.position = new Vector3(pos.x, pos.y, pos.z - 0.2f);
        var r = go.AddComponent<GlowPulseRing>(); r.radius = radius;
        HollowFX.Burst(HollowFX.Kind.Spirit, pos, Mathf.Clamp(radius / 5f, 0.5f, 1.2f), radius > 3f ? 0.8f : 0.35f);
    }

    void Start()
    {
        if (addMat == null)
        {
            var sh = Shader.Find("Legacy Shaders/Particles/Additive"); if (sh == null) sh = Shader.Find("Sprites/Default");
            addMat = new Material(sh); if (addMat.HasProperty("_TintColor")) addMat.SetColor("_TintColor", new Color(.5f, .5f, .5f, .5f));
        }
        spin = Random.Range(-40f, 40f); squash = Random.Range(0.9f, 0.97f);
        transform.rotation = Quaternion.Euler(0, 0, Random.Range(0f, 360f));
        sr = Layer("Stroke", HollowFX.Ring, 55, 0f);
        sr2 = Layer("Echo", HollowFX.Ring, 54, Random.Range(100f, 160f));    // a fainter second stroke, offset, so it never looks stamped
        core = Layer("Bloom", HollowFX.Glow, 56, 0f);
        flash = gameObject.AddComponent<Light>(); flash.type = LightType.Point; flash.color = new Color(0.55f, 0.92f, 0.9f); flash.range = radius * 1.6f; flash.intensity = 0f;
    }

    SpriteRenderer Layer(string n, Sprite s, int order, float rotZ)
    {
        var g = new GameObject(n); g.transform.SetParent(transform, false); g.transform.localRotation = Quaternion.Euler(0, 0, rotZ);
        var r = g.AddComponent<SpriteRenderer>(); r.sprite = s; r.sharedMaterial = addMat; r.sortingOrder = order; return r;
    }

    void Update()
    {
        t += Time.deltaTime; float k = Mathf.Clamp01(t / life);
        float e = 1f - Mathf.Pow(1f - k, 3f);                       // fast start, slow end
        float size = Mathf.Lerp(0.8f, radius * 2f, e);
        transform.localScale = new Vector3(size, size * squash, 1f);
        transform.Rotate(0, 0, spin * Time.deltaTime);
        float fadeK = (1f - k) * (1f - k);
        if (sr) sr.color = new Color(HollowFX.Jade.r, HollowFX.Jade.g, HollowFX.Jade.b, fadeK);
        if (sr2) { sr2.color = new Color(HollowFX.Moon.r, HollowFX.Moon.g, HollowFX.Moon.b, fadeK * 0.45f); sr2.transform.localScale = Vector3.one * Mathf.Lerp(0.8f, 0.93f, e); }
        if (core) { core.transform.localScale = Vector3.one * Mathf.Lerp(0.6f, 0.25f, k); core.color = new Color(HollowFX.Mist.r, HollowFX.Mist.g, HollowFX.Mist.b, (1f - k) * 0.9f); }
        if (flash) flash.intensity = 14f * fadeK;
        if (k >= 1f) Destroy(gameObject);
    }
}
