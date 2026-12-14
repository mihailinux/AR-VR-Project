using UnityEngine;

/// <summary>
/// Shaders and the default material for everything the scripts build at runtime.
///
/// Why this exists: in the editor, Shader.Find("...") finds any shader and a primitive gets a working
/// default material. In a headset build neither is true: shaders nothing refers to are left out
/// (Shader.Find returns null, and making a material from it throws), and primitives get a built-in
/// material that the render pipeline draws pink. The materials in Resources/RuntimeMaterials
/// keep the shaders in the build, and this class hands them out.
/// </summary>
public static class RuntimeMaterials
{
    static Material defaultLit, unlitColor, unlitTexture, seeThrough;

    /// <summary>Plain white lit material, shared. Colour it through a MaterialPropertyBlock.</summary>
    public static Material DefaultLit => defaultLit != null ? defaultLit : defaultLit = Load("DefaultLit");

    public static Shader LitShader => DefaultLit.shader;
    public static Shader UnlitColorShader => (unlitColor != null ? unlitColor : unlitColor = Load("UnlitColor")).shader;
    public static Shader UnlitTextureShader => (unlitTexture != null ? unlitTexture : unlitTexture = Load("UnlitTexture")).shader;

    /// <summary>See-through, not affected by light. Shared: copy it before changing the colour.</summary>
    public static Material SeeThrough => seeThrough != null ? seeThrough : seeThrough = Load("SeeThrough");

    /// <summary>Like GameObject.CreatePrimitive, but with a material that also works in a build.</summary>
    public static GameObject Primitive(PrimitiveType type)
    {
        var go = GameObject.CreatePrimitive(type);
        var r = go.GetComponent<Renderer>();
        if (r != null) r.sharedMaterial = DefaultLit;
        return go;
    }

    static Material Load(string name)
    {
        var m = Resources.Load<Material>("RuntimeMaterials/" + name);
        if (m == null) Debug.LogError($"[RuntimeMaterials] Missing Resources/RuntimeMaterials/{name}.mat");
        return m;
    }
}
