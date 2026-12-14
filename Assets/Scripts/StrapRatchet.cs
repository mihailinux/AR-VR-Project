using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The look of a lashing ratchet (and the flat hooks at the belt ends), built from code so it needs no
/// model file. The meshes and materials are shared by all straps.
///
/// Every part uses the same axes: +Y runs up along the belt, -X points out of the belt (away from the
/// cargo), Z runs across the belt. The origin is the spool axle, which the handle turns around.
/// </summary>
public static class StrapRatchet
{
    /// <summary>The belt runs this far behind the spool axle.</summary>
    public const float AxleHeight = 0.0145f;
    /// <summary>The frame reaches this far down the belt, and needs this much belt above the axle.</summary>
    public const float FrameBelow = 0.054f, FrameAbove = 0.02f;
    /// <summary>Radius of the webbing wound on the spool: empty, and at full tension.</summary>
    public const float SpoolEmpty = 0.0065f, SpoolFull = 0.0115f;

    /// <summary>Belt width the parts are drawn for (scale Z for another width).</summary>
    public const float Belt = 0.035f;
    /// <summary>The belt leaves the cargo-side line this far above the axle and runs into the spool.</summary>
    public const float FeedLength = 0.058f;
    const float PlateZ = 0.0205f;       // frame side plates
    const float GearZ = 0.0235f;        // toothed wheels, between the frame and the handle
    const float ArmZ = 0.0265f;         // handle arms
    const float Sheet = 0.002f;         // thickness of the steel sheet

    static Mesh frame, spool, webbing, feed, loop, handle, grip, hook;
    static Material steel, darkSteel, rubber;

    public static Material Steel => steel != null ? steel : steel = Metal("RatchetSteel", new Color(0.70f, 0.72f, 0.75f), 0.75f, 0.55f);
    public static Material DarkSteel => darkSteel != null ? darkSteel : darkSteel = Metal("RatchetDarkSteel", new Color(0.36f, 0.38f, 0.41f), 0.7f, 0.45f);
    public static Material Rubber => rubber != null ? rubber : rubber = Metal("RatchetGrip", new Color(0.78f, 0.10f, 0.08f), 0f, 0.35f);

    static Material Metal(string name, Color c, float metallic, float smoothness)
    {
        var m = new Material(RuntimeMaterials.LitShader) { name = name };
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smoothness);
        return m;
    }

    public static Renderer Part(string name, Transform parent, Mesh mesh, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        return r;
    }

    // ---------- Parts ----------

    /// <summary>Fixed part: two side plates, the base plate on the belt and the bolt holding the short end.</summary>
    public static Mesh Frame
    {
        get
        {
            if (frame != null) return frame;
            var b = new Builder();
            var side = new[]
            {
                P(-0.054f, -0.013f), P(-0.054f, -0.006f), P(-0.020f, 0.006f), P(-0.009f, 0.013f),
                P(0.007f, 0.013f), P(0.015f, 0.007f), P(0.020f, -0.004f), P(0.020f, -0.013f)
            };
            foreach (float z in new[] { -PlateZ, PlateZ }) b.Extrude(side, z - Sheet * 0.5f, z + Sheet * 0.5f);
            // Base plate, with the belt right behind it
            b.Box(new Vector3(0.0115f, -0.029f, 0f), new Vector3(0.002f, 0.028f, PlateZ * 2f));
            b.Cylinder(0.0075f, -0.047f, 0.0026f, PlateZ + 0.003f, 12);          // bolt
            foreach (float z in new[] { -1f, 1f }) b.Disc(0.0075f, -0.047f, 0.0045f, z * (PlateZ + 0.003f), 0.003f, 6);   // its nuts
            return frame = b.ToMesh("RatchetFrame");
        }
    }

    /// <summary>Turning part: axle and the two toothed wheels.</summary>
    public static Mesh Spool
    {
        get
        {
            if (spool != null) return spool;
            var b = new Builder();
            b.Cylinder(0f, 0f, 0.0045f, ArmZ + 0.003f, 12);
            foreach (float s in new[] { -1f, 1f })
            {
                const int teeth = 13;
                var gear = new Vector2[teeth * 2];
                for (int i = 0; i < teeth; i++)
                {
                    // Saw teeth: a long flank and a steep one
                    float a = i * Mathf.PI * 2f / teeth, a2 = a + Mathf.PI * 2f / teeth * 0.8f;
                    gear[i * 2] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.0115f;
                    gear[i * 2 + 1] = new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)) * 0.0155f;
                }
                b.Extrude(gear, s * GearZ - Sheet * 0.5f, s * GearZ + Sheet * 0.5f);
                b.Disc(0f, 0f, 0.0075f, s * (ArmZ + 0.0025f), 0.003f, 6);
            }
            return spool = b.ToMesh("RatchetSpool");
        }
    }

    /// <summary>Webbing wound on the axle, radius 1 (scale X and Y to the radius wanted).</summary>
    public static Mesh Webbing
    {
        get
        {
            if (webbing != null) return webbing;
            var b = new Builder();
            b.Cylinder(0f, 0f, 1f, Belt * 0.5f, 20, 2f);
            return webbing = b.ToMesh("RatchetWebbing");
        }
    }

    /// <summary>Belt from the cargo side running into the spool (scale Y to shorten it).</summary>
    public static Mesh Feed
    {
        get
        {
            if (feed != null) return feed;
            var b = new Builder();
            var strip = new[]
            {
                P(FeedLength, -0.0140f), P(FeedLength, -0.0125f), P(0.004f, 0.0075f), P(0.001f, 0.0055f)
            };
            b.Extrude(strip, -Belt * 0.5f, Belt * 0.5f, Belt);
            return feed = b.ToMesh("RatchetFeed");
        }
    }

    /// <summary>The short end of the belt, sewn round the bolt of the frame.</summary>
    public static Mesh Loop
    {
        get
        {
            if (loop != null) return loop;
            var b = new Builder();
            b.Cylinder(0.0075f, -0.047f, 0.0042f, Belt * 0.5f, 12, 0.75f);
            var end = new[]
            {
                P(-0.074f, -0.0140f), P(-0.074f, -0.0125f), P(-0.048f, -0.0033f), P(-0.046f, -0.0115f)
            };
            b.Extrude(end, -Belt * 0.5f, Belt * 0.5f, Belt);
            return loop = b.ToMesh("RatchetLoop");
        }
    }

    /// <summary>Handle: two arms joined by a plate, with the spring-loaded pawl bar between them.</summary>
    public static Mesh Handle
    {
        get
        {
            if (handle != null) return handle;
            var b = new Builder();
            var arm = new[]
            {
                P(-0.009f, -0.005f), P(-0.009f, 0.005f), P(-0.004f, 0.009f), P(0.010f, 0.009f), P(0.035f, 0.007f),
                P(0.098f, 0.007f), P(0.098f, -0.003f), P(0.035f, -0.005f), P(0.008f, -0.008f), P(-0.004f, -0.008f)
            };
            foreach (float z in new[] { -ArmZ, ArmZ }) b.Extrude(arm, z - Sheet * 0.5f, z + Sheet * 0.5f);
            b.Box(new Vector3(-0.006f, 0.066f, 0f), new Vector3(0.002f, 0.044f, ArmZ * 2f));   // joining plate
            b.Box(new Vector3(-0.004f, 0.025f, 0f), new Vector3(0.003f, 0.012f, ArmZ * 2f + 0.006f));   // pawl bar
            b.Cylinder(-0.002f, 0.037f, 0.002f, ArmZ, 8);
            return handle = b.ToMesh("RatchetHandle");
        }
    }

    public static Mesh Grip
    {
        get
        {
            if (grip != null) return grip;
            var b = new Builder();
            b.Cylinder(-0.002f, 0.100f, 0.0078f, ArmZ + 0.003f, 16);
            return grip = b.ToMesh("RatchetGrip");
        }
    }

    /// <summary>Flat hook at a belt end. Origin: the lashing ring.</summary>
    public static Mesh Hook
    {
        get
        {
            if (hook != null) return hook;
            var b = new Builder();
            const float o = -0.0025f;   // just in front of the belt
            b.Prism(new[]
            {
                new Vector2(0.020f, 0.0195f), new Vector2(0.013f, 0.0195f), new Vector2(0.000f, 0.008f), new Vector2(-0.006f, 0.008f)
            }, o, 0.0025f);
            b.Cylinder(o, 0.017f, 0.0028f, 0.0205f, 10);                                            // bar the belt is sewn round
            b.Box(new Vector3(0.003f, -0.005f, 0f), new Vector3(0.013f, 0.0025f, 0.016f));           // claw, under the ring
            b.Box(new Vector3(0.0095f, -0.0015f, 0f), new Vector3(0.0025f, 0.008f, 0.016f));
            return hook = b.ToMesh("StrapHook");
        }
    }

    // Profile point: distance along the belt, height out of the belt
    static Vector2 P(float along, float outward) => new Vector2(-outward, along);

    // ---------- Mesh building ----------

    class Builder
    {
        readonly List<Vector3> v = new List<Vector3>();
        readonly List<Vector3> n = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> t = new List<int>();

        void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 ua, Vector2 ub, Vector2 uc)
        {
            // Wind the triangle so it faces the way its normals point
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), na + nb + nc) < 0f)
            {
                (b, c) = (c, b); (nb, nc) = (nc, nb); (ub, uc) = (uc, ub);
            }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            n.Add(na); n.Add(nb); n.Add(nc);
            uv.Add(ua); uv.Add(ub); uv.Add(uc);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nab, Vector3 ncd, float v0, float v1)
        {
            Tri(a, b, c, nab, nab, ncd, new Vector2(0f, v0), new Vector2(1f, v0), new Vector2(1f, v1));
            Tri(a, c, d, nab, ncd, ncd, new Vector2(0f, v0), new Vector2(1f, v1), new Vector2(0f, v1));
        }

        /// <summary>XY outline (star-shaped round its centre) pulled along Z. uvWidth: length of one texture tile.</summary>
        public void Extrude(Vector2[] outline, float z0, float z1, float uvWidth = 1f)
        {
            Vector2 mid = Vector2.zero;
            foreach (var p in outline) mid += p;
            mid /= outline.Length;
            float area = 0f;
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 p = outline[i], q = outline[(i + 1) % outline.Length];
                area += p.x * q.y - q.x * p.y;
            }
            float acc = 0f;
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 p = outline[i], q = outline[(i + 1) % outline.Length];
                Vector2 d = (q - p).normalized * Mathf.Sign(area);
                Vector3 side = new Vector3(d.y, -d.x, 0f);
                float next = acc + Vector2.Distance(p, q) / uvWidth;
                Quad(At(p, z0), At(p, z1), At(q, z1), At(q, z0), side, side, acc, next);
                acc = next;
                Tri(At(mid, z0), At(p, z0), At(q, z0), Vector3.back, Vector3.back, Vector3.back, Vector2.zero, Vector2.zero, Vector2.zero);
                Tri(At(mid, z1), At(p, z1), At(q, z1), Vector3.forward, Vector3.forward, Vector3.forward, Vector2.zero, Vector2.zero, Vector2.zero);
            }
        }

        static Vector3 At(Vector2 p, float z) => new Vector3(p.x, p.y, z);

        /// <summary>Round bar along Z, centred on z = 0.</summary>
        public void Cylinder(float x, float y, float r, float halfZ, int seg, float uvTiles = 1f)
        {
            Vector3 c = new Vector3(x, y, 0f), z = Vector3.forward * halfZ;
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0f), d1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0f);
                Quad(c + d0 * r - z, c + d0 * r + z, c + d1 * r + z, c + d1 * r - z, d0, d1,
                     uvTiles * i / seg, uvTiles * (i + 1) / seg);
                foreach (float s in new[] { -1f, 1f })
                    Tri(c + z * s, c + d0 * r + z * s, c + d1 * r + z * s, Vector3.forward * s, Vector3.forward * s, Vector3.forward * s,
                        Vector2.zero, Vector2.zero, Vector2.zero);
            }
        }

        /// <summary>Flat disc or nut (6 sides) centred on z.</summary>
        public void Disc(float x, float y, float r, float z, float thick, int seg)
        {
            var o = new Vector2[seg];
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                o[i] = new Vector2(x + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r);
            }
            Extrude(o, z - thick * 0.5f, z + thick * 0.5f);
        }

        public void Box(Vector3 c, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            Extrude(new[]
            {
                new Vector2(c.x - h.x, c.y - h.y), new Vector2(c.x + h.x, c.y - h.y),
                new Vector2(c.x + h.x, c.y + h.y), new Vector2(c.x - h.x, c.y + h.y)
            }, c.z - h.z, c.z + h.z);
        }

        /// <summary>Flat plate facing X, symmetric in Z. rows: (height Y, half width Z) from top to bottom.</summary>
        public void Prism(Vector2[] rows, float x, float thick)
        {
            float x0 = x - thick * 0.5f, x1 = x + thick * 0.5f;
            for (int i = 0; i < rows.Length - 1; i++)
            {
                Vector2 a = rows[i], b = rows[i + 1];
                Quad(new Vector3(x0, a.x, -a.y), new Vector3(x0, a.x, a.y), new Vector3(x0, b.x, b.y), new Vector3(x0, b.x, -b.y), Vector3.left, Vector3.left, 0f, 0f);
                Quad(new Vector3(x1, a.x, -a.y), new Vector3(x1, a.x, a.y), new Vector3(x1, b.x, b.y), new Vector3(x1, b.x, -b.y), Vector3.right, Vector3.right, 0f, 0f);
                foreach (float s in new[] { -1f, 1f })
                {
                    Vector3 nrm = new Vector3(0f, b.y - a.y, s * (a.x - b.x)).normalized;
                    Quad(new Vector3(x0, a.x, s * a.y), new Vector3(x1, a.x, s * a.y), new Vector3(x1, b.x, s * b.y), new Vector3(x0, b.x, s * b.y), nrm, nrm, 0f, 0f);
                }
            }
            Vector2 top = rows[0], low = rows[rows.Length - 1];
            Quad(new Vector3(x0, top.x, -top.y), new Vector3(x0, top.x, top.y), new Vector3(x1, top.x, top.y), new Vector3(x1, top.x, -top.y), Vector3.up, Vector3.up, 0f, 0f);
            Quad(new Vector3(x0, low.x, -low.y), new Vector3(x0, low.x, low.y), new Vector3(x1, low.x, low.y), new Vector3(x1, low.x, -low.y), Vector3.down, Vector3.down, 0f, 0f);
        }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }
    }
}
