using UnityEngine;

// Hollowlight's particle look. Every effect is built from hand-painted, irregular sprites
// (Resources/Hollowlight/FX/fx_atlas.png, 4 x 2 tiles) instead of perfect glowing circles,
// and particles move like things in air: they burst out, slow down, drift on a little noise
// and turn as they go. Colours come from a fixed palette that matches the painted backgrounds.
public static class HollowFX
{
    public enum Kind { Spirit, Glimmer, Hollow, Bramble }

    // atlas tiles
    const int MoteA = 0, MoteB = 1, Sparkle = 2, Fluff = 3, Petal = 4, Wisp = 5, Fleck = 6, Spore = 7;

    // palette (sampled to sit with the oil-painted forest, not pure RGB teal and white)
    public static readonly Color Jade = new Color(0.62f, 0.93f, 0.82f);
    public static readonly Color Mist = new Color(0.86f, 0.97f, 0.92f);
    public static readonly Color Moon = new Color(0.55f, 0.78f, 0.95f);
    public static readonly Color Amber = new Color(1.00f, 0.78f, 0.42f);
    public static readonly Color Cream = new Color(1.00f, 0.93f, 0.74f);
    public static readonly Color Clot = new Color(0.16f, 0.03f, 0.06f);
    public static readonly Color Ember = new Color(0.62f, 0.08f, 0.14f);
    public static readonly Color Bark = new Color(0.22f, 0.13f, 0.12f);

    static Texture2D atlas, glowTex, ringTex, trailTex; static Sprite glow, ring;
    static Material add, alpha;

    static Texture2D Tex(ref Texture2D t, string n, TextureWrapMode wrap = TextureWrapMode.Clamp)
    {
        if (t == null) { t = Resources.Load<Texture2D>("Hollowlight/FX/" + n); if (t) t.wrapMode = wrap; }
        return t;
    }
    public static Texture2D Atlas => Tex(ref atlas, "fx_atlas");
    public static Texture2D TrailTex => Tex(ref trailTex, "fx_trail");
    public static Sprite Glow { get { if (glow == null && Tex(ref glowTex, "fx_glow")) glow = Sprite.Create(glowTex, new Rect(0, 0, glowTex.width, glowTex.height), new Vector2(.5f, .5f), glowTex.width); return glow; } }
    public static Sprite Ring { get { if (ring == null && Tex(ref ringTex, "fx_ring")) ring = Sprite.Create(ringTex, new Rect(0, 0, ringTex.width, ringTex.height), new Vector2(.5f, .5f), ringTex.width); return ring; } }

    static Material Make(string shader, string fallback, Texture tex)
    {
        var sh = Shader.Find(shader); if (sh == null) sh = Shader.Find(fallback); if (sh == null) sh = Shader.Find("Sprites/Default");
        var m = new Material(sh) { mainTexture = tex };
        if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", new Color(.5f, .5f, .5f, .5f));
        return m;
    }
    public static Material Additive { get { if (add == null) add = Make("Legacy Shaders/Particles/Additive", "Universal Render Pipeline/Particles/Unlit", Atlas); return add; } }
    public static Material AlphaBlend { get { if (alpha == null) alpha = Make("Legacy Shaders/Particles/Alpha Blended", "Sprites/Default", Atlas); return alpha; } }
    static Material glowMat;
    public static Material GlowMaterial { get { if (glowMat == null) { glowMat = Make("Legacy Shaders/Particles/Additive", "Sprites/Default", Glow ? Glow.texture : null); } return glowMat; } }

    // ------------------------------------------------------------------ effects
    /// A purpose-built burst. scale grows the spread and size; amount scales the particle count.
    public static void Burst(Kind kind, Vector3 pos, float scale = 1f, float amount = 1f)
    {
        int N(int n) => Mathf.Max(1, Mathf.RoundToInt(n * amount));
        switch (kind)
        {
            case Kind.Spirit:   // purified darkness: soft motes bloom out, slow, and rise; a few glints; spores linger
                Emit(pos, Additive, MoteA, MoteB, N(10), 1.0f * scale, 2.8f * scale, 0.22f * scale, 0.7f * scale, 0.8f, 1.7f, Jade, Mist, -0.06f, 3.2f, 0.55f, 0.25f * scale, 1.5f);
                Emit(pos, Additive, Sparkle, Sparkle, N(4), 0.6f * scale, 2.2f * scale, 0.25f * scale, 0.55f * scale, 0.35f, 0.7f, Mist, Color.white, 0f, 4f, 0.2f, 0.2f * scale, 3f);
                Emit(pos, Additive, Spore, Spore, N(9), 0.2f, 0.7f, 0.08f * scale, 0.2f * scale, 1.6f, 2.8f, Jade, Moon, -0.04f, 1.2f, 0.9f, 0.5f * scale, 1f, 0.7f);
                break;
            case Kind.Glimmer:  // warm firefly light
                Emit(pos, Additive, MoteA, MoteA, N(6), 0.8f * scale, 2.2f * scale, 0.16f * scale, 0.45f * scale, 0.6f, 1.2f, Amber, Cream, -0.05f, 3.5f, 0.5f, 0.2f * scale, 1f);
                Emit(pos, Additive, Sparkle, Sparkle, N(5), 0.6f * scale, 2.0f * scale, 0.18f * scale, 0.42f * scale, 0.3f, 0.65f, Cream, Color.white, 0f, 4f, 0.2f, 0.2f * scale, 4f);
                Emit(pos, Additive, Spore, Spore, N(6), 0.2f, 0.6f, 0.07f * scale, 0.16f * scale, 1.2f, 2.2f, Amber, Cream, -0.03f, 1.2f, 0.8f, 0.4f * scale, 1f, 0.5f);
                break;
            case Kind.Hollow:   // corruption breaking apart: dark shards that fall, and smoke that curls up and thins
                Emit(pos, AlphaBlend, Fleck, Fleck, N(9), 1.5f * scale, 4.0f * scale, 0.10f * scale, 0.28f * scale, 0.5f, 1.0f, Clot, Ember, 0.9f, 2.0f, 0.35f, 0.2f * scale, 6f);
                Emit(pos, AlphaBlend, Wisp, Wisp, N(4), 0.3f * scale, 0.9f * scale, 0.5f * scale, 1.1f * scale, 0.9f, 1.6f, new Color(Clot.r, Clot.g, Clot.b, 0.55f), new Color(Ember.r * 0.5f, 0.02f, 0.05f, 0.4f), -0.05f, 1.5f, 0.6f, 0.25f * scale, 0.8f);
                break;
            case Kind.Bramble:  // splintered thorns and torn leaves flutter down
                Emit(pos, AlphaBlend, Petal, Petal, N(10), 2.0f * scale, 4.5f * scale, 0.14f * scale, 0.32f * scale, 0.9f, 1.6f, Bark, new Color(0.35f, 0.08f, 0.12f), 0.55f, 2.4f, 0.9f, 0.35f * scale, 9f);
                Emit(pos, AlphaBlend, Fleck, Fleck, N(8), 2.0f * scale, 5.0f * scale, 0.08f * scale, 0.2f * scale, 0.5f, 0.9f, Clot, Bark, 1.2f, 2.0f, 0.3f, 0.3f * scale, 8f);
                break;
        }
    }

    /// Old-style call kept for existing scripts: picks the matching painted effect from the colours.
    public static void Burst(Vector3 pos, Color a, Color b, int count, float speed, float size, float life = 1.2f)
    {
        float lum = a.r * 0.3f + a.g * 0.59f + a.b * 0.11f;
        Kind k = lum < 0.3f ? Kind.Hollow : (a.r > a.b + 0.2f ? Kind.Glimmer : Kind.Spirit);
        Burst(k, pos, Mathf.Clamp(speed / 3f, 0.6f, 1.4f), Mathf.Clamp(count / 25f, 0.5f, 1.6f));
    }

    static void Emit(Vector3 pos, Material mat, int tileA, int tileB, int count, float spMin, float spMax, float szMin, float szMax,
                     float lifeMin, float lifeMax, Color cA, Color cB, float gravity, float drag, float noise, float radius, float spin, float emitOver = 0f)
    {
        var go = new GameObject("FX"); go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main; m.loop = false; m.duration = Mathf.Max(0.05f, emitOver); m.playOnAwake = false;
        m.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        m.startSpeed = new ParticleSystem.MinMaxCurve(spMin, spMax);
        m.startSize = new ParticleSystem.MinMaxCurve(szMin, szMax);
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        m.startColor = new ParticleSystem.MinMaxGradient(cA, cB);
        m.gravityModifier = gravity; m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.stopAction = ParticleSystemStopAction.Destroy; m.maxParticles = count + 4;

        var em = ps.emission; em.enabled = true;
        if (emitOver > 0f) { em.rateOverTime = count / emitOver; }
        else { em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) }); }

        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = Mathf.Max(0.01f, radius);
        sh.radiusThickness = 0.6f; sh.scale = new Vector3(1f, 1f, 0.15f); sh.randomDirectionAmount = 0.35f;

        var lv = ps.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 50f; lv.drag = drag; lv.multiplyDragByParticleSize = false; lv.multiplyDragByParticleVelocity = true;

        var nz = ps.noise; nz.enabled = noise > 0f; nz.strength = noise; nz.frequency = 0.55f; nz.scrollSpeed = 0.35f; nz.damping = true; nz.quality = ParticleSystemNoiseQuality.Medium; nz.octaveCount = 2;

        var col = ps.colorOverLifetime; col.enabled = true; var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.07f), new GradientAlphaKey(0.75f, 0.55f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        var so = ps.sizeOverLifetime; so.enabled = true;
        so.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.12f, 1f), new Keyframe(1f, 0.35f)));

        var rot = ps.rotationOverLifetime; rot.enabled = spin > 0f; rot.z = new ParticleSystem.MinMaxCurve(-spin, spin);

        var ts = ps.textureSheetAnimation; ts.enabled = true; ts.mode = ParticleSystemAnimationMode.Grid; ts.numTilesX = 4; ts.numTilesY = 2;
        ts.animation = ParticleSystemAnimationType.WholeSheet; ts.cycleCount = 1;
        ts.frameOverTime = new ParticleSystem.MinMaxCurve((tileA + 0.02f) / 8f, (tileB + 0.98f) / 8f);   // random tile from the group, held for life

        var r = go.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat; r.sortingOrder = 70; r.renderMode = ParticleSystemRenderMode.Billboard;
        r.maxParticleSize = 2f;
        ps.Play();
    }

    /// A soft, brushy glow sprite (halos, lantern light). Size is in world units, like the old circle glow.
    public static SpriteRenderer GlowSprite(Transform parent, Vector3 localPos, float size, Color c, int order)
    {
        var go = new GameObject("Glow"); go.transform.SetParent(parent, false); go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(0, 0, Random.Range(0f, 360f));      // every halo shows a different brush side
        var sr = go.AddComponent<SpriteRenderer>(); sr.sprite = Glow; sr.sharedMaterial = GlowMaterial; sr.color = c; sr.sortingOrder = order;
        go.transform.localScale = Vector3.one * size;
        go.AddComponent<GlowBreath>();
        return sr;
    }
}

// Gives a glow a slow, uneven life (not a metronome sine): tiny scale drift and rotation.
public class GlowBreath : MonoBehaviour
{
    float seed, s0; void Start() { seed = Random.value * 100f; s0 = transform.localScale.x; }
    void Update()
    {
        float n = Mathf.PerlinNoise(seed, Time.time * 0.45f) - 0.5f;
        transform.localScale = Vector3.one * s0 * (1f + n * 0.12f);
        transform.Rotate(0, 0, (Mathf.PerlinNoise(seed + 7f, Time.time * 0.2f) - 0.5f) * 8f * Time.deltaTime);
    }
}

// Restyles the forest's ambient particles (spores and fireflies from MapBuilder, the fox's wisps) and the fox halo
// at scene load: painted irregular motes instead of a perfect smoothstep circle, a slow wandering drift,
// uneven twinkle, and the palette. Works on any scene without rebuilding the map.
public static class HollowAmbient
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnLoaded;
        Restyle();
    }
    static void OnLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m) { Restyle(); }

    public static void Restyle()
    {
        if (!HollowFX.Atlas) return;
        foreach (var pr in Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None))
        {
            var mat = pr.sharedMaterial; if (!mat || !mat.name.StartsWith("FireflyAdditive")) continue;
            var ps = pr.GetComponent<ParticleSystem>(); if (!ps) continue;
            bool wisps = pr.name == "FoxWisps";
            var main = ps.main;
            float big = main.startSize.constantMax;
            pr.sharedMaterial = HollowFX.Additive;

            var ts = ps.textureSheetAnimation; ts.enabled = true; ts.mode = ParticleSystemAnimationMode.Grid; ts.numTilesX = 4; ts.numTilesY = 2;
            ts.animation = ParticleSystemAnimationType.WholeSheet; ts.cycleCount = 1;
            // near, large particles become soft uneven bokeh (mote B); small ones become pollen and fireflies (spore / mote A)
            int tile = big > 0.35f ? 1 : (wisps ? 0 : 7);
            ts.frameOverTime = new ParticleSystem.MinMaxCurve((tile + 0.02f) / 8f, (tile + 0.98f) / 8f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            if (big > 0.35f) main.startSize = new ParticleSystem.MinMaxCurve(main.startSize.constantMin * 0.8f, big * 0.85f);
            else if (tile == 7) main.startSize = new ParticleSystem.MinMaxCurve(main.startSize.constantMin * 1.6f, big * 1.9f);   // the spore tile is drawn at half size

            float aBig = big > 0.35f ? 0.35f : 0.9f;
            main.startColor = wisps
                ? new ParticleSystem.MinMaxGradient(new Color(HollowFX.Jade.r, HollowFX.Jade.g, HollowFX.Jade.b, 0.9f), new Color(HollowFX.Mist.r, HollowFX.Mist.g, HollowFX.Mist.b, 0.9f))
                : new ParticleSystem.MinMaxGradient(new Color(HollowFX.Jade.r, HollowFX.Jade.g, HollowFX.Jade.b, aBig), new Color(HollowFX.Amber.r, HollowFX.Amber.g, HollowFX.Amber.b, aBig));

            var nz = ps.noise; nz.enabled = true; nz.strength = wisps ? 0.35f : 0.25f; nz.frequency = 0.3f; nz.scrollSpeed = 0.12f; nz.damping = true; nz.quality = ParticleSystemNoiseQuality.Medium;
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);

            // uneven twinkle over each particle's life (particles are at different ages, so they never pulse together)
            var col = ps.colorOverLifetime; col.enabled = true; var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      wisps ? new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.5f, 0.45f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) }
                            : new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.12f), new GradientAlphaKey(0.35f, 0.3f), new GradientAlphaKey(1f, 0.42f), new GradientAlphaKey(0.5f, 0.6f), new GradientAlphaKey(0.85f, 0.75f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            ps.Clear(); ps.Simulate(wisps ? 2f : 10f, true, true); ps.Play();
        }

        // fox halo: painted glow at the same world size as before
        foreach (var sr in Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None))
        {
            if (sr.name != "FoxHalo" || !sr.sprite || !HollowFX.Glow || sr.sprite.texture == HollowFX.Glow.texture) continue;
            float w = sr.sprite.bounds.size.x; var t = HollowFX.Glow.texture;
            sr.sprite = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(.5f, .5f), t.width / Mathf.Max(0.01f, w));
            sr.color = new Color(HollowFX.Jade.r * 0.75f, HollowFX.Jade.g, HollowFX.Jade.b, sr.color.a);
        }
    }
}
