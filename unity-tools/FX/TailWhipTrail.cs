using UnityEngine;

// Recreated J (Tail Whip) effect: a two-layer painterly spirit-slash ribbon (crisp core + soft aura)
// that initializes cleanly at the tail tip (no streak from the fox's feet), bursts on spin start,
// sheds spirit motes along the arc, and stops emitting cleanly when the spin finishes.
public class TailWhipTrail : MonoBehaviour
{
    static Material coreMat, auraMat;
    TrailRenderer core, aura;
    float born, nextShed;
    bool spinning, stopped;
    Vector3 lastPos;

    public static Transform Create(Transform fox, float initialYawDeg = 90f, float radius = 1.8f)
    {
        var go = new GameObject("TailWhipTrail");
        var t = go.AddComponent<TailWhipTrail>();
        t.born = Time.time;

        if (coreMat == null)
        {
            var sh = Shader.Find("Legacy Shaders/Particles/Additive");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            coreMat = new Material(sh) { mainTexture = HollowFX.TrailTex };
            if (coreMat.HasProperty("_TintColor")) coreMat.SetColor("_TintColor", new Color(0.65f, 0.65f, 0.65f, 0.65f));
            auraMat = new Material(sh) { mainTexture = HollowFX.TrailTex };
            if (auraMat.HasProperty("_TintColor")) auraMat.SetColor("_TintColor", new Color(0.4f, 0.4f, 0.4f, 0.35f));
        }

        Vector3 startPos = CalcPos(initialYawDeg, fox.position + new Vector3(0f, 0.55f, 0f), radius);
        go.transform.position = startPos;
        t.lastPos = startPos;

        // Core crisp slash ribbon
        t.core = ConfigureTrail(go, coreMat, 0.22f, 58,
            new AnimationCurve(new Keyframe(0f, 0.05f), new Keyframe(0.18f, 0.44f), new Keyframe(0.65f, 0.24f), new Keyframe(1f, 0f)),
            HollowFX.Mist, HollowFX.Jade, HollowFX.Moon, 0.95f, 0.55f);

        // Outer soft painterly aura ribbon
        var auraGo = new GameObject("Aura");
        auraGo.transform.SetParent(go.transform, false);
        t.aura = ConfigureTrail(auraGo, auraMat, 0.28f, 57,
            new AnimationCurve(new Keyframe(0f, 0.1f), new Keyframe(0.25f, 0.78f), new Keyframe(0.75f, 0.42f), new Keyframe(1f, 0f)),
            HollowFX.Jade, HollowFX.Moon, HollowFX.Moon, 0.42f, 0.2f);

        t.core.emitting = false;
        t.aura.emitting = false;
        return go.transform;
    }

    static TrailRenderer ConfigureTrail(GameObject go, Material mat, float time, int order, AnimationCurve width,
        Color c0, Color c1, Color c2, float a0, float a1)
    {
        var tr = go.AddComponent<TrailRenderer>();
        tr.sharedMaterial = mat;
        tr.textureMode = LineTextureMode.Stretch;
        tr.alignment = LineAlignment.View;
        tr.time = time;
        tr.minVertexDistance = 0.03f;
        tr.numCornerVertices = 4;
        tr.numCapVertices = 4;
        tr.sortingOrder = order;
        tr.widthCurve = width;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(c0, 0f), new GradientColorKey(c1, 0.45f), new GradientColorKey(c2, 1f) },
            new[] { new GradientAlphaKey(a0, 0f), new GradientAlphaKey(a1, 0.55f), new GradientAlphaKey(0f, 1f) }
        );
        tr.colorGradient = g;
        return tr;
    }

    static Vector3 CalcPos(float yawDeg, Vector3 center, float radius)
    {
        float y = yawDeg * Mathf.Deg2Rad;
        // Keep Z shallow so the ribbon reads cleanly in 2D without perspective pinching
        return center + new Vector3(-Mathf.Sin(y) * radius, -Mathf.Cos(y) * radius * 0.20f, -Mathf.Cos(y) * 0.22f - 0.15f);
    }

    public void SetYaw(float yawDeg, Vector3 center, float radius, bool isSpinning = true)
    {
        if (stopped) return;
        Vector3 p = CalcPos(yawDeg, center, radius);
        transform.position = p;

        if (isSpinning && !spinning)
        {
            spinning = true;
            if (core) { core.Clear(); core.emitting = true; }
            if (aura) { aura.Clear(); aura.emitting = true; }
            HollowFX.Burst(HollowFX.Kind.Spirit, p, 0.55f, 0.35f);
            lastPos = p;
        }
    }

    public void StopEmitting()
    {
        stopped = true;
        if (core) core.emitting = false;
        if (aura) aura.emitting = false;
    }

    void Update()
    {
        float age = Time.time - born;
        if (spinning && !stopped && Time.time >= nextShed && (transform.position - lastPos).sqrMagnitude > 0.004f)
        {
            nextShed = Time.time + 0.055f;
            HollowFX.Burst(HollowFX.Kind.Spirit, transform.position, 0.32f, 0.16f);
        }
        lastPos = transform.position;
        if (age > 1.1f) Destroy(gameObject);
    }
}
