using System;
using TMPro;
using UnityEngine;

/// <summary>
/// Dark info panel that floats above an item and turns toward the player. Used by the boxes, straps,
/// anti-slip mats and edge protectors. The owner says when it is visible, where it floats and what it
/// says; the text is refreshed four times a second while it is visible.
/// </summary>
public class ItemTooltip : MonoBehaviour
{
    Func<bool> visible;
    Func<Vector3> anchor;
    Func<string> content;
    const float PanelWidth = 0.38f, TextWidth = 0.36f, MinHeight = 0.14f;
    const float Size = 0.7f;   // whole panel; small enough not to hide the load

    GameObject panel;
    Transform backing;
    TextMeshPro text;
    float nextRefresh;

    public static ItemTooltip Add(GameObject owner, Func<bool> visible, Func<Vector3> anchor, Func<string> content)
    {
        var tip = owner.AddComponent<ItemTooltip>();
        tip.visible = visible;
        tip.anchor = anchor;
        tip.content = content;
        return tip;
    }

    /// <summary>Title, grey line of facts and a coloured last line (either may be null).</summary>
    public static string Format(string title, string facts, string status, string statusColor = "#FDE68A")
    {
        string s = $"<b>{title}</b>";
        if (!string.IsNullOrEmpty(facts)) s += $"\n<color=#CBD5E1>{facts}</color>";
        if (!string.IsNullOrEmpty(status)) s += $"\n<color={statusColor}>{status}</color>";
        return s;
    }

    /// <summary>Last line(s) for an item waiting on the table: how to pick it up, plus a tip outside Test mode.</summary>
    public static string TakeLine(string tipKey) =>
        Texts.Get("item.take") + (SessionState.ShowHints ? "\n" + Texts.Get(tipKey) : "");

    /// <summary>Shows a change right away instead of at the next refresh.</summary>
    public void Refresh()
    {
        if (text == null || !panel.activeSelf) return;
        text.text = content();
        // Longer texts make the panel taller; it grows upward so it never covers the item
        float h = Mathf.Max(MinHeight, text.GetPreferredValues(text.text, TextWidth, 0f).y + 0.03f);
        backing.localScale = new Vector3(PanelWidth, h, 1f);
        backing.localPosition = new Vector3(0f, (h - MinHeight) * 0.5f, 0.002f);
        text.rectTransform.sizeDelta = new Vector2(TextWidth, h);
        text.transform.localPosition = new Vector3(0f, (h - MinHeight) * 0.5f, 0f);
        nextRefresh = Time.time + 0.25f;
    }

    void LateUpdate()
    {
        bool show = visible != null && visible();
        if (show && panel == null) Build();
        if (panel == null) return;
        if (panel.activeSelf != show)
        {
            panel.SetActive(show);
            nextRefresh = 0f;
        }
        if (!show) return;

        panel.transform.position = anchor();
        FaceCamera(panel.transform);
        if (Time.time >= nextRefresh) Refresh();
    }

    public static void FaceCamera(Transform t)
    {
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 dir = t.position - cam.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.001f) t.rotation = Quaternion.LookRotation(dir);
    }

    void OnDisable() { if (panel != null) panel.SetActive(false); }
    void OnDestroy() { if (panel != null) Destroy(panel); }

    void Build()
    {
        panel = new GameObject(name + "_Tooltip");
        panel.transform.localScale = Vector3.one * Size;
        backing = Backing(panel.transform, new Vector2(PanelWidth, MinHeight));

        var textGo = new GameObject("Text");
        textGo.transform.SetParent(panel.transform, false);
        text = textGo.AddComponent<TextMeshPro>();
        text.fontSize = 0.24f;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
    }

    static Material backingMat;

    /// <summary>Dark plate just behind a floating text, so it reads well in front of anything.</summary>
    public static Transform Backing(Transform parent, Vector2 size)
    {
        if (backingMat == null)
            backingMat = new Material(RuntimeMaterials.UnlitColorShader) { color = new Color(0.08f, 0.09f, 0.12f) };
        var bg = RuntimeMaterials.Primitive(PrimitiveType.Quad);
        bg.name = "Bg";
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(parent, false);
        bg.transform.localPosition = new Vector3(0f, 0f, 0.002f);
        bg.transform.localScale = new Vector3(size.x, size.y, 1f);
        bg.GetComponent<Renderer>().sharedMaterial = backingMat;
        return bg.transform;
    }
}
