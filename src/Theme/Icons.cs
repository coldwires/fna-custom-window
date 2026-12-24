using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FnaWindow;

/// <summary>
/// Named icons from SVG files, drawn at the size asked for and tinted. The engine's set is
/// <c>Content/icons/*.svg</c> (24x24, round strokes): window buttons, pane chevrons, states, files
/// and the rest an app commonly needs, so every app on the engine shares one look. Most draw their
/// body in light lines and the part that says what they do in an accent colour (painted
/// <c>@text</c> and <c>@accent</c> in the file): give both colours to
/// <see cref="Draw(Win31Renderer, string, Rectangle, Color, Color)"/>. The few with no accent part
/// (window buttons, chevrons, hand, moon) are one colour. The one-colour <c>Draw</c> draws any icon
/// whole in its colour. An app adds its own or replaces one of the engine's by putting a folder
/// first in <see cref="Folders"/>. Each name, size and part is drawn once, then kept.
/// </summary>
public static class Icons
{
    /// <summary>Where icons are looked for, first match wins. The engine's own folder is last.</summary>
    public static readonly List<string> Folders = new() { Path.Combine(AppContext.BaseDirectory, "Content", "icons") };

    private static readonly Dictionary<string, SvgImage?> Images = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string, int, SvgImage.Part), Texture2D?> Textures = new();

    /// <summary>The icon's file, or null when no folder has it.</summary>
    public static string? FileOf(string name)
    {
        foreach (var dir in Folders)
        {
            string f = Path.Combine(dir, name + ".svg");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    /// <summary>The icon read from its file, or null when there is none or it does not parse. A bad
    /// file is reported once on the console and then drawn as nothing.</summary>
    public static SvgImage? Image(string name)
    {
        if (Images.TryGetValue(name, out var img)) return img;
        try { img = FileOf(name) is { } f ? SvgImage.Parse(File.ReadAllText(f)) : null; }
        catch (Exception e) { Console.Error.WriteLine($"icon {name}: {e.Message}"); img = null; }
        Images[name] = img;
        return img;
    }

    public static bool Has(string name) => Image(name) != null;

    /// <summary>True when the icon has an accent part to draw in a colour of its own.</summary>
    public static bool HasAccent(string name) => Image(name)?.HasAccent == true;

    /// <summary>The icon as a <paramref name="size"/> pixel square texture of white, premultiplied,
    /// for a sprite batch to tint: the whole icon, or only its body or its accent part. Null when
    /// there is no such icon, or it has no shapes in that part.</summary>
    public static Texture2D? Texture(GraphicsDevice gd, string name, int size, SvgImage.Part part = SvgImage.Part.All)
    {
        size = Math.Max(1, size);
        if (Textures.TryGetValue((name, size, part), out var tex)) return tex;
        tex = null;
        if (Image(name) is { } img && (part != SvgImage.Part.Accent || img.HasAccent))
        {
            tex = new Texture2D(gd, size, size);
            tex.SetData(img.Mask(size, size, part));
        }
        Textures[(name, size, part)] = tex;
        return tex;
    }

    /// <summary>Draws the icon whole in <paramref name="color"/>, a square as large as fits
    /// <paramref name="box"/>, centred in it. Nothing when there is no such icon.</summary>
    public static void Draw(Win31Renderer r, string name, Rectangle box, Color color) =>
        DrawPart(r, name, box, color, SvgImage.Part.All);

    /// <summary>Draws the icon's body in <paramref name="body"/> and its accent part over it in
    /// <paramref name="accent"/>, as large as fits <paramref name="box"/>, centred in it. An icon
    /// with no accent part is drawn whole in <paramref name="body"/>.</summary>
    public static void Draw(Win31Renderer r, string name, Rectangle box, Color body, Color accent)
    {
        if (!HasAccent(name)) { DrawPart(r, name, box, body, SvgImage.Part.All); return; }
        DrawPart(r, name, box, body, SvgImage.Part.Body);
        DrawPart(r, name, box, accent, SvgImage.Part.Accent);
    }

    private static void DrawPart(Win31Renderer r, string name, Rectangle box, Color color, SvgImage.Part part)
    {
        int size = Math.Min(box.Width, box.Height);
        if (size <= 0 || Texture(r.Sb.GraphicsDevice, name, size, part) is not { } tex) return;
        r.Sb.Draw(tex, new Rectangle(box.X + (box.Width - size) / 2, box.Y + (box.Height - size) / 2, size, size), color);
    }

    /// <summary>Draws the icon <paramref name="size"/> pixels square with its top left at (x, y).</summary>
    public static void Draw(Win31Renderer r, string name, int x, int y, int size, Color color) =>
        Draw(r, name, new Rectangle(x, y, size, size), color);

    /// <summary>Draws the icon in two colours, <paramref name="size"/> pixels square with its top
    /// left at (x, y).</summary>
    public static void Draw(Win31Renderer r, string name, int x, int y, int size, Color body, Color accent) =>
        Draw(r, name, new Rectangle(x, y, size, size), body, accent);

    /// <summary>Drops every drawn size, so a changed file or folder list is read again.</summary>
    public static void Forget()
    {
        foreach (var t in Textures.Values) t?.Dispose();
        Textures.Clear();
        Images.Clear();
    }
}
