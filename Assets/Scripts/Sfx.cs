using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Small procedural sound library: every clip is synthesised in code on first use,
/// so the project needs no audio files. Call e.g. <c>Sfx.Play(Sfx.Kind.Thud, pos)</c>.
/// Sounds are 3D (positioned in the world) and played from a small pool of AudioSources.
/// Most sounds have several slightly different variants so repeats don't sound robotic.
/// </summary>
public class Sfx : MonoBehaviour
{
    public enum Kind
    {
        RatchetClick,   // one handbrake-style notch while cranking
        RatchetFull,    // notch + lever-stop clunk at max tension
        RatchetReturn,  // light tick of the pawl when the handle swings back
        StrapZip,       // strap laid over cargo: same simple pop
        StrapRelease,   // strap removed: simple pop
        Thud,           // cargo set down / landing
        MatSlap,        // rubber mat laid on the bed
        Snap,           // edge protector clipped on
        UiTick,         // board buttons
    }

    public static float MasterVolume = 1f;

    const int SampleRate = 44100;
    const int PoolSize = 12;
    const int Variants = 4;

    static Sfx instance;
    static readonly Dictionary<int, AudioClip> clips = new Dictionary<int, AudioClip>();

    readonly List<AudioSource> pool = new List<AudioSource>();
    int next;

    // ---------- Public API ----------

    public static void Play(Kind kind, Vector3 position, float volume = 1f, float pitch = 1f)
    {
        // Your own recordings win: any clip in Assets/Resources/Sfx named after the kind
        // (e.g. "RatchetClick", "RatchetClick 2", "RatchetClick_b") replaces the generated sound.
        var own = OwnClips(kind);
        var clip = own.Count > 0 ? own[Random.Range(0, own.Count)]
                                 : GetClip(kind, Random.Range(0, VariantCount(kind)));
        if (clip == null) return;
        if (instance == null)
        {
            var go = new GameObject("Sfx");
            instance = go.AddComponent<Sfx>();
        }
        instance.PlayAt(clip, position, volume * MasterVolume, pitch);
    }

    /// <summary>Cargo landing sound: heavier loads sound deeper and louder.</summary>
    public static void PlayThud(Vector3 position, float massKg, float intensity = 1f)
    {
        float heavy = Mathf.InverseLerp(20f, 900f, massKg);
        Play(Kind.Thud, position, Mathf.Lerp(0.75f, 1f, heavy) * Mathf.Clamp01(intensity),
             Mathf.Lerp(1.25f, 0.8f, heavy) * Random.Range(0.96f, 1.04f));
    }

    // ---------- Pool ----------

    void Awake()
    {
        for (int i = 0; i < PoolSize; i++)
        {
            var go = new GameObject("SfxVoice" + i);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 0.6f;
            src.maxDistance = 12f;
            src.dopplerLevel = 0f;
            pool.Add(src);
        }
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    /// <summary>Builds (or returns the cached) clip for one variant — used to preview sounds in the editor.</summary>
    public static AudioClip GetPreviewClip(Kind kind, int variant) => GetClip(kind, Mathf.Clamp(variant, 0, VariantCount(kind) - 1));

    void PlayAt(AudioClip clip, Vector3 pos, float volume, float pitch)
    {
        if (pool.Count == 0) return;   // not initialised (e.g. called outside Play mode)
        // Prefer an idle voice; otherwise steal the oldest one
        AudioSource src = null;
        for (int i = 0; i < pool.Count; i++)
        {
            var s = pool[(next + i) % pool.Count];
            if (!s.isPlaying) { src = s; break; }
        }
        if (src == null) src = pool[next];
        next = (pool.IndexOf(src) + 1) % pool.Count;

        src.transform.position = pos;
        src.pitch = pitch;
        src.volume = Mathf.Clamp01(volume);
        src.clip = clip;
        src.Play();
    }

    // ---------- Clip cache ----------

    static int VariantCount(Kind kind) => kind == Kind.UiTick ? 1 : Variants;

    static Dictionary<Kind, List<AudioClip>> ownClips;

    /// <summary>Audio files in Assets/Resources/Sfx whose name starts with the kind's name.</summary>
    static List<AudioClip> OwnClips(Kind kind)
    {
        if (ownClips == null)
        {
            ownClips = new Dictionary<Kind, List<AudioClip>>();
            foreach (Kind k in System.Enum.GetValues(typeof(Kind))) ownClips[k] = new List<AudioClip>();
            var names = System.Enum.GetNames(typeof(Kind));
            foreach (var c in Resources.LoadAll<AudioClip>("Sfx"))
            {
                // Longest matching name first, so "RatchetFull" isn't taken for "Ratchet..."
                Kind? best = null; int bestLen = 0;
                foreach (var n in names)
                    if (c.name.StartsWith(n, System.StringComparison.OrdinalIgnoreCase) && n.Length > bestLen)
                    { best = (Kind)System.Enum.Parse(typeof(Kind), n); bestLen = n.Length; }
                if (best.HasValue) ownClips[best.Value].Add(c);
                else Debug.LogWarning($"Sfx: '{c.name}' in Resources/Sfx doesn't start with a sound name ({string.Join(", ", names)})");
            }
        }
        return ownClips[kind];
    }

    static AudioClip GetClip(Kind kind, int variant)
    {
        int key = (int)kind * 16 + variant;
        if (clips.TryGetValue(key, out var c) && c != null) return c;

        var rnd = new System.Random(key * 7919 + 13);
        float[] data = kind switch
        {
            Kind.RatchetClick => RatchetClick(rnd),
            Kind.RatchetFull => RatchetFull(rnd),
            Kind.RatchetReturn => RatchetClick(rnd),
            Kind.StrapZip => StrapPop(rnd),
            Kind.StrapRelease => StrapPop(rnd),
            Kind.Thud => Thud(rnd),
            Kind.MatSlap => MatSlap(rnd),
            Kind.Snap => Snap(rnd),
            Kind.UiTick => UiTick(),
            _ => null
        };
        if (data == null) return null;
        FadeEdges(data);
        Normalize(data, 0.9f);
        c = AudioClip.Create($"Sfx_{kind}_{variant}", data.Length, 1, SampleRate, false);
        c.SetData(data, 0);
        clips[key] = c;
        return c;
    }

    // ---------- DSP helpers ----------

    static float[] Buffer(float seconds) => new float[Mathf.CeilToInt(seconds * SampleRate)];
    static float T(int i) => (float)i / SampleRate;
    const float TwoPi = 2f * Mathf.PI;

    static float R(System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);
    static float White(System.Random r) => (float)(r.NextDouble() * 2.0 - 1.0);

    /// <summary>
    /// State-variable filter (Chamberlin). Returns the band-pass, low-pass or high-pass output.
    /// Keep fc below ~7 kHz for stability at 44.1 kHz.
    /// </summary>
    struct Svf
    {
        float low, band;
        public float Process(float x, float fc, float q, out float lp, out float hp)
        {
            float f = 2f * Mathf.Sin(Mathf.PI * Mathf.Min(fc, 7000f) / SampleRate);
            low += f * band;
            float high = x - low - band / q;
            band += f * high;
            lp = low; hp = high;
            return band;
        }
    }

    /// <summary>A decaying sine "mode" (one resonance of a struck object).</summary>
    static void AddMode(float[] d, float at, float hz, float amp, float decay)
    {
        int start = Mathf.FloorToInt(at * SampleRate);
        for (int i = start; i < d.Length; i++)
        {
            float t = T(i - start);
            float env = Mathf.Exp(-t / decay);
            if (env < 0.0005f) break;
            d[i] += amp * env * Mathf.Sin(TwoPi * hz * t);
        }
    }

    /// <summary>A short filtered noise burst (the "contact" part of a hit).</summary>
    static void AddNoiseHit(float[] d, float at, float amp, float decay, float fc, float q, int mode, System.Random r)
    {
        int start = Mathf.FloorToInt(at * SampleRate);
        var f = new Svf();
        for (int i = start; i < d.Length; i++)
        {
            float t = T(i - start);
            float env = Mathf.Exp(-t / decay) * Mathf.Clamp01(t / 0.0004f);
            if (t > 0.002f && env < 0.0005f) break;
            float bp = f.Process(White(r), fc, q, out float lp, out float hp);
            float y = mode == 0 ? bp : mode == 1 ? lp : hp;
            d[i] += amp * env * y;
        }
    }

    // ---------- Sounds ----------

    // ---- Ratchet: car-handbrake style ----
    // A handbrake ratchet is dry: the pawl snaps over small teeth with short "krk" ticks
    // and a dull knock from the lever, with no ringing (ringing sine tones sound like glass).
    // So every tick is built only from very short noise bursts plus one heavily damped low knock.
    static void HandbrakeTick(float[] d, float at, float amp, System.Random r)
    {
        AddNoiseHit(d, at, amp * 0.8f, 0.0012f, R(r, 1200f, 1600f), 0.6f, 0, r); // dry "k"
        AddNoiseHit(d, at, amp * 0.2f, 0.0005f, 4000f, 0.9f, 2, r);              // crisp edge
        AddNoiseHit(d, at, amp * 0.9f, 0.009f, 380f, 0.8f, 1, r);                // heavy muffled body
        AddMode(d, at, R(r, 150f, 180f), amp * 0.45f, 0.018f);                   // lever knock
        AddMode(d, at, R(r, 260f, 300f), amp * 0.2f, 0.012f);
    }

    // One notch while cranking: a slow, heavy "krk-krk-krk" of three teeth, each a little softer.
    static float[] RatchetClick(System.Random r)
    {
        var d = Buffer(0.2f);
        float t = 0.008f;
        HandbrakeTick(d, t, 1f, r);
        t += R(r, 0.045f, 0.055f);
        HandbrakeTick(d, t, 0.85f, r);
        t += R(r, 0.05f, 0.062f);
        HandbrakeTick(d, t, 0.7f, r);
        return d;
    }

    // Last notch at full tension: two ticks, then the lever hits its stop with a firm clunk.
    static float[] RatchetFull(System.Random r)
    {
        var d = Buffer(0.32f);
        HandbrakeTick(d, 0.008f, 1f, r);
        float t = 0.008f + R(r, 0.045f, 0.055f);
        HandbrakeTick(d, t, 0.9f, r);
        t += 0.04f;
        AddNoiseHit(d, t, 0.8f, 0.01f, 600f, 0.7f, 1, r);
        AddMode(d, t, R(r, 130f, 150f), 0.4f, 0.03f);
        AddMode(d, t, R(r, 250f, 280f), 0.2f, 0.02f);
        return d;
    }

    // Strap released: one simple, soft pop as the tension lets go.
    static float[] StrapPop(System.Random r)
    {
        var d = Buffer(0.12f);
        float f0 = R(r, 170f, 210f);
        float phase = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = T(i);
            phase += TwoPi * f0 * (1f + 1.2f * Mathf.Exp(-t / 0.006f)) / SampleRate;
            d[i] += 0.9f * Mathf.Sin(phase) * Mathf.Exp(-t / 0.018f) * Mathf.Clamp01(t / 0.0008f);
        }
        AddNoiseHit(d, 0f, 0.6f, 0.002f, 1800f, 0.8f, 1, r);
        return d;
    }

    // A wooden crate being set down on the truck bed: a short low thump,
    // the hollow knock of the wood, and a tiny bit of contact noise.
    static float[] Thud(System.Random r)
    {
        var d = Buffer(0.3f);
        // Low thump with a slight pitch drop
        float f0 = R(r, 78f, 92f);
        float phase = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = T(i);
            phase += TwoPi * f0 * (1f + 0.35f * Mathf.Exp(-t / 0.012f)) / SampleRate;
            d[i] += 0.9f * Mathf.Sin(phase) * Mathf.Exp(-t / 0.04f) * Mathf.Clamp01(t / 0.001f);
        }
        // Wood body resonances
        float w = R(r, 0.92f, 1.08f);
        AddMode(d, 0f, 175f * w, 0.45f, 0.03f);
        AddMode(d, 0f, 290f * w, 0.32f, 0.022f);
        AddMode(d, 0f, 455f * w, 0.22f, 0.016f);
        AddMode(d, 0f, 720f * w, 0.12f, 0.01f);
        // Contact: low-passed noise, very short
        AddNoiseHit(d, 0f, 0.7f, 0.008f, 1200f, 0.7f, 1, r);
        return d;
    }

    // A rubber mat flopping onto the bed: soft, damped slap with no ring.
    static float[] MatSlap(System.Random r)
    {
        var d = Buffer(0.16f);
        AddNoiseHit(d, 0f, 1f, 0.018f, 700f, 0.7f, 1, r);
        AddNoiseHit(d, 0.004f, 0.4f, 0.01f, 2200f, 1f, 0, r);
        AddMode(d, 0f, R(r, 100f, 120f), 0.4f, 0.025f);
        return d;
    }

    // Plastic edge protector clicking onto the cargo corner: two quick plasticky clicks.
    static float[] Snap(System.Random r)
    {
        var d = Buffer(0.08f);
        AddNoiseHit(d, 0f, 1f, 0.0025f, 2600f, 1.6f, 0, r);
        AddMode(d, 0f, R(r, 1300f, 1500f), 0.3f, 0.006f);
        float t2 = R(r, 0.02f, 0.03f);
        AddNoiseHit(d, t2, 0.6f, 0.002f, 3200f, 1.6f, 0, r);
        AddMode(d, t2, R(r, 1700f, 1900f), 0.15f, 0.005f);
        return d;
    }

    static float[] UiTick()
    {
        var d = Buffer(0.06f);
        for (int i = 0; i < d.Length; i++)
        {
            float t = T(i);
            d[i] = Mathf.Sin(TwoPi * 1250f * t) * Mathf.Exp(-t / 0.012f);
        }
        return d;
    }

    // ---------- Finishing ----------

    /// <summary>Tiny fade-out at the end so clips never stop with a pop.</summary>
    static void FadeEdges(float[] d)
    {
        int n = Mathf.Min(d.Length, 220);
        for (int i = 0; i < n; i++) d[d.Length - 1 - i] *= (float)i / n;
    }

    static void Normalize(float[] d, float peak)
    {
        float max = 0f;
        foreach (var v in d) max = Mathf.Max(max, Mathf.Abs(v));
        if (max < 1e-5f) return;
        float k = peak / max;
        for (int i = 0; i < d.Length; i++) d[i] *= k;
    }
}
