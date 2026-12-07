using UnityEngine;

/// <summary>
/// Small procedural textures for surfaces that need a material feel without image files:
/// woven strap webbing and rubber-granulate anti-slip mats. Each texture is made once and shared.
/// Textures are light grey so the renderer's colour (set through a MaterialPropertyBlock) tints them.
/// </summary>
public static class SurfaceTextures
{
    public static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    public static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
    public static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    public static readonly int MainTexStId = Shader.PropertyToID("_MainTex_ST");

    static Texture2D webbingAlongV, webbingAlongU, rubber, rollEnd;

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
            else if (Mathf.Abs(a - 0.12f) < 0.015f || Mathf.Abs(a - 0.88f) < 0.015f) v *= (l % 6 < 4) ? 0.72f : 1f;
            px[y * N + x] = new Color(v, v, v, 1f);
        }
        cache = Make(px, N, "Webbing");
        return cache;
    }

    /// <summary>Rubber granulate (recycled-rubber anti-slip mats): dark grain with a few lighter flecks.</summary>
    public static Texture2D Rubber()
    {
        if (rubber != null) return rubber;
        const int N = 128;
        var px = new Color[N * N];
        var r = new System.Random(4211);
        // Grain: random cells of slightly different brightness (the rubber crumbs)
        const int Cell = 4;
        int cells = N / Cell;
        var shade = new float[cells * cells];
        for (int i = 0; i < shade.Length; i++) shade[i] = 0.3f + (float)r.NextDouble() * 0.5f;
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            // Jitter the cell lookup a little so crumbs aren't perfect squares
            int jx = (x + (int)(Mathf.Sin(y * 0.9f) * 1.5f) + N) % N;
            int jy = (y + (int)(Mathf.Cos(x * 0.7f) * 1.5f) + N) % N;
            float v = shade[(jy / Cell) * cells + (jx / Cell)];
            v *= 0.9f + 0.1f * (float)r.NextDouble();
            px[y * N + x] = new Color(v, v, v, 1f);
        }
        // Occasional light flecks
        for (int k = 0; k < 90; k++)
        {
            int cx = r.Next(N), cy = r.Next(N);
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
                px[((cy + dy) % N) * N + (cx + dx) % N] = new Color(1f, 1f, 1f, 1f);
        }
        rubber = Make(px, N, "RubberGranulate");
        return rubber;
    }

    /// <summary>End of a wound strap roll: belt layers as rings around a cardboard core. Already coloured.</summary>
    public static Texture2D RollEnd(Color belt)
    {
        if (rollEnd != null) return rollEnd;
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
        rollEnd = Make(px, N, "StrapRollEnd");
        return rollEnd;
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
