using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FnaWindow;

/// <summary>
/// Named one-colour icons from SVG files, drawn at the size asked for and tinted with any colour.
/// The engine's set is <c>Content/icons/*.svg</c> (24x24, a 2px round stroke): window buttons, pane
/// chevrons, states, files and the rest an app commonly needs, so every app on the engine shares
/// one look. An app adds its own or replaces one of the engine's by putting a folder first in
/// <see cref="Folders"/>. Each name and size is drawn once, then kept.
/// </summary>
public static class Icons
{
    /// <summary>Where icons are looked for, first match wins. The engine's own folder is last.</summary>
    public static readonly List<string> Folders = new() { Path.Combine(AppContext.BaseDirectory, "Content", "icons") };

    private static readonly Dictionary<string, SvgImage?> Images = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string, int), Texture2D?> Textures = new();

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

    /// <summary>The icon as a <paramref name="size"/> pixel square texture of white, premultiplied,
    /// for a sprite batch to tint. Null when there is no such icon.</summary>
    public static Texture2D? Texture(GraphicsDevice gd, string name, int size)
    {
        size = Math.Max(1, size);
        if (Textures.TryGetValue((name, size), out var tex)) return tex;
        tex = null;
        if (Image(name) is { } img)
        {
            tex = new Texture2D(gd, size, size);
            tex.SetData(img.Mask(size, size));
        }
        Textures[(name, size)] = tex;
        return tex;
    }

    /// <summary>Draws the icon in <paramref name="color"/>, a square as large as fits
    /// <paramref name="box"/>, centred in it. Nothing when there is no such icon.</summary>
    public static void Draw(Win31Renderer r, string name, Rectangle box, Color color)
    {
        int size = Math.Min(box.Width, box.Height);
        if (size <= 0 || Texture(r.Sb.GraphicsDevice, name, size) is not { } tex) return;
        r.Sb.Draw(tex, new Rectangle(box.X + (box.Width - size) / 2, box.Y + (box.Height - size) / 2, size, size), color);
    }

    /// <summary>Draws the icon <paramref name="size"/> pixels square with its top left at (x, y).</summary>
    public static void Draw(Win31Renderer r, string name, int x, int y, int size, Color color) =>
        Draw(r, name, new Rectangle(x, y, size, size), color);

    /// <summary>Drops every drawn size, so a changed file or folder list is read again.</summary>
    public static void Forget()
    {
        foreach (var t in Textures.Values) t?.Dispose();
        Textures.Clear();
        Images.Clear();
    }
}
