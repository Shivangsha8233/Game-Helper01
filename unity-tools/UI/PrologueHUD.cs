using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Runtime-built overlay: health petals, Glimmer count, captions, key hints, dialogue portrait,
// full-screen fade, painted panel and title card. Created on first use.
// Look: storybook ink and paint. IM Fell English type (OFL), hand-painted pieces from
// Resources/Hollowlight/UI (ink-wash caption band, painted petals, a river-stone key token,
// brush flourishes), muted palette taken from the painted forest. No pills, no Arial, no hard shadows.
public class PrologueHUD : MonoBehaviour
{
    static PrologueHUD inst;
    public static PrologueHUD I
    {
        get
        {
            if (inst == null) { var go = new GameObject("PrologueHUD"); inst = go.AddComponent<PrologueHUD>(); inst.Build(); }
            return inst;
        }
    }

    // speaker colours (names kept for the director): soft jade for Mother Nature, warm bark-gold for Old Bark
    public static readonly Color Teal = new Color(0.70f, 0.92f, 0.83f);
    public static readonly Color Gold = new Color(0.95f, 0.80f, 0.55f);
    static readonly Color Ink = new Color(0.96f, 0.94f, 0.87f);          // body text: warm paper white
    static readonly Color Faint = new Color(0.96f, 0.94f, 0.87f, 0.7f);
    static Font serif, serifItalic, serifCaps;

    Canvas canvas; CanvasGroup hudGroup;
    RectTransform petalRow; readonly List<Image> petalImgs = new List<Image>(); readonly List<float> petalTilt = new List<float>(); int shownPetals = -1;
    Text glimText; Image glimIcon; float glimPop;
    CanvasGroup captionGroup; Text speakerText, lineText; Image portrait, flourish; RectTransform captionBox;
    CanvasGroup hintGroup; Text hintLabel; RectTransform hintRt, hintKeys;
    CanvasGroup toastGroup; Text toastText; float toastUntil;
    Image fade, hurtFlash, panel; CanvasGroup titleGroup; Text titleText, subText, promptText;
    AudioSource voice;
    Sprite sPetal, sPetalEmpty, sGlimmer, sKey, sBand, sSmudge, sFlourish, sHurt;
    float hurtT;
    RectTransform panelRt; float panelT0; bool panelOn;

    public bool Speaking => voice && voice.isPlaying;

    static Sprite UI(string n)
    {
        var t = Resources.Load<Texture2D>("Hollowlight/UI/" + n); if (!t) return null;
        t.wrapMode = TextureWrapMode.Clamp; return Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(.5f, .5f), 100f);
    }
    static Font F(string n) { var f = Resources.Load<Font>("Hollowlight/Fonts/" + n); return f ? f : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }

    void Build()
    {
        serif = F("IMFeENrm28P"); serifItalic = F("IMFeENit28P"); serifCaps = F("IMFeENsc28P");
        sPetal = UI("ui_petal_full"); sPetalEmpty = UI("ui_petal_empty"); sGlimmer = UI("ui_glimmer"); sKey = UI("ui_key");
        sBand = UI("ui_caption_band"); sSmudge = UI("ui_hint_smudge"); sFlourish = UI("ui_flourish"); sHurt = UI("ui_hurt");

        canvas = gameObject.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 50;
        var sc = gameObject.AddComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
        voice = gameObject.AddComponent<AudioSource>(); voice.playOnAwake = false;

        // --- HUD (petals + glimmers), top-left
        var hud = Rect("HUD", transform); Stretch(hud); hudGroup = hud.gameObject.AddComponent<CanvasGroup>(); hudGroup.alpha = 0f;
        var hudInk = Img("Ink", hud, sSmudge, new Color(1, 1, 1, 0.55f)); var hi = hudInk.rectTransform; hi.anchorMin = hi.anchorMax = new Vector2(0, 1); hi.pivot = new Vector2(0, 1);
        hi.anchoredPosition = new Vector2(8, -18); hi.sizeDelta = new Vector2(420, 170); hudInk.transform.localRotation = Quaternion.Euler(0, 0, -2f);
        petalRow = Rect("Petals", hud); petalRow.anchorMin = petalRow.anchorMax = new Vector2(0, 1); petalRow.pivot = new Vector2(0, 1);
        petalRow.anchoredPosition = new Vector2(52, -34); petalRow.sizeDelta = new Vector2(600, 76);
        var glim = Rect("Glimmers", hud); glim.anchorMin = glim.anchorMax = new Vector2(0, 1); glim.pivot = new Vector2(0, 1);
        glim.anchoredPosition = new Vector2(50, -114); glim.sizeDelta = new Vector2(300, 56);
        glimIcon = Img("Icon", glim, sGlimmer, Color.white); var gi = glimIcon.rectTransform; gi.anchorMin = gi.anchorMax = new Vector2(0, 0.5f); gi.sizeDelta = new Vector2(58, 58); gi.anchoredPosition = new Vector2(26, 0);
        glimText = Txt("Count", glim, serif, 50, TextAnchor.MiddleLeft, new Color(1f, 0.9f, 0.7f)); var gt = glimText.rectTransform; gt.anchorMin = new Vector2(0, 0); gt.anchorMax = new Vector2(1, 1); gt.offsetMin = new Vector2(62, 2); gt.offsetMax = Vector2.zero;
        glimText.text = "0"; SoftShadow(glimText);

        // --- captions, bottom: ink-wash band with a ragged top edge
        captionBox = Rect("Caption", transform); captionBox.anchorMin = new Vector2(0, 0); captionBox.anchorMax = new Vector2(1, 0); captionBox.pivot = new Vector2(0.5f, 0);
        captionBox.sizeDelta = new Vector2(0, 280); captionBox.anchoredPosition = Vector2.zero;
        captionGroup = captionBox.gameObject.AddComponent<CanvasGroup>(); captionGroup.alpha = 0f;
        var band = Img("Band", captionBox, sBand, Color.white); Stretch(band.rectTransform); band.rectTransform.offsetMin = new Vector2(-40, 0); band.rectTransform.offsetMax = new Vector2(40, 0);
        portrait = Img("Portrait", captionBox, null, Color.white); var pr = portrait.rectTransform; pr.anchorMin = pr.anchorMax = new Vector2(0, 0); pr.pivot = new Vector2(0, 0);
        pr.sizeDelta = new Vector2(330, 300); pr.anchoredPosition = new Vector2(60, 10); portrait.preserveAspect = true; portrait.enabled = false;
        speakerText = Txt("Speaker", captionBox, serifCaps, 34, TextAnchor.LowerCenter, Teal);
        var sr = speakerText.rectTransform; sr.anchorMin = new Vector2(0.2f, 0); sr.anchorMax = new Vector2(0.8f, 0); sr.pivot = new Vector2(0.5f, 0); sr.sizeDelta = new Vector2(0, 44); sr.anchoredPosition = new Vector2(0, 150);
        flourish = Img("Flourish", captionBox, sFlourish, new Color(1, 1, 1, 0.45f)); var fr = flourish.rectTransform; fr.anchorMin = fr.anchorMax = new Vector2(0.5f, 0); fr.sizeDelta = new Vector2(300, 16); fr.anchoredPosition = new Vector2(0, 144);
        lineText = Txt("Line", captionBox, serif, 40, TextAnchor.UpperCenter, Ink);
        var lr = lineText.rectTransform; lr.anchorMin = new Vector2(0.18f, 0); lr.anchorMax = new Vector2(0.82f, 0); lr.pivot = new Vector2(0.5f, 0); lr.sizeDelta = new Vector2(0, 116); lr.anchoredPosition = new Vector2(0, 18);
        lineText.horizontalOverflow = HorizontalWrapMode.Wrap; lineText.lineSpacing = 1.05f;
        SoftShadow(speakerText); SoftShadow(lineText);

        // --- key hint, top centre: a river-stone key token and a brushed label on an ink smudge
        var hint = Rect("Hint", transform); hint.anchorMin = hint.anchorMax = new Vector2(0.5f, 1); hint.pivot = new Vector2(0.5f, 1);
        hint.anchoredPosition = new Vector2(0, -110); hint.sizeDelta = new Vector2(720, 120);
        hintGroup = hint.gameObject.AddComponent<CanvasGroup>(); hintGroup.alpha = 0f;
        var hbg = Img("Smudge", hint, sSmudge, Color.white); Stretch(hbg.rectTransform); hbg.rectTransform.offsetMin = new Vector2(-40, -10); hbg.rectTransform.offsetMax = new Vector2(40, 10);
        hintRt = hint;
        hintKeys = Rect("Keys", hint); hintKeys.anchorMin = hintKeys.anchorMax = new Vector2(0.5f, 0.5f); hintKeys.pivot = new Vector2(0, 0.5f); hintKeys.sizeDelta = new Vector2(10, 100);
        hintLabel = Txt("Label", hint, serifItalic, 40, TextAnchor.MiddleLeft, Ink); var hl = hintLabel.rectTransform; hl.anchorMin = hl.anchorMax = new Vector2(0.5f, 0.5f); hl.pivot = new Vector2(0, 0.5f); hl.sizeDelta = new Vector2(10, 100);
        SoftShadow(hintLabel);

        // --- toast, top centre
        var toast = Rect("Toast", transform); toast.anchorMin = toast.anchorMax = new Vector2(0.5f, 1); toast.pivot = new Vector2(0.5f, 1);
        toast.anchoredPosition = new Vector2(0, -36); toast.sizeDelta = new Vector2(1000, 70);
        toastGroup = toast.gameObject.AddComponent<CanvasGroup>(); toastGroup.alpha = 0f;
        var tbg = Img("Smudge", toast, sSmudge, new Color(1, 1, 1, 0.8f)); Stretch(tbg.rectTransform); tbg.rectTransform.offsetMin = new Vector2(-30, -8); tbg.rectTransform.offsetMax = new Vector2(30, 8);
        toastText = Txt("Text", toast, serifItalic, 36, TextAnchor.MiddleCenter, new Color(1f, 0.9f, 0.72f)); Stretch(toastText.rectTransform); SoftShadow(toastText);

        // --- hurt vignette, panel, title, fade (top-most)
        hurtFlash = Img("Hurt", transform, sHurt, new Color(1f, 1f, 1f, 0f)); Stretch(hurtFlash.rectTransform); hurtFlash.raycastTarget = false;
        panel = Img("Panel", transform, null, new Color(1, 1, 1, 0)); panelRt = panel.rectTransform; Stretch(panelRt); panel.preserveAspect = false; panel.enabled = false;
        var title = Rect("Title", transform); Stretch(title); titleGroup = title.gameObject.AddComponent<CanvasGroup>(); titleGroup.alpha = 0f;
        titleText = Txt("Main", title, serifCaps, 100, TextAnchor.MiddleCenter, Ink); var tr = titleText.rectTransform; Stretch(tr); tr.offsetMin = new Vector2(0, 80); SoftShadow(titleText);
        var tfl = Img("Flourish", title, sFlourish, new Color(1, 1, 1, 0.55f)); var tf = tfl.rectTransform; tf.anchorMin = tf.anchorMax = new Vector2(0.5f, 0.5f); tf.sizeDelta = new Vector2(620, 22); tf.anchoredPosition = new Vector2(0, -6);
        subText = Txt("Sub", title, serifItalic, 50, TextAnchor.MiddleCenter, Teal); var st = subText.rectTransform; Stretch(st); st.offsetMax = new Vector2(0, -110); SoftShadow(subText);
        promptText = Txt("Prompt", title, serif, 32, TextAnchor.LowerCenter, Faint); var pt = promptText.rectTransform; Stretch(pt); pt.offsetMin = new Vector2(0, 70);
        fade = Img("Fade", transform, null, new Color(0.02f, 0.03f, 0.03f, 0)); Stretch(fade.rectTransform); fade.raycastTarget = false;
        title.SetSiblingIndex(fade.transform.GetSiblingIndex()); // title above panel, below fade
        captionBox.SetAsLastSibling(); fade.transform.SetAsLastSibling();   // captions read over the painted panel
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime, t = Time.unscaledTime;
        if (hurtT > 0f) { hurtT -= dt; var c = hurtFlash.color; float k = Mathf.Clamp01(hurtT / 0.7f); c.a = k * k * 0.8f; hurtFlash.color = c; }
        // Glimmer icon twinkles irregularly; pops when one arrives
        if (glimPop > 0f) glimPop -= dt * 2.5f;
        float tw = Mathf.PerlinNoise(t * 1.3f, 3.1f);
        glimIcon.rectTransform.localScale = Vector3.one * (0.94f + 0.12f * tw + 0.45f * Mathf.Max(0, glimPop) * Mathf.Max(0, glimPop));
        glimIcon.color = new Color(1, 1, 1, 0.8f + 0.2f * tw);
        float ta = t < toastUntil ? 1f : 0f; toastGroup.alpha = Mathf.MoveTowards(toastGroup.alpha, ta, dt * 2.5f);
        // living petals sway a little, each on its own
        for (int i = 0; i < petalImgs.Count; i++)
        {
            var im = petalImgs[i]; float n = Mathf.PerlinNoise(i * 3.7f, t * 0.6f) - 0.5f;
            im.rectTransform.localRotation = Quaternion.Euler(0, 0, petalTilt[i] + (im.sprite == sPetal ? n * 9f : 0f));
        }
        if (panelOn) { float k = (t - panelT0) / 14f; float s = Mathf.Lerp(1.02f, 1.12f, k); panelRt.localScale = new Vector3(s, s, 1); }
        if (titleGroup.alpha > 0.5f) promptText.color = new Color(Faint.r, Faint.g, Faint.b, 0.45f + 0.3f * Mathf.PerlinNoise(t * 0.8f, 9f));
    }

    // ----------------------------------------------------------------------------- API
    public void ShowHUD(bool on) { StartCoroutine(FadeGroup(hudGroup, on ? 1f : 0f, 0.8f)); }

    public void SetPetals(int cur, int max)
    {
        while (petalImgs.Count < max)
        {
            int i = petalImgs.Count;
            var im = Img("Petal" + i, petalRow, sPetal, Color.white); var r = im.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0, 0.5f); r.pivot = new Vector2(0.5f, 0.15f); r.sizeDelta = new Vector2(46, 66);
            r.anchoredPosition = new Vector2(26 + i * 50, -14 + Random.Range(-3f, 3f));
            petalImgs.Add(im); petalTilt.Add(Random.Range(-14f, 14f));
        }
        for (int i = 0; i < petalImgs.Count; i++)
        {
            bool alive = i < cur;
            if (shownPetals >= 0 && !alive && i < shownPetals) StartCoroutine(PetalFalls(petalImgs[i]));   // a lost petal drops away
            petalImgs[i].gameObject.SetActive(i < max);
            petalImgs[i].sprite = alive ? sPetal : sPetalEmpty;
            petalImgs[i].color = alive ? Color.white : new Color(1, 1, 1, 0.55f);
            petalImgs[i].rectTransform.localScale = Vector3.one * (alive ? 1f : 0.92f);
        }
        shownPetals = cur;
    }

    IEnumerator PetalFalls(Image src)
    {
        var im = Img("Falling", src.rectTransform.parent, sPetal, Color.white); var r = im.rectTransform;
        r.anchorMin = r.anchorMax = src.rectTransform.anchorMin; r.pivot = src.rectTransform.pivot; r.sizeDelta = src.rectTransform.sizeDelta;
        Vector2 p0 = src.rectTransform.anchoredPosition; float rot0 = src.rectTransform.localEulerAngles.z, drift = Random.Range(18f, 36f), t = 0f;
        while (t < 1.1f)
        {
            t += Time.unscaledDeltaTime; float k = t / 1.1f;
            r.anchoredPosition = p0 + new Vector2(Mathf.Sin(k * 7f) * 10f + drift * k, -70f * k * k);
            r.localRotation = Quaternion.Euler(0, 0, rot0 + Mathf.Sin(k * 6f) * 35f + 60f * k);
            im.color = new Color(1, 1, 1, 1f - k); yield return null;
        }
        Destroy(im.gameObject);
    }

    public void SetGlimmers(int n, bool pop) { glimText.text = n.ToString(); if (pop) glimPop = 1f; }

    public void Hurt() { hurtT = 0.7f; }

    public void Toast(string text, float seconds = 3f)
    {
        if (toastText.text != text || Time.unscaledTime >= toastUntil) HollowAudio.Play("sfx_ui_toast", 0.35f, 0.04f);
        toastText.text = text; toastUntil = Time.unscaledTime + seconds;
    }

    public void PlaySfx(AudioClip c, float pitch = 1f, float vol = 1f) { HollowAudio.Play(c, vol, pitch); }

    // Plays a voiced line with a caption; returns the time it occupies.
    public float Say(string speaker, string text, AudioClip clip, Color speakerColor, bool italic = false)
    {
        speakerText.text = speaker; speakerText.color = speakerColor;
        flourish.enabled = !string.IsNullOrEmpty(speaker);
        flourish.color = new Color(speakerColor.r, speakerColor.g, speakerColor.b, 0.5f);
        lineText.text = text; lineText.font = italic ? serifItalic : serif; lineText.fontStyle = FontStyle.Normal;
        voice.Stop(); voice.pitch = 1f;
        if (clip) { voice.clip = clip; voice.Play(); }
        StopCoroutine(nameof(CaptionIn)); StartCoroutine(nameof(CaptionIn));
        return clip ? clip.length + 0.5f : 2.5f + text.Length * 0.04f;
    }
    IEnumerator CaptionIn() { yield return FadeGroup(captionGroup, 1f, 0.35f); }
    public void StopVoice() { voice.Stop(); }
    public void HideCaption() { StartCoroutine(FadeGroup(captionGroup, 0f, 0.5f)); }

    public void Portrait(Sprite s)
    {
        portrait.sprite = s; portrait.enabled = s != null;
        var lr = lineText.rectTransform; lr.anchorMin = new Vector2(s ? 0.24f : 0.18f, 0);
        var sr = speakerText.rectTransform; sr.anchorMin = new Vector2(s ? 0.26f : 0.2f, 0);
        flourish.rectTransform.anchorMin = flourish.rectTransform.anchorMax = new Vector2(s ? 0.53f : 0.5f, 0);
    }

    public void Hint(string key, string label)
    {
        // one river stone per key ("A D", "J K L", "Space"), each set down by hand at its own small angle
        for (int i = hintKeys.childCount - 1; i >= 0; i--) Destroy(hintKeys.GetChild(i).gameObject);
        float x = 0f;
        foreach (var k in key.Split(' '))
        {
            if (k.Length == 0) continue;
            float w = k.Length == 1 ? 84f : 50f + 24f * k.Length;
            var st = Img("Key_" + k, hintKeys, sKey, Color.white); var r = st.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0, 0.5f); r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = new Vector2(w, 84f);
            r.anchoredPosition = new Vector2(x + w / 2f, Random.Range(-3f, 3f)); r.localRotation = Quaternion.Euler(0, 0, Random.Range(-6f, 6f));
            var tx = Txt("Letter", r, serifCaps, k.Length == 1 ? 44 : 34, TextAnchor.MiddleCenter, new Color(0.95f, 0.93f, 0.84f)); Stretch(tx.rectTransform); tx.rectTransform.offsetMin = new Vector2(0, 4);
            tx.text = k; x += w + 10f;
        }
        hintLabel.text = label;
        float lw = hintLabel.preferredWidth, total = x + 18f + lw;
        hintKeys.anchoredPosition = new Vector2(-total / 2f, 0); hintLabel.rectTransform.anchoredPosition = new Vector2(-total / 2f + x + 18f, 0);
        hintLabel.rectTransform.sizeDelta = new Vector2(lw + 10f, 100f);
        HollowAudio.Play("sfx_ui_hint", 0.45f, 0.04f);
        StartCoroutine(FadeGroup(hintGroup, 1f, 0.4f));
    }
    public void HideHint() { StartCoroutine(FadeGroup(hintGroup, 0f, 0.4f)); }

    public IEnumerator Fade(float to, float seconds)
    {
        float from = fade.color.a; float t = 0f;
        while (t < seconds) { t += Time.unscaledDeltaTime; var c = fade.color; c.a = Mathf.Lerp(from, to, Mathf.SmoothStep(0, 1, t / seconds)); fade.color = c; yield return null; }
        var e = fade.color; e.a = to; fade.color = e;
    }

    public void ShowPanel(Sprite s) { panel.sprite = s; panel.enabled = s != null; panel.color = Color.white; panelT0 = Time.unscaledTime; panelOn = s != null; FitCover(); }
    void FitCover()
    {
        if (!panel.sprite) return;
        float sa = panel.sprite.rect.width / panel.sprite.rect.height; var cr = ((RectTransform)transform).rect; float ca = cr.width / Mathf.Max(1f, cr.height);
        panelRt.anchorMin = panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.sizeDelta = sa > ca ? new Vector2(cr.height * sa, cr.height) : new Vector2(cr.width, cr.width / sa);
    }

    public void Title(string main, string sub, string prompt) { titleText.text = main; subText.text = sub; promptText.text = prompt; StartCoroutine(FadeGroup(titleGroup, 1f, 1.6f)); }

    // ----------------------------------------------------------------------------- helpers
    IEnumerator FadeGroup(CanvasGroup g, float to, float s)
    {
        float from = g.alpha, t = 0f;
        while (t < s) { t += Time.unscaledDeltaTime; g.alpha = Mathf.Lerp(from, to, Mathf.SmoothStep(0, 1, t / s)); yield return null; }
        g.alpha = to;
    }

    static RectTransform Rect(string n, Transform p) { var go = new GameObject(n, typeof(RectTransform)); go.transform.SetParent(p, false); return (RectTransform)go.transform; }
    static void Stretch(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; }
    static Image Img(string n, Transform p, Sprite s, Color c) { var r = Rect(n, p); var i = r.gameObject.AddComponent<Image>(); i.sprite = s; i.color = c; i.raycastTarget = false; return i; }
    static Text Txt(string n, Transform p, Font f, int size, TextAnchor a, Color c)
    {
        var r = Rect(n, p); var t = r.gameObject.AddComponent<Text>(); t.font = f; t.fontSize = size; t.alignment = a; t.color = c; t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow; return t;
    }
    // two faint offset shadows read as a soft ink bleed rather than a hard drop shadow
    static void SoftShadow(Text t)
    {
        var a = t.gameObject.AddComponent<Shadow>(); a.effectColor = new Color(0.02f, 0.04f, 0.03f, 0.45f); a.effectDistance = new Vector2(1.5f, -1.5f);
        var b = t.gameObject.AddComponent<Shadow>(); b.effectColor = new Color(0.02f, 0.04f, 0.03f, 0.25f); b.effectDistance = new Vector2(3f, -3.5f);
    }

    // kept for older callers
    public static Sprite MakeGlow() => HollowFX.Glow;
}
