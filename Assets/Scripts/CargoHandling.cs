using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Handling marks and stacking rules for cargo (modelled on the ISO 780 package marks):
/// "this way up", "fragile", "do not stack" and a maximum load allowed on top.
/// Rules are looked up by cargo name, pictogram stickers go on the box sides, and
/// <see cref="StackProblem"/> says whether putting one box on another breaks a rule.
/// </summary>
public static class CargoHandling
{
    public struct Rules
    {
        public bool thisWayUp;
        public bool fragile;
        public bool noStack;
        public float maxTopLoadKg;   // total weight allowed on top of this box
    }

    // ---------- Rule table ----------

    /// <summary>Handling rules for a cargo type, by its name (as set by the BoxSpawner).</summary>
    public static Rules For(string cargoName, float massKg)
    {
        switch (cargoName)
        {
            // Cartons shrink-wrapped on a pallet: stackable, but the cartons crush under heavy loads
            case "Palette Kartons": return new Rules { thisWayUp = true, maxTopLoadKg = 400f };
            // Solid wooden crate: very sturdy
            case "Holzkiste":       return new Rules { thisWayUp = true, maxTopLoadKg = 1000f };
            // Tall, top-heavy crate: must stand upright and nothing goes on it
            case "Hohe Kiste":      return new Rules { thisWayUp = true, noStack = true };
            // Steel mesh pallet box: built to be stacked
            case "Gitterbox":       return new Rules { maxTopLoadKg = 1500f };
            // Small carton with fragile contents: nothing on top
            case "Karton mittel":   return new Rules { thisWayUp = true, fragile = true };
            default:                return new Rules { maxTopLoadKg = massKg };
        }
    }

    // ---------- Stacking checks ----------

    /// <summary>Total weight resting on <paramref name="box"/> (everything stacked above it), ignoring <paramref name="exclude"/>.</summary>
    public static float LoadOn(CargoItem box, CargoItem exclude = null, int depth = 0)
    {
        if (box == null || depth > 8) return 0f;
        float kg = 0f;
        foreach (var o in CargoItem.all)
        {
            if (o == null || o == exclude || o.stackedOn != box || o.isHeld || !o.placedOnBed) continue;
            kg += o.massKg + LoadOn(o, exclude, depth + 1);
        }
        return kg;
    }

    /// <summary>
    /// What's wrong with <paramref name="top"/> resting on <paramref name="support"/>, or null if it's fine.
    /// Works both for a box being placed (preview) and one already on the stack.
    /// </summary>
    public static string StackProblem(CargoItem top, CargoItem support)
    {
        if (top == null || support == null) return null;

        var r = support.Handling;
        if (r.noStack) return $"{support.name} is marked DO NOT STACK";
        if (r.fragile && r.maxTopLoadKg <= 0f) return $"{support.name} is FRAGILE: nothing on top";

        // The new box (plus anything on it) adds weight to every box down the stack
        float added = top.massKg + LoadOn(top, null);
        int guard = 0;
        for (var b = support; b != null && guard++ < 8; b = b.stackedOn)
        {
            float load = LoadOn(b, top) + added;
            if (load > b.Handling.maxTopLoadKg + 0.01f)
                return $"{b.name} takes max {b.Handling.maxTopLoadKg:0} kg on top ({load:0} kg)";
            if (b.Handling.noStack) break;
        }

        if (top.massKg > support.massKg)
            return $"heavy on light: {top.name} ({top.massKg:0} kg) on {support.name} ({support.massKg:0} kg)";

        return null;
    }

    /// <summary>Short one-line summary of the marks, for tooltips.</summary>
    public static string Summary(Rules r)
    {
        var parts = new List<string>(4);
        if (r.thisWayUp) parts.Add("This way up");
        if (r.fragile) parts.Add("<color=#F87171>Fragile</color>");
        if (r.noStack) parts.Add("<color=#F87171>Do not stack</color>");
        else if (r.maxTopLoadKg > 0f) parts.Add($"Max {r.maxTopLoadKg:0} kg on top");
        else parts.Add("<color=#F87171>Nothing on top</color>");
        return string.Join("  •  ", parts);
    }

    // ---------- Stickers ----------
    // Small square pictogram stickers in the style of the ISO 780 package marks,
    // drawn into textures in code (no image files needed).

    /// <summary>Set false to hide the stickers (the marks are still listed in the box tooltip).</summary>
    public static bool ShowStickers = true;

    enum Icon { Up, Fragile, NoStack, MaxLoad }

    static readonly Dictionary<Icon, Material> iconMats = new Dictionary<Icon, Material>();
    const int TexSize = 128;

    /// <summary>Sticks small pictogram stickers in the top corner of each side (and the top, for no-stack / fragile boxes).</summary>
    public static void BuildLabels(CargoItem item)
    {
        if (!ShowStickers) return;
        var r = item.Handling;
        Transform t = item.transform;
        Vector3 s = t.localScale;
        if (s.x <= 0f || s.y <= 0f || s.z <= 0f) return;

        var icons = new List<Icon>(3);
        if (r.thisWayUp) icons.Add(Icon.Up);
        if (r.fragile) icons.Add(Icon.Fragile);
        if (r.noStack) icons.Add(Icon.NoStack);
        else if (r.maxTopLoadKg > 0f) icons.Add(Icon.MaxLoad);
        if (icons.Count == 0) return;

        // Child that undoes the box's non-uniform scale, so stickers can be laid out in metres
        var root = new GameObject("HandlingLabels").transform;
        root.SetParent(t, false);
        root.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
        Vector3 half = s * 0.5f;
        const float gap = 0.004f;   // clear of the crate model, which bulges a little past the box

        AddSide(root, Vector3.right, half.x, half.z * 2f, half.y, icons, r, gap);
        AddSide(root, Vector3.left, half.x, half.z * 2f, half.y, icons, r, gap);
        AddSide(root, Vector3.forward, half.z, half.x * 2f, half.y, icons, r, gap);
        AddSide(root, Vector3.back, half.z, half.x * 2f, half.y, icons, r, gap);

        if (r.noStack || r.fragile)
        {
            float size = Mathf.Clamp(Mathf.Min(half.x, half.z) * 0.5f, 0.04f, 0.08f);
            var go = Sticker(root, r.noStack ? Icon.NoStack : Icon.Fragile, size, r);
            go.transform.localPosition = new Vector3(0f, half.y + gap, 0f);
            go.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        }
    }

    static void AddSide(Transform root, Vector3 outward, float faceDist, float faceWidth, float halfHeight,
                        List<Icon> icons, Rules r, float gap)
    {
        const float spacing = 0.008f;
        float size = Mathf.Clamp(Mathf.Min(faceWidth, halfHeight * 2f) * 0.18f, 0.035f, 0.06f);
        // Shrink if the row would not fit across the face
        float maxSize = (faceWidth * 0.8f - spacing * (icons.Count - 1)) / icons.Count;
        size = Mathf.Min(size, maxSize);
        float margin = Mathf.Max(0.01f, size * 0.3f);

        // Viewed from outside, "right" along the face is this direction
        Vector3 faceRight = Vector3.Cross(outward, Vector3.up);
        float rowWidth = icons.Count * size + (icons.Count - 1) * spacing;
        float x0 = -faceWidth * 0.5f + margin + size * 0.5f;          // top-left corner of the face
        if (x0 + rowWidth > faceWidth * 0.5f) x0 = -rowWidth * 0.5f + size * 0.5f;
        float y = halfHeight - margin - size * 0.5f;

        for (int i = 0; i < icons.Count; i++)
        {
            var go = Sticker(root, icons[i], size, r);
            float x = x0 + i * (size + spacing);
            go.transform.localPosition = outward * (faceDist + gap) + faceRight * x + Vector3.up * y;
            go.transform.localRotation = Quaternion.LookRotation(-outward, Vector3.up);
        }
    }

    static GameObject Sticker(Transform parent, Icon icon, float size, Rules r)
    {
        var go = RuntimeMaterials.Primitive(PrimitiveType.Quad);
        go.name = "Sticker_" + icon;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localScale = new Vector3(size, size, 1f);
        var mr = go.GetComponent<Renderer>();
        mr.sharedMaterial = IconMaterial(icon);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // The load limit needs its number: small print along the bottom of the sticker
        if (icon == Icon.MaxLoad)
        {
            var textGo = new GameObject("Text");
            textGo.transform.SetParent(go.transform, false);
            textGo.transform.localPosition = new Vector3(0f, -0.3f, -0.001f);
            textGo.transform.localScale = new Vector3(1f / size, 1f / size, 1f);
            var tmp = textGo.AddComponent<TextMeshPro>();
            tmp.text = $"<b>MAX {r.maxTopLoadKg:0} kg</b>";
            tmp.color = new Color(0.08f, 0.08f, 0.1f);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.01f;
            tmp.fontSizeMax = 0.5f;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(size * 0.8f, size * 0.18f);
        }
        return go;
    }

    // ---------- Pictogram drawing ----------

    static Material IconMaterial(Icon icon)
    {
        if (iconMats.TryGetValue(icon, out var m) && m != null) return m;
        var tex = DrawIcon(icon);
        var shader = RuntimeMaterials.UnlitTextureShader;
        if (shader != null) m = new Material(shader) { mainTexture = tex };
        else
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            m.SetTexture("_BaseMap", tex);
        }
        m.name = "Sticker_" + icon;
        iconMats[icon] = m;
        return m;
    }

    static readonly Color Paper = new Color(0.97f, 0.96f, 0.92f);
    static readonly Color Ink = new Color(0.08f, 0.08f, 0.1f);
    static readonly Color Red = new Color(0.85f, 0.12f, 0.12f);

    static Texture2D DrawIcon(Icon icon)
    {
        var px = new Color[TexSize * TexSize];
        float aa = 1.2f / TexSize;   // anti-aliasing width in UV units
        var mid = new Vector2(0.5f, 0.5f);
        for (int yy = 0; yy < TexSize; yy++)
        for (int xx = 0; xx < TexSize; xx++)
        {
            var p = new Vector2((xx + 0.5f) / TexSize, (yy + 0.5f) / TexSize);
            Color c = Paper;
            // Thin border just inside the edge
            c = Color.Lerp(c, Ink, Cover(Mathf.Abs(RectSdf(p, mid, new Vector2(0.44f, 0.44f))) - 0.012f, aa));
            switch (icon)
            {
                case Icon.Up:
                    for (int k = 0; k < 2; k++)
                    {
                        float x = k == 0 ? 0.36f : 0.64f;
                        c = Color.Lerp(c, Ink, Cover(RectSdf(p, new Vector2(x, 0.42f), new Vector2(0.035f, 0.16f)), aa));
                        c = Color.Lerp(c, Ink, Cover(PolySdf(p, new Vector2(x - 0.11f, 0.56f), new Vector2(x + 0.11f, 0.56f), new Vector2(x, 0.8f)), aa));
                    }
                    c = Color.Lerp(c, Ink, Cover(RectSdf(p, new Vector2(0.5f, 0.2f), new Vector2(0.27f, 0.025f)), aa));
                    break;

                case Icon.Fragile:
                {
                    float glass = Mathf.Min(
                        PolySdf(p, new Vector2(0.69f, 0.8f), new Vector2(0.31f, 0.8f), new Vector2(0.34f, 0.6f),
                                   new Vector2(0.44f, 0.51f), new Vector2(0.56f, 0.51f), new Vector2(0.66f, 0.6f)),
                        Mathf.Min(RectSdf(p, new Vector2(0.5f, 0.37f), new Vector2(0.025f, 0.15f)),
                                  RectSdf(p, new Vector2(0.5f, 0.2f), new Vector2(0.14f, 0.025f))));
                    // Crack through the bowl
                    float crack = Mathf.Min(Seg(p, new Vector2(0.47f, 0.82f), new Vector2(0.54f, 0.71f)),
                                  Mathf.Min(Seg(p, new Vector2(0.54f, 0.71f), new Vector2(0.46f, 0.63f)),
                                            Seg(p, new Vector2(0.46f, 0.63f), new Vector2(0.52f, 0.55f)))) - 0.016f;
                    c = Color.Lerp(c, Red, Cover(Mathf.Max(glass, -crack), aa));
                    break;
                }

                case Icon.NoStack:
                    // Box below (solid), box above (outline), crossed out in red
                    c = Color.Lerp(c, Ink, Cover(RectSdf(p, new Vector2(0.5f, 0.28f), new Vector2(0.19f, 0.12f)), aa));
                    c = Color.Lerp(c, Ink, Cover(Mathf.Abs(RectSdf(p, new Vector2(0.5f, 0.62f), new Vector2(0.17f, 0.11f))) - 0.018f, aa));
                    c = Color.Lerp(c, Red, Cover(Mathf.Min(Seg(p, new Vector2(0.25f, 0.44f), new Vector2(0.75f, 0.82f)),
                                                           Seg(p, new Vector2(0.25f, 0.82f), new Vector2(0.75f, 0.44f))) - 0.035f, aa));
                    break;

                case Icon.MaxLoad:
                    // Weight resting on a box; the kg figure is printed below by TMP
                    c = Color.Lerp(c, Ink, Cover(RectSdf(p, new Vector2(0.5f, 0.44f), new Vector2(0.21f, 0.1f)), aa));
                    c = Color.Lerp(c, Ink, Cover(PolySdf(p, new Vector2(0.38f, 0.58f), new Vector2(0.62f, 0.58f),
                                                            new Vector2(0.57f, 0.8f), new Vector2(0.43f, 0.8f)), aa));
                    // Downward arrow cut out of the weight
                    c = Color.Lerp(c, Paper, Cover(PolySdf(p, new Vector2(0.5f, 0.62f), new Vector2(0.55f, 0.73f), new Vector2(0.45f, 0.73f)), aa));
                    break;
            }
            px[yy * TexSize + xx] = c;
        }
        var tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, true)
        {
            name = "StickerTex_" + icon,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4
        };
        tex.SetPixels(px);
        tex.Apply(true, true);
        return tex;
    }

    static float Cover(float sdf, float aa) => Mathf.Clamp01(0.5f - sdf / aa);

    static float RectSdf(Vector2 p, Vector2 c, Vector2 h)
    {
        Vector2 d = new Vector2(Mathf.Abs(p.x - c.x) - h.x, Mathf.Abs(p.y - c.y) - h.y);
        return new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f);
    }

    static float Seg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 pa = p - a, ba = b - a;
        float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
        return (pa - ba * h).magnitude;
    }

    /// <summary>Approximate signed distance to a convex polygon (vertices counter-clockwise).</summary>
    static float PolySdf(Vector2 p, params Vector2[] v)
    {
        float d = float.MinValue;
        for (int i = 0; i < v.Length; i++)
        {
            Vector2 a = v[i], b = v[(i + 1) % v.Length];
            Vector2 e = (b - a).normalized;
            Vector2 n = new Vector2(e.y, -e.x);   // outward for counter-clockwise order
            d = Mathf.Max(d, Vector2.Dot(p - a, n));
        }
        return d;
    }
}
