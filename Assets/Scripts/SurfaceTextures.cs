using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Small procedural textures for surfaces that need a material feel without image files:
/// woven strap webbing and rubber-granulate anti-slip mats. Each texture is made once and shared.
/// The webbing is light grey so the renderer's colour (set through a MaterialPropertyBlock) tints it.
/// </summary>
public static class SurfaceTextures
{
    public static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    public static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
    public static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    public static readonly int MainTexStId = Shader.PropertyToID("_MainTex_ST");

    static Texture2D webbingAlongV, webbingAlongU, matAlongV, matAlongU;
    static readonly Dictionary<Color, Texture2D> rollEnds = new Dictionary<Color, Texture2D>();

    /// <summary>
    /// Polyester webbing, one square tile = one belt width. <paramref name="alongV"/>: the belt
    /// runs along the texture's V axis (strap mesh); otherwise along U (side of the roll).
    /// </summary>
    public static Texture2D Webbing(bool alongV = true)
    {
        ref Texture2D cache = ref alongV ? ref webbingAlongV : ref webbingAlongU;
        if (cache != null) return cache;

        const int N = 64;
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            // a = across the belt (0..1), l = along it (in texels)
            float a = (alongV ? x : y) / (float)(N - 1);
            int l = alongV ? y : x;
            int c = alongV ? x : y;

            // Twill weave: diagonal ribs that step one thread per row
            int twill = ((c / 2) + l) % 4;
            float v = twill < 2 ? 0.92f : 0.78f;
            // Fine crosswise threads
            v *= (l % 2 == 0) ? 1f : 0.94f;
            // Tight woven selvedge at both edges, then a stitched line just inside
            if (a < 0.06f || a > 0.94f) v *= 0.8f;
            // Dark tracer stripes, like on real lashing straps: the belt stays visible on wood
            else if ((a > 0.17f && a < 0.27f) || (a > 0.73f && a < 0.83f)) v *= 0.22f;
            else if (Mathf.Abs(a - 0.12f) < 0.015f || Mathf.Abs(a - 0.88f) < 0.015f) v *= (l % 6 < 4) ? 0.72f : 1f;
            px[y * N + x] = new Color(v, v, v, 1f);
        }
        cache = Make(px, N, "Webbing");
        return cache;
    }

    /// <summary>
    /// Anti-slip mat, one square tile = one mat width: dark rubber crumbs with blue flecks and a blue
    /// band along both edges, so it stands out on the dark trailer floor. Already coloured.
    /// <paramref name="alongV"/>: the strip runs along the texture's V axis, otherwise along U (side of the roll).
    /// </summary>
    public static Texture2D Mat(bool alongV = true)
    {
        ref Texture2D cache = ref alongV ? ref matAlongV : ref matAlongU;
        if (cache != null) return cache;
        const int N = 128, Cell = 4, Cells = N / Cell;
        const int Band = 16;   // texels, an eighth of the width on each side
        var blue = new Color(0.13f, 0.5f, 1f);
        var px = new Color[N * N];
        var r = new System.Random(4211);
        var crumbs = new Color[Cells * Cells];
        for (int i = 0; i < crumbs.Length; i++)
        {
            float v = 0.1f + (float)r.NextDouble() * 0.14f;
            crumbs[i] = r.NextDouble() < 0.1 ? blue * 0.9f : new Color(v, v, v * 1.1f);
        }
        for (int l = 0; l < N; l++)       // along the strip
        for (int a = 0; a < N; a++)       // across it
        {
            // Jitter the cell lookup a little so crumbs aren't perfect squares
            int ja = (a + (int)(Mathf.Sin(l * 0.9f) * 1.5f) + N) % N;
            int jl = (l + (int)(Mathf.Cos(a * 0.7f) * 1.5f) + N) % N;
            Color c = a < Band || a >= N - Band ? blue : crumbs[(jl / Cell) * Cells + ja / Cell];
            c *= 0.9f + 0.1f * (float)r.NextDouble();
            c.a = 1f;
            px[alongV ? l * N + a : a * N + l] = c;
        }
        cache = Make(px, N, "AntiSlipMat");
        return cache;
    }

    /// <summary>End of a wound strap or mat roll: its layers as rings around a cardboard core. Already coloured.</summary>
    public static Texture2D RollEnd(Color belt)
    {
        if (rollEnds.TryGetValue(belt, out var done) && done != null) return done;
        const int N = 128;
        var px = new Color[N * N];
        var core = new Color(0.55f, 0.42f, 0.28f);
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
            float rr = Mathf.Sqrt(dx * dx + dy * dy);
            Color c;
            if (rr < 0.22f) c = new Color(0.12f, 0.1f, 0.08f);              // hole
            else if (rr < 0.34f) c = core;                                 // cardboard core
            else
            {
                // One ring per wound layer; a thin dark gap between layers
                float layer = (rr - 0.34f) / 0.66f * 13f;
                float f = layer - Mathf.Floor(layer);
                c = belt * (f < 0.18f ? 0.6f : 0.95f + 0.05f * Mathf.Sin(layer * 2.1f));
                c.a = 1f;
            }
            px[y * N + x] = c;
        }
        return rollEnds[belt] = Make(px, N, "RollEnd");
    }

    /// <summary>Puts a texture with tiling on a renderer through its property block (keeps the colour set there).</summary>
    public static void Apply(Renderer r, Texture tex, Vector2 tiling, MaterialPropertyBlock block)
    {
        if (r == null || tex == null) return;
        r.GetPropertyBlock(block);
        var st = new Vector4(tiling.x, tiling.y, 0f, 0f);
        block.SetTexture(BaseMapId, tex);
        block.SetVector(BaseMapStId, st);
        block.SetTexture(MainTexId, tex);
        block.SetVector(MainTexStId, st);
        r.SetPropertyBlock(block);
    }

    static Texture2D Make(Color[] px, int n, string name)
    {
        var t = new Texture2D(n, n, TextureFormat.RGBA32, true)
        {
            name = name,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4
        };
        t.SetPixels(px);
        t.Apply(true, true);
        return t;
    }
}
