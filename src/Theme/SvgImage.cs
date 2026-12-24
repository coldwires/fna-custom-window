using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Microsoft.Xna.Framework;

namespace FnaWindow;

/// <summary>
/// A vector image read from SVG and drawn to alpha masks at any size: icons. Covers what icon sets
/// use, not all of SVG. Elements <c>path</c> (every command, arcs included), <c>circle</c>,
/// <c>rect</c> (with <c>rx</c>) and <c>g</c>; attributes <c>viewBox</c>, <c>fill</c>,
/// <c>stroke</c> and <c>stroke-width</c>, inherited from the parent. Colours are not kept, with
/// one exception: a paint of <c>@accent</c> marks that part as the accent, and any other paint but
/// <c>none</c> is the body. The caller tints the masks, the body in one colour and the accent in
/// another (<see cref="Mask(int, int, Part)"/>). Strokes always have round ends and joins. Fills
/// use the nonzero rule.
/// </summary>
public sealed class SvgImage
{
    /// <summary>Which shapes a mask covers: all of them, the body, or the accent part.</summary>
    public enum Part { All, Body, Accent }

    private sealed class Shape
    {
        public readonly List<(List<Vector2> Points, bool Closed)> Paths = new();
        public bool Fill, Stroke;
        public bool FillAccent, StrokeAccent;
        public float Width = 1;
    }

    /// <summary>True when some part is painted <c>@accent</c>.</summary>
    public bool HasAccent { get; private set; }

    private readonly List<Shape> _shapes = new();
    private float _vx, _vy, _vw = 24, _vh = 24;

    /// <summary>Reads an SVG document. Throws on text that is not XML.</summary>
    public static SvgImage Parse(string xml)
    {
        var img = new SvgImage();
        var root = XDocument.Parse(xml).Root ?? throw new FormatException("empty svg");
        if (Attr(root, "viewBox") is { } vb)
        {
            var n = Numbers(vb);
            if (n.Count == 4) (img._vx, img._vy, img._vw, img._vh) = (n[0], n[1], n[2], n[3]);
        }
        else if (Num(root, "width") is float w && Num(root, "height") is float h) (img._vw, img._vh) = (w, h);
        img.Walk(root, fill: "black", stroke: "none", width: 1);
        return img;
    }

    private void Walk(XElement e, string fill, string stroke, float width)
    {
        if (Attr(e, "fill") is { } f) fill = f;
        if (Attr(e, "stroke") is { } s) stroke = s;
        if (Num(e, "stroke-width") is float sw) width = sw;
        var shape = new Shape
        {
            Fill = fill != "none", Stroke = stroke != "none", Width = width,
            FillAccent = fill == "@accent", StrokeAccent = stroke == "@accent",
        };
        switch (e.Name.LocalName)
        {
            case "path":
                if (Attr(e, "d") is { } d) PathData(d, shape.Paths);
                break;
            case "circle":
                Ellipse(shape.Paths, Num(e, "cx") ?? 0, Num(e, "cy") ?? 0, Num(e, "r") ?? 0, Num(e, "r") ?? 0);
                break;
            case "rect":
                RoundRect(shape.Paths, Num(e, "x") ?? 0, Num(e, "y") ?? 0, Num(e, "width") ?? 0, Num(e, "height") ?? 0, Num(e, "rx") ?? Num(e, "ry") ?? 0);
                break;
        }
        if (shape.Paths.Count > 0 && (shape.Fill || shape.Stroke))
        {
            _shapes.Add(shape);
            HasAccent |= (shape.Fill && shape.FillAccent) || (shape.Stroke && shape.StrokeAccent);
        }
        foreach (var child in e.Elements()) Walk(child, fill, stroke, width);
    }

    /// <summary>The image drawn at <paramref name="w"/> x <paramref name="h"/> pixels: coverage 0..1
    /// for each pixel, row by row, of the shapes <paramref name="part"/> names.</summary>
    public float[] Coverage(int w, int h, Part part = Part.All)
    {
        var cov = new float[w * h];
        float sx = w / _vw, sy = h / _vh;
        foreach (var shape in _shapes)
        {
            var polys = new List<(Vector2[] P, bool Closed)>();
            foreach (var (pts, closed) in shape.Paths)
            {
                var a = new Vector2[pts.Count];
                for (int i = 0; i < a.Length; i++) a[i] = new Vector2((pts[i].X - _vx) * sx, (pts[i].Y - _vy) * sy);
                polys.Add((a, closed));
            }
            if (shape.Fill && Takes(part, shape.FillAccent)) FillCoverage(polys, cov, w, h);
            if (shape.Stroke && Takes(part, shape.StrokeAccent)) StrokeCoverage(polys, shape.Width * (sx + sy) / 2, cov, w, h);
        }
        return cov;
    }

    private static bool Takes(Part part, bool accent) =>
        part == Part.All || (part == Part.Accent) == accent;

    /// <summary>White at each pixel's coverage, premultiplied, ready for a texture a sprite batch
    /// tints with its colour.</summary>
    public Color[] Mask(int w, int h, Part part = Part.All)
    {
        var cov = Coverage(w, h, part);
        var px = new Color[cov.Length];
        for (int i = 0; i < cov.Length; i++)
        {
            byte a = (byte)Math.Round(Math.Clamp(cov[i], 0, 1) * 255);
            px[i] = new Color(a, a, a, a);
        }
        return px;
    }

    // ---- rasterising -----------------------------------------------------------------------

    /// <summary>Nonzero fill, 4x4 samples a pixel. Every path is closed for filling, as SVG does.</summary>
    private static void FillCoverage(List<(Vector2[] P, bool Closed)> polys, float[] cov, int w, int h)
    {
        const int S = 4;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int inside = 0;
                for (int sy = 0; sy < S; sy++)
                    for (int sx = 0; sx < S; sx++)
                    {
                        float px = x + (sx + 0.5f) / S, py = y + (sy + 0.5f) / S;
                        int wind = 0;
                        foreach (var (p, _) in polys)
                            for (int i = 0; i < p.Length; i++)
                            {
                                var a = p[i]; var b = p[(i + 1) % p.Length];
                                if (a.Y <= py) { if (b.Y > py && Cross(a, b, px, py) > 0) wind++; }
                                else if (b.Y <= py && Cross(a, b, px, py) < 0) wind--;
                            }
                        if (wind != 0) inside++;
                    }
                if (inside > 0) Union(cov, y * w + x, inside / (float)(S * S));
            }
    }

    private static float Cross(Vector2 a, Vector2 b, float px, float py) => (b.X - a.X) * (py - a.Y) - (px - a.X) * (b.Y - a.Y);

    /// <summary>A stroke of the given width: each pixel covered by how far its centre is from the
    /// nearest segment, half a pixel of falloff each side. Round ends and joins come from that.</summary>
    private static void StrokeCoverage(List<(Vector2[] P, bool Closed)> polys, float width, float[] cov, int w, int h)
    {
        float half = width / 2;
        foreach (var (p, closed) in polys)
        {
            int n = closed ? p.Length : p.Length - 1;
            if (p.Length == 1) n = 1;
            for (int i = 0; i < n; i++)
            {
                var a = p[i]; var b = p.Length == 1 ? p[0] : p[(i + 1) % p.Length];
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, b.X) - half - 1));
                int x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, b.X) + half + 1));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, b.Y) - half - 1));
                int y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, b.Y) + half + 1));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float d = Distance(new Vector2(x + 0.5f, y + 0.5f), a, b);
                        float c = Math.Clamp(half + 0.5f - d, 0, 1);
                        if (c > 0) Union(cov, y * w + x, c);
                    }
            }
        }
    }

    private static void Union(float[] cov, int i, float c) => cov[i] = Math.Max(cov[i], c);

    private static float Distance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len = ab.LengthSquared();
        float t = len == 0 ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / len, 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    // ---- shapes ----------------------------------------------------------------------------

    private const int CurveSteps = 16;

    private static void Ellipse(List<(List<Vector2>, bool)> paths, float cx, float cy, float rx, float ry)
    {
        if (rx <= 0 || ry <= 0) return;
        var pts = new List<Vector2>();
        const int N = 48;
        for (int i = 0; i < N; i++)
        {
            float a = MathF.Tau * i / N;
            pts.Add(new Vector2(cx + rx * MathF.Cos(a), cy + ry * MathF.Sin(a)));
        }
        paths.Add((pts, true));
    }

    private static void RoundRect(List<(List<Vector2>, bool)> paths, float x, float y, float w, float h, float r)
    {
        if (w <= 0 || h <= 0) return;
        r = Math.Min(r, Math.Min(w, h) / 2);
        var pts = new List<Vector2>();
        if (r <= 0)
        {
            pts.AddRange(new[] { new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h) });
        }
        else
        {
            void Corner(float cx, float cy, float start)
            {
                for (int i = 0; i <= 6; i++)
                {
                    float a = start + MathF.PI / 2 * i / 6;
                    pts.Add(new Vector2(cx + r * MathF.Cos(a), cy + r * MathF.Sin(a)));
                }
            }
            Corner(x + w - r, y + r, -MathF.PI / 2);
            Corner(x + w - r, y + h - r, 0);
            Corner(x + r, y + h - r, MathF.PI / 2);
            Corner(x + r, y + r, MathF.PI);
        }
        paths.Add((pts, true));
    }

    // ---- path data -------------------------------------------------------------------------

    private static void PathData(string d, List<(List<Vector2>, bool)> paths)
    {
        var t = new Tokens(d);
        List<Vector2>? cur = null;
        Vector2 pos = Vector2.Zero, start = Vector2.Zero, lastCtrl = Vector2.Zero;
        char cmd = ' ', prev = ' ';

        void Begin(Vector2 p)
        {
            if (cur is { Count: > 0 }) paths.Add((cur, false));
            cur = new List<Vector2> { p };
            start = p;
        }
        void To(Vector2 p) { cur ??= new List<Vector2> { pos }; cur.Add(p); }

        while (t.More)
        {
            if (t.Command() is char c) cmd = c;
            else if (cmd == ' ') break;
            bool rel = char.IsLower(cmd);
            Vector2 o = rel ? pos : Vector2.Zero;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    pos = o + t.Point();
                    Begin(pos);
                    cmd = rel ? 'l' : 'L';   // further pairs are lines
                    break;
                case 'L': pos = o + t.Point(); To(pos); break;
                case 'H': pos = new Vector2((rel ? pos.X : 0) + t.Number(), pos.Y); To(pos); break;
                case 'V': pos = new Vector2(pos.X, (rel ? pos.Y : 0) + t.Number()); To(pos); break;
                case 'C':
                {
                    var c1 = o + t.Point(); var c2 = o + t.Point(); var p = o + t.Point();
                    Cubic(pos, c1, c2, p, To); lastCtrl = c2; pos = p; break;
                }
                case 'S':
                {
                    var c1 = "CcSs".IndexOf(prev) >= 0 ? 2 * pos - lastCtrl : pos;
                    var c2 = o + t.Point(); var p = o + t.Point();
                    Cubic(pos, c1, c2, p, To); lastCtrl = c2; pos = p; break;
                }
                case 'Q':
                {
                    var c1 = o + t.Point(); var p = o + t.Point();
                    Quad(pos, c1, p, To); lastCtrl = c1; pos = p; break;
                }
                case 'T':
                {
                    var c1 = "QqTt".IndexOf(prev) >= 0 ? 2 * pos - lastCtrl : pos;
                    var p = o + t.Point();
                    Quad(pos, c1, p, To); lastCtrl = c1; pos = p; break;
                }
                case 'A':
                {
                    float rx = t.Number(), ry = t.Number(), rot = t.Number();
                    bool large = t.Flag(), sweep = t.Flag();
                    var p = o + t.Point();
                    Arc(pos, rx, ry, rot, large, sweep, p, To);
                    pos = p; break;
                }
                case 'Z':
                    if (cur is { Count: > 0 }) paths.Add((cur, true));
                    cur = null;
                    pos = start;
                    cmd = ' ';   // numbers after a Z are not valid: stop at them rather than loop
                    break;
                default: return;
            }
            prev = cmd;
        }
        if (cur is { Count: > 0 }) paths.Add((cur, false));
    }

    private static void Cubic(Vector2 p0, Vector2 c1, Vector2 c2, Vector2 p3, Action<Vector2> to)
    {
        for (int i = 1; i <= CurveSteps; i++)
        {
            float t = i / (float)CurveSteps, u = 1 - t;
            to(u * u * u * p0 + 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t * p3);
        }
    }

    private static void Quad(Vector2 p0, Vector2 c, Vector2 p2, Action<Vector2> to)
    {
        for (int i = 1; i <= CurveSteps; i++)
        {
            float t = i / (float)CurveSteps, u = 1 - t;
            to(u * u * p0 + 2 * u * t * c + t * t * p2);
        }
    }

    /// <summary>An elliptical arc from the endpoint form SVG writes to points, by the conversion in
    /// the SVG specification's implementation notes (F.6.5).</summary>
    private static void Arc(Vector2 p0, float rx, float ry, float rotDeg, bool large, bool sweep, Vector2 p1, Action<Vector2> to)
    {
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        if (rx == 0 || ry == 0 || p0 == p1) { to(p1); return; }
        float phi = rotDeg * MathF.PI / 180, cos = MathF.Cos(phi), sin = MathF.Sin(phi);
        float dx = (p0.X - p1.X) / 2, dy = (p0.Y - p1.Y) / 2;
        float x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
        float lambda = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
        if (lambda > 1) { float s = MathF.Sqrt(lambda); rx *= s; ry *= s; }
        float num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
        float den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
        float coef = MathF.Sqrt(Math.Max(0, num / den)) * (large == sweep ? -1 : 1);
        float cx1 = coef * rx * y1 / ry, cy1 = -coef * ry * x1 / rx;
        float cx = cos * cx1 - sin * cy1 + (p0.X + p1.X) / 2, cy = sin * cx1 + cos * cy1 + (p0.Y + p1.Y) / 2;
        float Angle(float ux, float uy, float vx, float vy) =>
            MathF.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
        float t1 = Angle(1, 0, (x1 - cx1) / rx, (y1 - cy1) / ry);
        float dt = Angle((x1 - cx1) / rx, (y1 - cy1) / ry, (-x1 - cx1) / rx, (-y1 - cy1) / ry);
        if (!sweep && dt > 0) dt -= MathF.Tau;
        else if (sweep && dt < 0) dt += MathF.Tau;
        int steps = Math.Max(4, (int)MathF.Ceiling(Math.Abs(dt) / (MathF.PI / 16)));
        for (int i = 1; i <= steps; i++)
        {
            float a = t1 + dt * i / steps;
            float ex = rx * MathF.Cos(a), ey = ry * MathF.Sin(a);
            to(i == steps ? p1 : new Vector2(cos * ex - sin * ey + cx, sin * ex + cos * ey + cy));
        }
    }

    // ---- reading ---------------------------------------------------------------------------

    private static string? Attr(XElement e, string name)
    {
        if (e.Attribute(name)?.Value is { } v) return v.Trim();
        // style="stroke-width:2;fill:none" is read too: some editors write attributes that way.
        if (e.Attribute("style")?.Value is { } style)
            foreach (var part in style.Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && part[..colon].Trim() == name) return part[(colon + 1)..].Trim();
            }
        return null;
    }

    private static float? Num(XElement e, string name)
    {
        if (Attr(e, name) is not { } v) return null;
        v = v.Replace("px", "");
        return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : null;
    }

    private static List<float> Numbers(string s)
    {
        var t = new Tokens(s);
        var list = new List<float>();
        while (t.More) list.Add(t.Number());
        return list;
    }

    /// <summary>Path data and number lists: commands, and numbers that may run together ("1.5.5",
    /// "-1-2", "1e-3"). Arc flags are single digits that may touch the next number ("01").</summary>
    private sealed class Tokens
    {
        private readonly string _s;
        private int _i;
        public Tokens(string s) => _s = s;

        private void Skip() { while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == ',')) _i++; }
        public bool More { get { Skip(); return _i < _s.Length; } }

        public char? Command()
        {
            Skip();
            if (_i < _s.Length && char.IsLetter(_s[_i]) && _s[_i] != 'e' && _s[_i] != 'E') return _s[_i++];
            return null;
        }

        public float Number()
        {
            Skip();
            int start = _i;
            if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+')) _i++;
            bool dot = false;
            while (_i < _s.Length)
            {
                char c = _s[_i];
                if (char.IsDigit(c)) _i++;
                else if (c == '.' && !dot) { dot = true; _i++; }
                else if ((c == 'e' || c == 'E') && _i > start)
                {
                    _i++;
                    if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+')) _i++;
                }
                else break;
            }
            if (_i == start) { _i++; return 0; }   // not a number: step past it rather than loop
            return float.Parse(_s.AsSpan(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        public bool Flag()
        {
            Skip();
            return _i < _s.Length && _s[_i++] == '1';
        }

        public Vector2 Point() { float x = Number(); return new Vector2(x, Number()); }
    }
}
