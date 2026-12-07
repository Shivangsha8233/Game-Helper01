using UnityEngine;
using UnityEngine.UI;

// Story intro (about 63 s), driven by one clock so skipping is instant.
//  0-5    title on black
//  5-44   painted story panels with narration: the guardian, the light, the Hollow, five seeds, her tear
//  44-62  game scene: her tear falls on a plain sleeping fox, it wakes up glowing, Mother Nature speaks
//  62-63  letterbox slides away, control handed to the player
// Skip with Space, Enter or Escape. Fox > 10 - Set Up Story Intro fills the panels and voice clips.
[DefaultExecutionOrder(-100)]
public class IntroCutscene : MonoBehaviour
{
    public bool playIntro = true;

    [Header("Story assets (Fox > 10 fills these)")]
    public Sprite[] panels = new Sprite[5];
    public AudioClip[] voice = new AudioClip[7];
    public AudioClip tearChime;
    [Tooltip("Music + ambience + effects pre-mixed to the intro's timings (plays from the first frame).")]
    public AudioClip introBed;
    [Tooltip("Looping forest-night ambience that starts when the intro hands over and keeps playing in gameplay.")]
    public AudioClip gameplayAmbience;
    [SerializeField, Range(0f, 1f)] private float bedVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float ambienceVolume = 0.8f;

    [Header("Look")]
    [Tooltip("Peak strength of the Hollow's red edge tint (0-1).")]
    [SerializeField, Range(0f, 1f)] private float redStrength = 0.32f;
    [Tooltip("Colour the fox is tinted while it is still an ordinary, unlit fox.")]
    [SerializeField] private Color sleepingTint = new Color(0.46f, 0.40f, 0.36f, 1f);

    [Header("Points on the panels (0-1, from the bottom-left)")]
    [SerializeField] private Vector2 burstOnP4 = new Vector2(0.66f, 0.67f);
    [SerializeField] private Vector2 tearOnP5 = new Vector2(0.57f, 0.585f);
    [SerializeField] private Vector2 chinOnP5 = new Vector2(0.57f, 0.47f);

    [Header("Timing (seconds)")]
    [SerializeField] private float[] panelStart = { 5f, 14f, 22f, 30f, 38f };
    [SerializeField] private float panelsEnd = 44.5f;
    [SerializeField] private float[] voiceStart = { 5.6f, 14.4f, 22.6f, 30.6f, 38.6f, 49.8f, 54.4f };
    [SerializeField] private float storyLength = 63f;
    [Tooltip("Letterbox bar height in the game-scene part (the painted panels fill the whole screen).")]
    [SerializeField] private float worldBars = 90f;
    [Tooltip("How many floating motes (fireflies / embers) drift over the panels.")]
    [SerializeField, Range(0, 80)] private int moteCount = 40;

    static readonly string[] Lines =
    {
        "Long ago, the forest had a guardian. The old ones called her Mother Nature.",
        "Where she walked, the great tree Elder Lumen shone, and every living thing shone with it.",
        "Then the Hollow came: a hunger with no light of its own.",
        "It tore the light from Elder Lumen and scattered it as five seeds.",
        "And with the last of her strength, Mother Nature wept.",
        "Wake, little one. My light lives in you now.",
        "Find the five seeds… and bring the forest back."
    };
    // Ken Burns per panel: start scale, end scale, focus start, focus end (0-1 on the panel)
    static readonly float[] KbS0 = { 1.00f, 1.06f, 1.02f, 1.12f, 1.00f };
    static readonly float[] KbS1 = { 1.10f, 1.14f, 1.10f, 1.03f, 1.14f };
    static readonly Vector2[] KbF0 = { new Vector2(0.50f, 0.30f), new Vector2(0.35f, 0.62f), new Vector2(0.50f, 0.60f), new Vector2(0.66f, 0.67f), new Vector2(0.57f, 0.62f) };
    static readonly Vector2[] KbF1 = { new Vector2(0.50f, 0.30f), new Vector2(0.60f, 0.50f), new Vector2(0.50f, 0.60f), new Vector2(0.66f, 0.67f), new Vector2(0.57f, 0.58f) };
    // where each painting already glows (0-1 from bottom-left), and each glow's size as a fraction of the panel height
    static readonly Vector2[][] LightPts =
    {
        new[] { new Vector2(0.56f, 0.29f), new Vector2(0.64f, 0.82f) },
        new[] { new Vector2(0.64f, 0.53f), new Vector2(0.57f, 0.31f), new Vector2(0.66f, 0.73f) },
        new[] { new Vector2(0.53f, 0.69f) },
        new[] { new Vector2(0.70f, 0.69f) },
        new[] { new Vector2(0.49f, 0.10f), new Vector2(0.57f, 0.58f) },
    };
    static readonly float[][] LightSize = { new[] { 0.16f, 0.38f }, new[] { 0.30f, 0.20f, 0.24f }, new[] { 0.15f }, new[] { 0.55f }, new[] { 0.24f, 0.07f } };
    // mood per panel: mist colour, mote colour, mote rise speed (screen heights per second)
    static readonly Color[] MistCol = { new Color(0.35f, 0.9f, 0.8f), new Color(0.4f, 1f, 0.95f), new Color(0.9f, 0.15f, 0.12f), new Color(0.75f, 0.12f, 0.15f), new Color(0.6f, 0.08f, 0.1f) };
    static readonly Color[] MoteCol = { new Color(0.6f, 1f, 0.8f), new Color(0.55f, 1f, 1f), new Color(1f, 0.45f, 0.2f), new Color(0.6f, 1f, 1f), new Color(0.6f, 1f, 1f) };
    static readonly float[] MoteSpeed = { 0.025f, 0.03f, 0.07f, 0.05f, 0.02f };
    static readonly Vector2[] SeedEnd = { new Vector2(-0.18f, 0.85f), new Vector2(-0.22f, 0.40f), new Vector2(0.20f, -0.20f), new Vector2(1.20f, 0.95f), new Vector2(1.22f, 0.30f) };

    // --- world ---
    Camera cam; FoxController2D fox; FoxCameraFollow follow; Rigidbody2D body; Animator anim; FoxGlow glow;
    Renderer[] foxRenderers; MaterialPropertyBlock mpb; SpriteRenderer spotlightSr;
    Vector3 spawn, gameCamPos, closeCamPos, landing;
    Transform ridePlatform; Vector3 rideOffset;   // the floating platform the fox sleeps on: she bobs with it
    SpriteRenderer tear; TrailRenderer tearTrail; Light tearLight; Material addMat; Sprite glowSprite, vigSprite;
    AudioSource audioSrc, bedSrc; readonly bool[] voicePlayed = new bool[7];
    bool worldShown, ringDone, wakeStarted, skipped, done; float T;
    public bool Done => done;   // read by PrologueDirector
    // --- ui ---
    GameObject canvasGo; Image backdrop, blackImg, redImg; RectTransform barTop, barBottom, view;
    readonly Image[] panelImgs = new Image[5]; readonly Image[] uiSeeds = new Image[15]; Image uiTear; Text line, title, hint;
    Image[][] lightImgs; Image[] motes; Vector4[] moteSeed; RawImage mistA, mistB; Image flash, capGrad; Texture2D mistTex, gradTex;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap"), MainTexId = Shader.PropertyToID("_MainTex"), EmisMapId = Shader.PropertyToID("_EmissionMap");
    Texture2D sleepTex; bool eyesClosed;   // the fox's texture with its eyes painted shut, while it sleeps
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int GroundedId = Animator.StringToHash("Grounded");

    void Awake()
    {
        cam = Camera.main;
        fox = FindFirstObjectByType<FoxController2D>();
        if (!playIntro || cam == null || fox == null) { done = true; enabled = false; return; }
        follow = cam.GetComponent<FoxCameraFollow>();
        body = fox.GetComponent<Rigidbody2D>();
        anim = fox.animator ? fox.animator : fox.GetComponentInChildren<Animator>(true);
        glow = fox.GetComponentInChildren<FoxGlow>(true);
        var all = fox.GetComponentsInChildren<Renderer>(true);
        foxRenderers = System.Array.FindAll(all, r => r is SkinnedMeshRenderer || r is MeshRenderer);
        mpb = new MaterialPropertyBlock();

        spawn = fox.transform.position;
        gameCamPos = spawn + new Vector3(follow ? follow.offset.x : 2f, follow ? follow.offset.y : 2.2f, 0f);
        gameCamPos.z = follow ? follow.offset.z : -14f;
        closeCamPos = new Vector3(spawn.x + 0.35f, spawn.y + 0.8f, -6.5f);   // close on the sleeping fox
        landing = spawn + new Vector3(0.1f, 0.45f, 0f);
        foreach (var h in Physics2D.RaycastAll((Vector2)spawn + Vector2.up * 0.3f, Vector2.down, 3f))
        {
            var fp = h.collider ? h.collider.GetComponentInParent<FloatingPlatform>() : null;
            if (fp) { ridePlatform = fp.transform; rideOffset = spawn - fp.transform.position; break; }
        }

        fox.enabled = false;
        if (follow) follow.enabled = false;
        if (body) body.simulated = false;
        fox.gameObject.SetActive(false);

        audioSrc = gameObject.AddComponent<AudioSource>();
        audioSrc.playOnAwake = false; audioSrc.spatialBlend = 0f;
        bedSrc = gameObject.AddComponent<AudioSource>();
        bedSrc.playOnAwake = false; bedSrc.spatialBlend = 0f; bedSrc.loop = false; bedSrc.volume = bedVolume; bedSrc.clip = introBed;

        MakeTextures(); BuildWorld(); BuildUI();
        Evaluate(0f, false);
    }

    void Start()
    {
        if (done) return;
        var ov = cam.transform.Find("FoxSpotlightOverlay");
        if (ov) { spotlightSr = ov.GetComponent<SpriteRenderer>(); SetAlpha(spotlightSr, 0f); }
        if (introBed) bedSrc.Play();
    }

    System.Collections.IEnumerator FadeAudio(AudioSource src, float to, float seconds, bool stopAtEnd)
    {
        float from = src.volume;
        for (float k = 0f; k < 1f; k += Time.unscaledDeltaTime / Mathf.Max(0.01f, seconds)) { src.volume = Mathf.Lerp(from, to, k); yield return null; }
        src.volume = to;
        if (stopAtEnd) src.Stop();
    }

    void StartGameplayAmbience()
    {
        if (!gameplayAmbience) return;
        var go = new GameObject("ForestAmbience");
        var src = go.AddComponent<AudioSource>();
        src.clip = gameplayAmbience; src.loop = true; src.spatialBlend = 0f; src.volume = 0f; src.playOnAwake = false;
        src.Play();
        StartCoroutine(FadeAudio(src, ambienceVolume, 3f, false));
    }

    // ------------------------------------------------------------------------------------------------ building
    void MakeTextures()
    {
        const int N = 128;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(N / 2f, N / 2f)) / (N / 2f);
            float a = Mathf.Clamp01(1f - d); a = a * a * (3f - 2f * a);
            t.SetPixel(x, y, new Color(1, 1, 1, a));
        }
        t.Apply();
        var gt = HollowFX.Glow ? HollowFX.Glow.texture : null;   // painted, brushy glow instead of a perfect circle
        glowSprite = gt ? Sprite.Create(gt, new Rect(0, 0, gt.width, gt.height), new Vector2(.5f, .5f), gt.width / 2f)
                        : Sprite.Create(t, new Rect(0, 0, N, N), new Vector2(.5f, .5f), N / 2f);   // 2 units wide

        const int M = 128;
        var v = new Texture2D(M, M, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < M; y++) for (int x = 0; x < M; x++)
        {
            float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(M / 2f, M / 2f)) / (M / 2f);
            float a = Mathf.Clamp01((d - 0.5f) / 0.6f); a = a * a;
            v.SetPixel(x, y, new Color(1, 1, 1, a));
        }
        v.Apply();
        vigSprite = Sprite.Create(v, new Rect(0, 0, M, M), new Vector2(.5f, .5f), 100f);

        // tileable soft mist: integer-frequency waves wrap seamlessly
        const int F = 128;
        mistTex = new Texture2D(F, F, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
        var rnd = new System.Random(11); var waves = new Vector4[9];
        for (int i = 0; i < waves.Length; i++) waves[i] = new Vector4(rnd.Next(1, 4) * (rnd.Next(2) * 2 - 1), rnd.Next(1, 4), (float)rnd.NextDouble() * 6.283f, 1f / (1 + i * 0.35f));
        for (int y = 0; y < F; y++) for (int x = 0; x < F; x++)
        {
            float n = 0f, sum = 0f;
            foreach (var w in waves) { n += w.w * Mathf.Sin(6.2832f * (w.x * x / (float)F + w.y * y / (float)F) + w.z); sum += w.w; }
            float a = Mathf.Clamp01(0.5f + 0.5f * n / sum * 1.6f); a = a * a * (3f - 2f * a);
            mistTex.SetPixel(x, y, new Color(1, 1, 1, a));
        }
        mistTex.Apply();
        gradTex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 64; y++) { float a = 1f - y / 63f; gradTex.SetPixel(0, y, new Color(0, 0, 0, a * a)); }
        gradTex.Apply();

        var sh = Shader.Find("Legacy Shaders/Particles/Additive"); if (sh == null) sh = Shader.Find("Sprites/Default");
        addMat = new Material(sh);
        if (addMat.HasProperty("_TintColor")) addMat.SetColor("_TintColor", new Color(.5f, .5f, .5f, .5f));
    }

    void BuildWorld()
    {
        var go = new GameObject("FallingTear");
        go.transform.position = spawn + new Vector3(0.15f, 4.5f, 0f);
        tear = go.AddComponent<SpriteRenderer>(); tear.sprite = glowSprite; tear.sharedMaterial = addMat; tear.sortingOrder = 102;
        tear.color = new Color(0.6f, 1f, 1f); tear.enabled = false;
        tearTrail = go.AddComponent<TrailRenderer>();
        tearTrail.sharedMaterial = addMat; tearTrail.time = 0.6f; tearTrail.sortingOrder = 101; tearTrail.minVertexDistance = 0.03f;
        tearTrail.widthCurve = new AnimationCurve(new Keyframe(0, 0.22f), new Keyframe(1, 0));
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(0.8f, 1f, 1f), 0), new GradientColorKey(new Color(0.2f, 0.8f, 1f), 1) },
                  new[] { new GradientAlphaKey(0.9f, 0), new GradientAlphaKey(0, 1) });
        tearTrail.colorGradient = g; tearTrail.emitting = false;
        var lgo = new GameObject("TearLight"); lgo.transform.SetParent(go.transform, false);
        tearLight = lgo.AddComponent<Light>(); tearLight.type = LightType.Point; tearLight.color = new Color(0.5f, 1f, 1f); tearLight.range = 6f; tearLight.intensity = 0f;
    }

    Image MakeImage(string name, Transform parent, Color c, Sprite sp = null)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
        var im = go.AddComponent<Image>(); im.color = c; im.raycastTarget = false; if (sp) im.sprite = sp;
        return im;
    }

    Text MakeText(string name, Transform parent, int size, Vector2 anchor, Vector2 pos, Vector2 sz)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
        var t = go.AddComponent<Text>();
        t.font = IntroFont("IMFeENrm28P"); t.fontSize = size; t.alignment = TextAnchor.MiddleCenter;
        t.color = new Color(0.95f, 0.94f, 0.88f, 0f); t.raycastTarget = false; t.horizontalOverflow = HorizontalWrapMode.Wrap;
        var rt = t.rectTransform; rt.anchorMin = rt.anchorMax = anchor; rt.pivot = new Vector2(0.5f, 0.5f); rt.anchoredPosition = pos; rt.sizeDelta = sz;
        var sh = go.AddComponent<Shadow>(); sh.effectColor = new Color(0.02f, 0.04f, 0.03f, 0.45f); sh.effectDistance = new Vector2(1.5f, -1.5f);
        var sh2 = go.AddComponent<Shadow>(); sh2.effectColor = new Color(0.02f, 0.04f, 0.03f, 0.25f); sh2.effectDistance = new Vector2(3f, -3.5f);
        return t;
    }
    static readonly System.Collections.Generic.Dictionary<string, Font> introFonts = new System.Collections.Generic.Dictionary<string, Font>();
    static Font IntroFont(string n)
    {
        if (introFonts.TryGetValue(n, out var c) && c) return c;
        var f = Resources.Load<Font>("Hollowlight/Fonts/" + n); if (!f) f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        introFonts[n] = f; return f;
    }

    RawImage capGradRaw;
    IntroLivingGlade glade;   // lines 1-2 as one living painting (falls back to panels 1-2 if its art is missing)
    RawImage MakeRaw(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
        var r = go.AddComponent<RawImage>(); r.texture = mistTex; r.raycastTarget = false; r.color = new Color(1, 1, 1, 0f);
        Stretch(r.rectTransform); return r;
    }

    static void Stretch(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; }

    void BuildUI()
    {
        canvasGo = new GameObject("IntroCanvas");
        var cv = canvasGo.AddComponent<Canvas>(); cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.sortingOrder = 500;
        var sc = canvasGo.AddComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;

        backdrop = MakeImage("Backdrop", canvasGo.transform, Color.black); Stretch(backdrop.rectTransform);

        var vgo = new GameObject("PanelView", typeof(RectTransform), typeof(RectMask2D)); vgo.transform.SetParent(canvasGo.transform, false);
        view = (RectTransform)vgo.transform; Stretch(view);   // panels fill the whole screen: no side bezels
        for (int i = 0; i < 5; i++)
        {
            var im = MakeImage("Panel" + (i + 1), view, new Color(1, 1, 1, 0), i < panels.Length ? panels[i] : null);
            var rt = im.rectTransform; rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            im.enabled = false; panelImgs[i] = im;
        }
        glade = IntroLivingGlade.Create(view, glowSprite, addMat);
        for (int i = 0; i < uiSeeds.Length; i++)
        {
            var s = MakeImage("Seed" + i, panelImgs[3].transform, new Color(0.6f, 1f, 1f, 0f), glowSprite);
            var rt = s.rectTransform; rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = new Vector2(0.5f, 0.5f);
            uiSeeds[i] = s;
        }
        uiTear = MakeImage("Tear", panelImgs[4].transform, new Color(0.75f, 1f, 1f, 0f), glowSprite);
        { var rt = uiTear.rectTransform; rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = new Vector2(0.5f, 0.5f); }

        // breathing light at each glow in the paintings (children of the panel, so they follow its pan and zoom)
        lightImgs = new Image[5][];
        for (int i = 0; i < 5; i++)
        {
            lightImgs[i] = new Image[LightPts[i].Length];
            for (int j = 0; j < LightPts[i].Length; j++)
            {
                var g = MakeImage("Light" + i + j, panelImgs[i].transform, new Color(0.55f, 1f, 0.95f, 0f), glowSprite);
                g.material = addMat; var rt = g.rectTransform; rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = new Vector2(0.5f, 0.5f);
                g.transform.SetSiblingIndex(0); lightImgs[i][j] = g;
            }
        }
        // drifting mist, two layers moving opposite ways
        mistA = MakeRaw("MistA", view); mistB = MakeRaw("MistB", view);
        // floating motes: fireflies in the calm panels, embers in the attack
        motes = new Image[moteCount]; moteSeed = new Vector4[moteCount];
        var mr = new System.Random(5);
        for (int k = 0; k < moteCount; k++)
        {
            var m = MakeImage("Mote" + k, view, new Color(1, 1, 1, 0f), glowSprite); m.material = addMat;
            var rt = m.rectTransform; rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = new Vector2(0.5f, 0.5f);
            motes[k] = m; moteSeed[k] = new Vector4((float)mr.NextDouble(), (float)mr.NextDouble(), (float)mr.NextDouble() * 6.283f, 0.6f + (float)mr.NextDouble() * 0.9f);
        }
        flash = MakeImage("BurstFlash", view, new Color(0.75f, 1f, 1f, 0f)); Stretch(flash.rectTransform);

        redImg = MakeImage("RedVignette", view, new Color(0.9f, 0.05f, 0.05f, 0f), vigSprite);   // sized to the painting each frame, so the side bars stay black
        { var rt = redImg.rectTransform; rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f); }

        var top = MakeImage("BarTop", canvasGo.transform, Color.black); barTop = top.rectTransform;
        barTop.anchorMin = new Vector2(0, 1); barTop.anchorMax = new Vector2(1, 1); barTop.pivot = new Vector2(0.5f, 1); barTop.sizeDelta = new Vector2(0, 130);
        var bot = MakeImage("BarBottom", canvasGo.transform, Color.black); barBottom = bot.rectTransform;
        barBottom.anchorMin = new Vector2(0, 0); barBottom.anchorMax = new Vector2(1, 0); barBottom.pivot = new Vector2(0.5f, 0); barBottom.sizeDelta = new Vector2(0, 130);

        blackImg = MakeImage("Fade", canvasGo.transform, Color.black); Stretch(blackImg.rectTransform);

        var gg = new GameObject("CaptionShade", typeof(RectTransform)); gg.transform.SetParent(canvasGo.transform, false);
        var gr = gg.AddComponent<RawImage>(); gr.texture = gradTex; gr.raycastTarget = false; gr.color = new Color(1, 1, 1, 0);
        var grt = gr.rectTransform; grt.anchorMin = new Vector2(0, 0); grt.anchorMax = new Vector2(1, 0); grt.pivot = new Vector2(0.5f, 0); grt.sizeDelta = new Vector2(0, 300);
        capGradRaw = gr;

        line = MakeText("Line", canvasGo.transform, 42, new Vector2(0.5f, 0f), new Vector2(0, 80), new Vector2(1600, 110));
        title = MakeText("Title", canvasGo.transform, 120, new Vector2(0.5f, 0.5f), new Vector2(0, 20), new Vector2(1600, 220));
        title.text = "Hollowlight"; title.font = IntroFont("IMFeENsc28P"); title.fontSize = 132;
        hint = MakeText("Hint", canvasGo.transform, 26, new Vector2(1f, 1f), new Vector2(-170, -65), new Vector2(300, 50));
        hint.text = "Space to skip"; hint.alignment = TextAnchor.MiddleRight; hint.font = IntroFont("IMFeENit28P");
    }

    // ------------------------------------------------------------------------------------------------ run
    void Update()
    {
        if (done) return;
        T += Time.deltaTime;
        if (SkipPressed()) { skipped = T < storyLength - 1f; T = storyLength; }
        Evaluate(T, true);
        if (T >= storyLength) Finish();
    }

    static bool SkipPressed()
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        var k = UnityEngine.InputSystem.Keyboard.current;
        return k != null && (k.spaceKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame || k.escapeKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Escape);
#endif
    }

    static float Sm(float a, float b, float t) { t = Mathf.Clamp01((t - a) / (b - a)); return t * t * (3f - 2f * t); }
    static void SetAlpha(SpriteRenderer sr, float a) { if (!sr) return; var c = sr.color; c.a = a; sr.color = c; }
    static void SetAlpha(Graphic g, float a) { var c = g.color; c.a = a; g.color = c; }
    static Vector2 Bezier(Vector2 a, Vector2 b, Vector2 c, float k) { float u = 1f - k; return u * u * a + 2f * u * k * b + k * k * c; }

    Vector3 Ride => ridePlatform ? ridePlatform.position + rideOffset - spawn : Vector3.zero;   // how far the platform has moved

    void Evaluate(float t, bool live)
    {
        // ---- painted panels ----
        float vw = view.rect.width, vh = view.rect.height; if (vh < 1f) { vw = 1920f; vh = 1080f; }
        float W = 0f; Color mist = Color.black, mote = Color.black; float speed = 0f;
        float shake = 7f * Sm(23f, 24.5f, t) * (1f - Sm(28.5f, 30f, t)) + (t >= 31f ? 14f * Mathf.Exp(-(t - 31f) * 3f) : 0f);
        Vector2 shakeOff = new Vector2(Mathf.Sin(t * 37f), Mathf.Cos(t * 29f)) * shake;
        for (int i = 0; i < 5; i++)
        {
            var img = panelImgs[i];
            if (!img.sprite) { img.enabled = false; continue; }
            float s = panelStart[i], e = i < 4 ? panelStart[i + 1] : panelsEnd;
            float a = Sm(s - 0.6f, s + 0.6f, t) * (1f - Sm(e - 0.6f, e + 0.6f, t));
            img.enabled = a > 0.001f; SetAlpha(img, a);
            W += a; mist += MistCol[i] * a; mote += MoteCol[i] * a; speed += MoteSpeed[i] * a;
            for (int j = 0; j < lightImgs[i].Length; j++) SetAlpha(lightImgs[i][j], 0f);
            if (glade != null && i < 4) { img.enabled = false; continue; }   // the living glade plays lines 1-4
            if (!img.enabled) continue;
            float aspect = img.sprite.rect.width / img.sprite.rect.height;
            float pw = Mathf.Max(vw, vh * aspect), ph = pw / aspect;   // cover the screen (crop, never letterbox)
            if (ph < vh) { ph = vh; pw = ph * aspect; }
            var rt = img.rectTransform; var size = new Vector2(pw, ph); rt.sizeDelta = size;
            float k = Sm(s - 0.6f, e + 0.6f, t);
            float scale = Mathf.Lerp(KbS0[i], KbS1[i], k) * 1.015f;   // a little extra so the sway never shows an edge
            Vector2 focus = Vector2.Lerp(KbF0[i], KbF1[i], k);
            rt.localScale = Vector3.one * scale;
            rt.localRotation = Quaternion.Euler(0f, 0f, 0.35f * Mathf.Sin(t * 0.37f + i * 1.7f));
            Vector2 slack = (size * scale - new Vector2(vw, vh)) * 0.5f;
            Vector2 off = Vector2.Scale(new Vector2(0.5f, 0.5f) - focus, size) * scale + shakeOff;
            rt.anchoredPosition = new Vector2(Mathf.Clamp(off.x, -slack.x, slack.x), Mathf.Clamp(off.y, -slack.y, slack.y));
            // breathing light where the painting glows
            for (int j = 0; j < lightImgs[i].Length; j++)
            {
                var g = lightImgs[i][j]; var grt = g.rectTransform;
                float pulse = 0.6f + 0.4f * Mathf.Sin(t * (1.3f + 0.45f * j) + i * 2.1f + j);
                float burst = i == 3 && t >= 31f ? 1.6f * Mathf.Exp(-(t - 31f) * 1.8f) : 0f;
                float d = LightSize[i][j] * ph * (1f + 0.06f * pulse + 0.5f * burst);
                grt.anchoredPosition = Vector2.Scale(LightPts[i][j], size); grt.sizeDelta = new Vector2(d, d);
                SetAlpha(g, a * (0.45f * pulse + burst) * (i == 3 ? 1.2f : 1f));
            }
        }
        if (glade != null) glade.Evaluate(t, vw, vh, live, shakeOff);
        SetAlpha(backdrop, 1f - Sm(43.8f, 45.3f, t));
        // atmosphere over the paintings: drifting mist, motes, and a soft flash when the light bursts
        if (W > 0.001f) { mist /= W; mote /= W; speed /= W; }
        W = Mathf.Clamp01(W);
        mistA.uvRect = new Rect(t * 0.012f, t * 0.004f, 1.6f, 0.9f); mistB.uvRect = new Rect(-t * 0.008f, 0.3f - t * 0.003f, 1.2f, 0.7f);
        mist *= 0.55f;   // a dark, faint haze: it should move, not tint the painting
        mistA.color = new Color(mist.r, mist.g, mist.b, 0.07f * W); mistB.color = new Color(mist.r, mist.g, mist.b, 0.045f * W);
        for (int k = 0; k < motes.Length; k++)
        {
            var sd = moteSeed[k];
            float y = Mathf.Repeat(sd.y + t * speed * sd.w, 1.1f) - 0.05f;
            float x = sd.x + 0.025f * Mathf.Sin(t * 0.6f * sd.w + sd.z);
            float fl = 0.5f + 0.5f * Mathf.Sin(t * 2.3f * sd.w + sd.z);
            var rt = motes[k].rectTransform; rt.anchoredPosition = new Vector2(x * vw, y * vh);
            float d = (6f + 12f * sd.w) * (0.8f + 0.4f * fl); rt.sizeDelta = new Vector2(d, d);
            motes[k].color = new Color(mote.r, mote.g, mote.b, W * (0.25f + 0.65f * fl) * Sm(0f, 0.15f, y) * (1f - Sm(0.85f, 1.05f, y)));
        }
        SetAlpha(flash, t >= 31f && t < 33f ? 0.28f * Mathf.Exp(-(t - 31f) * 5f) : 0f);
        int front = 0; float best = -1f;
        for (int i = 0; i < 5; i++) if (panelImgs[i].enabled && panelImgs[i].color.a > best) { best = panelImgs[i].color.a; front = i; }
        if (glade != null && glade.Alpha > 0.5f) { var rt = redImg.rectTransform; rt.sizeDelta = new Vector2(vw, vh) * 1.04f; rt.anchoredPosition = Vector2.zero; }
        else { var src = panelImgs[front].rectTransform; var rt = redImg.rectTransform;
          rt.sizeDelta = src.sizeDelta * src.localScale.x; rt.anchoredPosition = src.anchoredPosition; }

        // five seeds fly out of the burst on P4 (head + two fading ghosts each)
        var p4 = panelImgs[3].rectTransform.sizeDelta;
        for (int s = 0; s < 5; s++)
        {
            float st = 31f + s * 0.22f;
            Vector2 ctrl = (burstOnP4 + SeedEnd[s]) * 0.5f + new Vector2(0f, 0.25f);
            for (int g = 0; g < 3; g++)
            {
                var img = uiSeeds[s * 3 + g];
                float kg = (t - st) / 2.6f - g * 0.035f;
                if (kg <= 0f || kg >= 1f || glade != null) { SetAlpha(img, 0f); continue; }   // the living glade draws its own seeds
                float eo = 1f - (1f - kg) * (1f - kg);
                img.rectTransform.anchoredPosition = Vector2.Scale(Bezier(burstOnP4, ctrl, SeedEnd[s], eo), p4);
                float sz = (90f - g * 22f) * (1f - 0.3f * kg);
                img.rectTransform.sizeDelta = new Vector2(sz, sz);
                SetAlpha(img, (1f - g * 0.35f) * Sm(0f, 0.08f, kg) * (1f - Sm(0.85f, 1f, kg)));
            }
        }

        // her tear on P5: forms, slides to the chin, then falls out of the frame
        var p5 = panelImgs[4].rectTransform.sizeDelta;
        Vector2 tp = tearOnP5;
        if (t > 40.4f) tp = Vector2.Lerp(tearOnP5, chinOnP5, Sm(40.4f, 42.4f, t));
        if (t > 42.6f) { float f = Mathf.Clamp01((t - 42.6f) / 1.3f); tp = Vector2.Lerp(chinOnP5, new Vector2(chinOnP5.x, -0.25f), f * f); }
        uiTear.rectTransform.anchoredPosition = Vector2.Scale(tp, p5);
        float ts = Mathf.Lerp(30f, 38f, Sm(39.4f, 42.4f, t)); uiTear.rectTransform.sizeDelta = new Vector2(ts, ts);
        SetAlpha(uiTear, Sm(39.4f, 40.0f, t));

        // the Hollow's red tint
        float red = redStrength * Sm(22.5f, 26f, t) * (1f - 0.4f * Sm(37.5f, 39.5f, t)) * (1f - Sm(43.5f, 45f, t));
        if (glade != null && glade.Alpha > 0.5f) red *= 0.25f;   // the Hollow painting carries its own red
        SetAlpha(redImg, red * (0.9f + 0.1f * Mathf.Sin(t * 3f)));

        // ---- game scene ----
        if (!worldShown && t >= 43.5f) ShowSleepingFox();
        Vector3 drift = closeCamPos + new Vector3(0.15f, 0.05f, 0.5f);
        cam.transform.position = t < 55.5f ? Vector3.Lerp(closeCamPos, drift, Sm(43.5f, 55.5f, t))
                                           : Vector3.Lerp(drift, gameCamPos, Sm(55.5f, 61.5f, t));   // eased blend into the follow camera

        if (t >= 45f && t < 48.6f)
        {
            tear.enabled = true;
            float fall = Mathf.Clamp01((t - 45f) / 2.6f);
            tear.transform.position = Vector3.Lerp(spawn + new Vector3(0.15f, 4.5f, 0f), landing + Ride, fall * fall);
            tear.transform.localScale = Vector3.one * Mathf.Lerp(0.35f, 0.28f, fall) * (1f + 0.6f * Sm(47.6f, 48.2f, t));
            tearTrail.emitting = t < 47.6f;
            tearLight.intensity = (2f + 4f * fall) * (1f - Sm(47.8f, 48.6f, t));
            SetAlpha(tear, 1f - Sm(47.7f, 48.5f, t));
        }
        else if (tear.enabled && t >= 48.6f) { tear.enabled = false; tearLight.intensity = 0f; }

        if (live && t >= 47.6f && !ringDone)
        {
            ringDone = true;
            GlowPulseRing.Spawn(landing + Ride, 2.2f);
            if (tearChime) audioSrc.PlayOneShot(tearChime, 0.9f);
        }
        if (worldShown)
        {
            fox.transform.position = spawn + Ride;   // rides the floating platform's bob
            eyesClosed = t < 49.05f && !skipped;          // eyes open as the head lifts, just after the ear flick
            SetFoxLight(Sm(47.6f, 50f, t));
            if (anim) anim.SetBool(GroundedId, true);
            if (live && !wakeStarted && t >= 48.6f && anim) { wakeStarted = true; anim.Play("WakeUp", 0, 0f); }
        }
        SetAlpha(spotlightSr, Sm(55.5f, 61.5f, t));

        // ---- voice and captions ----
        string txt = ""; float ta = 0f; bool mother = false;
        for (int i = 0; i < Lines.Length && i < voiceStart.Length; i++)
        {
            var clip = i < voice.Length ? voice[i] : null;
            if (live && !voicePlayed[i] && t >= voiceStart[i]) { voicePlayed[i] = true; if (clip) audioSrc.PlayOneShot(clip); }
            float len = clip ? clip.length : 4f, vs = voiceStart[i];
            float al = Sm(vs, vs + 0.3f, t) * (1f - Sm(vs + len - 0.1f, vs + len + 0.4f, t));
            if (al > 0.001f) { txt = Lines[i]; ta = al; mother = i >= 5; }
        }
        capGradRaw.color = new Color(1, 1, 1, 0.85f * ta);
        line.text = txt; line.font = IntroFont(mother ? "IMFeENit28P" : "IMFeENrm28P"); line.fontStyle = FontStyle.Normal;
        line.color = mother ? new Color(0.78f, 0.93f, 0.84f, ta) : new Color(0.95f, 0.94f, 0.88f, ta);

        // ---- title, fades, bars ----
        SetAlpha(blackImg, t < 2.6f ? 1f : 1f - Sm(2.6f, 4.4f, t));
        SetAlpha(title, Sm(0.5f, 1.4f, t) * (1f - Sm(2.2f, 3.4f, t)));
        SetAlpha(hint, 0.55f * Sm(1f, 2f, t) * (1f - Sm(8f, 9f, t)));
        float bars = worldBars * Sm(43.6f, 45f, t) * (1f - Sm(59.5f, 62.5f, t));   // no bars on the paintings; thin ones in the game scene
        barTop.sizeDelta = new Vector2(0, bars); barBottom.sizeDelta = new Vector2(0, bars);
    }

    void ShowSleepingFox()
    {
        worldShown = true;
        fox.gameObject.SetActive(true);
        fox.transform.position = spawn; fox.transform.localScale = Vector3.one;
        if (anim) { anim.Rebind(); anim.SetBool(GroundedId, true); anim.Play("Sleep", 0, 0f); anim.Update(0f); }
        if (!sleepTex) sleepTex = Resources.Load<Texture2D>("Hollowlight/fox_texture_sleep");
        eyesClosed = !skipped;
        SetFoxLight(0f);
    }

    void SetFoxLight(float g)
    {
        if (glow) glow.intensity = g;
        var c = Color.Lerp(sleepingTint, Color.white, g);
        foreach (var r in foxRenderers)
        {
            if (!r) continue;
            bool shut = eyesClosed && sleepTex;
            if (g >= 0.999f && !shut) { r.SetPropertyBlock(null); continue; }
            mpb.Clear(); mpb.SetColor(BaseColorId, c); mpb.SetColor(ColorId, c);
            if (shut) { mpb.SetTexture(BaseMapId, sleepTex); mpb.SetTexture(MainTexId, sleepTex); mpb.SetTexture(EmisMapId, sleepTex); }
            r.SetPropertyBlock(mpb);
        }
    }

    void Finish()
    {
        if (done) return;
        done = true;
        audioSrc.Stop();
        if (bedSrc.isPlaying) StartCoroutine(FadeAudio(bedSrc, 0f, skipped ? 0.8f : 2.5f, true));   // a skip fades out quickly; the normal end lets the tail ring
        StartGameplayAmbience();
        Evaluate(storyLength, false);
        if (!worldShown) ShowSleepingFox();
        if (anim && (skipped || !wakeStarted)) { anim.Rebind(); anim.Update(0f); }   // a skip lands straight in Idle
        SetFoxLight(1f);
        cam.transform.position = gameCamPos;
        fox.transform.position = spawn + Ride; fox.transform.localScale = Vector3.one;
        if (body) { body.position = fox.transform.position; body.simulated = true; }
        fox.enabled = true;
        if (follow) follow.enabled = true;
        SetAlpha(spotlightSr, 1f);
        Destroy(canvasGo);
        if (tear) Destroy(tear.gameObject);
        enabled = false;
    }
}
