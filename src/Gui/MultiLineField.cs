using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace FnaWindow;

/// <summary>
/// A text box over several lines, the multi-line partner to <see cref="TextField"/>: text wraps
/// at the box's width and the box grows a line at a time up to <see cref="MaxLines"/>, then
/// scrolls. Shift+Enter starts a new line. Enter itself is left to the caller (a chat box sends
/// on it, a form moves on). Caret, selection, word motion, the clipboard and the mouse work as in
/// <see cref="TextField"/>, plus Up and Down between lines. Not a widget: the caller owns it, sets
/// <see cref="Bounds"/> and <see cref="Font"/>, and pumps <see cref="Update"/> and <see cref="Draw"/>.
/// </summary>
public sealed class MultiLineField
{
    public Rectangle Bounds;
    public bool Focused;
    public int MaxLength = 20000;
    public int MaxLines = 6;
    public BitmapFont Font = null!;

    private string _text = "";
    private int _caret, _anchor;
    private int _top;                     // first visual line shown
    private bool _dragging, _caretOn = true;
    private double _blinkMs;
    private int _goalX = -1;              // Up and Down keep to this x across short lines

    // Visual lines: [Start, End) of _text shown on each, laid out for _laidW with _laidText.
    private readonly List<(int Start, int End)> _lines = new();
    private int _laidW = -1;
    private string? _laidText;
    private BitmapFont? _laidFont;

    public string Text
    {
        get => _text;
        set { _text = value ?? ""; _caret = _anchor = _text.Length; _top = 0; Blink(); }
    }

    public bool HasSelection => _caret != _anchor;
    public int Caret => _caret;
    private int SelLo => Math.Min(_caret, _anchor);
    private int SelHi => Math.Max(_caret, _anchor);

    /// <summary>How many lines the text takes at this width, capped at <see cref="MaxLines"/>.</summary>
    public int LinesFor(int width) { Layout(width); return Math.Clamp(_lines.Count, 1, MaxLines); }

    public void InsertAtCaret(string s) { Insert(s); }

    /// <summary>The caret is on the first (or last) line the text wraps to, so Up (or Down) has no
    /// line left to move to inside the box.</summary>
    public bool CaretOnFirstLine { get { Relayout(); return _lines.Count == 0 || LineOf(_caret) == 0; } }
    public bool CaretOnLastLine { get { Relayout(); return _lines.Count == 0 || LineOf(_caret) == _lines.Count - 1; } }

    private void Relayout() { if (_laidW > 0) Layout(_laidW); }

    // ---- wrapping -----------------------------------------------------------------------------------

    private void Layout(int width)
    {
        if (width == _laidW && ReferenceEquals(_text, _laidText) && Font == _laidFont) return;
        _laidW = width; _laidText = _text; _laidFont = Font;
        _lines.Clear();
        int p = 0;
        while (true)
        {
            int nl = _text.IndexOf('\n', p);
            int pe = nl < 0 ? _text.Length : nl;
            // Greedy: as many words as fit, a word wider than the box broken by character. The
            // spaces after the last word stay on the line, so the next line starts on a word.
            int s = p;
            do
            {
                int e = s, lastBreak = -1;
                while (e < pe)
                {
                    if (Font.MeasureWidth(_text.Substring(s, e - s + 1).TrimEnd(' ')) > width && e > s) break;
                    if (_text[e] == ' ') lastBreak = e + 1;
                    e++;
                }
                if (e < pe)
                {
                    if (lastBreak > s) e = lastBreak;
                    while (e < pe && _text[e] == ' ') e++;
                }
                _lines.Add((s, e));
                s = e;
            } while (s < pe);
            if (nl < 0) break;
            p = nl + 1;
            if (p == _text.Length) { _lines.Add((p, p)); break; }
        }
        if (_lines.Count == 0) _lines.Add((0, 0));
    }

    /// <summary>The visual line the index sits on. An index at a wrap belongs to the line after it.</summary>
    private int LineOf(int i)
    {
        for (int k = _lines.Count - 1; k >= 0; k--) if (_lines[k].Start <= i) return k;
        return 0;
    }

    private int XIn(int line, int i) => Font.MeasureWidth(_text.Substring(_lines[line].Start, Math.Clamp(i, _lines[line].Start, _lines[line].End) - _lines[line].Start));

    private int IndexAtX(int line, int x)
    {
        var (s, e) = _lines[line];
        // A wrapped line's caret cannot sit after its last space: that index is the next line's start.
        int last = line + 1 < _lines.Count && _lines[line + 1].Start == e && e > s ? e - 1 : e;
        for (int i = s; i < last; i++)
        {
            int a = Font.MeasureWidth(_text.Substring(s, i - s)), b = Font.MeasureWidth(_text.Substring(s, i - s + 1));
            if (x < (a + b) / 2) return i;
        }
        return last;
    }

    private Rectangle TextArea => new(Bounds.X + 8, Bounds.Y + 6, Math.Max(1, Bounds.Width - 16), Math.Max(1, Bounds.Height - 12));

    private int IndexAt(Point p)
    {
        var a = TextArea;
        Layout(a.Width);
        int line = Math.Clamp(_top + (p.Y - a.Y) / Math.Max(1, Font.LineHeight), 0, _lines.Count - 1);
        return IndexAtX(line, p.X - a.X);
    }

    // ---- input ----------------------------------------------------------------------------------------

    /// <summary>Pump it. With <paramref name="arrowsTaken"/> Up and Down are left alone (a list open
    /// over the box has them). Returns true when anything visible changed.</summary>
    public bool Update(InputState input, GameTime t, bool arrowsTaken = false)
    {
        bool dirty = false;
        if ((_blinkMs += t.ElapsedGameTime.TotalMilliseconds) >= Theme.CaretBlinkMs) { _blinkMs = 0; _caretOn = !_caretOn; dirty = true; }
        var area = TextArea;
        Layout(area.Width);

        if (input.LeftPressed && Bounds.Contains(input.Mouse))
        {
            Focused = true;
            int at = IndexAt(input.Mouse);
            if (input.DoubleClicked) SelectWordAt(at);
            else { _caret = at; if (!input.Shift) _anchor = at; _dragging = true; }
            _goalX = -1; Blink(); dirty = true;
        }
        else if (_dragging && input.LeftDown)
        {
            int at = IndexAt(input.Mouse);
            if (at != _caret) { _caret = at; Blink(); dirty = true; }
        }
        if (input.LeftReleased) _dragging = false;
        if (input.WheelDelta != 0 && Bounds.Contains(input.Mouse) && _lines.Count > MaxLines)
        {
            _top = Math.Clamp(_top - input.WheelDelta, 0, _lines.Count - MaxLines);
            return true;
        }
        if (!Focused) return dirty;

        int before = _text.Length + _caret * 31 + _anchor * 17;
        if (input.Ctrl)
        {
            if (input.Pressed(Keys.A)) { _anchor = 0; _caret = _text.Length; }
            else if (input.Pressed(Keys.C)) { if (HasSelection) Clipboard.TrySet(_text[SelLo..SelHi]); }
            else if (input.Pressed(Keys.X)) { if (HasSelection) { Clipboard.TrySet(_text[SelLo..SelHi]); DeleteSelection(); } }
            else if (input.Pressed(Keys.V)) { if (Clipboard.TryGet(out var paste)) Insert(paste.Replace("\r\n", "\n").Replace('\r', '\n')); }
        }
        else
            foreach (char c in input.TypedChars)
                if (!char.IsControl(c)) Insert(c.ToString());

        if (input.Shift && input.Pressed(Keys.Enter)) Insert("\n");
        if (input.Pressed(Keys.Back))
        {
            if (HasSelection) DeleteSelection();
            else if (_caret > 0)
            {
                int from = input.Ctrl ? WordLeft(_caret) : _caret - 1;
                _text = _text.Remove(from, _caret - from); _caret = _anchor = from;
            }
        }
        else if (input.Pressed(Keys.Delete))
        {
            if (HasSelection) DeleteSelection();
            else if (_caret < _text.Length)
            {
                int to = input.Ctrl ? WordRight(_caret) : _caret + 1;
                _text = _text.Remove(_caret, to - _caret);
            }
        }

        Layout(area.Width);
        bool vertical = false;
        if (input.Pressed(Keys.Left)) MoveTo(input.Ctrl ? WordLeft(_caret) : HasSelection && !input.Shift ? SelLo : _caret - 1, input.Shift);
        else if (input.Pressed(Keys.Right)) MoveTo(input.Ctrl ? WordRight(_caret) : HasSelection && !input.Shift ? SelHi : _caret + 1, input.Shift);
        else if (input.Pressed(Keys.Home)) MoveTo(input.Ctrl ? 0 : _lines[LineOf(_caret)].Start, input.Shift);
        else if (input.Pressed(Keys.End))
        {
            int line = LineOf(_caret);
            MoveTo(input.Ctrl ? _text.Length : IndexAtX(line, int.MaxValue), input.Shift);
        }
        else if (!arrowsTaken && (input.Pressed(Keys.Up) || input.Pressed(Keys.Down)))
        {
            int line = LineOf(_caret), to = line + (input.Pressed(Keys.Up) ? -1 : 1);
            if (_goalX < 0) _goalX = XIn(line, _caret);
            int at = to < 0 ? 0 : to >= _lines.Count ? _text.Length : IndexAtX(to, _goalX);
            int keep = _goalX;
            MoveTo(at, input.Shift);
            _goalX = keep;
            vertical = true;
        }
        if (!vertical && (input.Pressed(Keys.Left) || input.Pressed(Keys.Right) || input.Pressed(Keys.Home) || input.Pressed(Keys.End))) _goalX = -1;

        if (_text.Length + _caret * 31 + _anchor * 17 != before) { Blink(); dirty = true; }
        KeepCaretInView();
        return dirty;
    }

    private void KeepCaretInView()
    {
        Layout(TextArea.Width);
        int line = LineOf(_caret);
        if (line < _top) _top = line;
        if (line >= _top + MaxLines) _top = line - MaxLines + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, _lines.Count - MaxLines));
    }

    // ---- drawing ------------------------------------------------------------------------------------

    public void Draw(Win31Renderer r, Color ink, Color select, Color caret)
    {
        var a = TextArea;
        Layout(a.Width);
        KeepCaretInView();
        int lh = Font.LineHeight;
        int shown = Math.Min(MaxLines, _lines.Count);
        int caretLine = LineOf(_caret);
        for (int k = 0; k < shown; k++)
        {
            int li = _top + k;
            if (li >= _lines.Count) break;
            var (s, e) = _lines[li];
            int y = a.Y + k * lh;
            if (HasSelection && SelHi > s && SelLo <= e)
            {
                int x0 = XIn(li, Math.Max(SelLo, s)), x1 = XIn(li, Math.Min(SelHi, e));
                // A selection that runs on past this line's end shows a sliver for the break.
                if (SelHi > e) x1 += Font.MeasureWidth(" ");
                if (x1 > x0) r.Fill(new Rectangle(a.X + x0, y, x1 - x0, lh), select);
            }
            Font.Draw(r.Sb, _text.Substring(s, e - s), a.X, y, ink);
            if (Focused && _caretOn && li == caretLine)
                r.Fill(new Rectangle(a.X + XIn(li, _caret), y, 2, lh), caret);
        }
        if (_lines.Count > MaxLines)
        {
            // A thin bar on the right: where the shown lines sit in the whole message.
            int trackH = Bounds.Height - 8;
            int barH = Math.Max(8, trackH * MaxLines / _lines.Count);
            int barY = Bounds.Y + 4 + (trackH - barH) * _top / Math.Max(1, _lines.Count - MaxLines);
            r.Fill(new Rectangle(Bounds.Right - 5, barY, 3, barH), ink * 0.4f);
        }
    }

    // ---- edits ----------------------------------------------------------------------------------------

    private void Insert(string s)
    {
        if (HasSelection) DeleteSelection();
        int room = MaxLength - _text.Length;
        if (room <= 0) return;
        if (s.Length > room) s = s[..room];
        _text = _text.Insert(_caret, s);
        _caret = _anchor = _caret + s.Length;
    }

    private void DeleteSelection()
    {
        int lo = SelLo;
        _text = _text.Remove(lo, SelHi - lo);
        _caret = _anchor = lo;
    }

    private void MoveTo(int i, bool extend)
    {
        _caret = Math.Clamp(i, 0, _text.Length);
        if (!extend) _anchor = _caret;
        Blink();
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private int WordLeft(int i)
    {
        while (i > 0 && !IsWordChar(_text[i - 1])) i--;
        while (i > 0 && IsWordChar(_text[i - 1])) i--;
        return i;
    }

    private int WordRight(int i)
    {
        while (i < _text.Length && IsWordChar(_text[i])) i++;
        while (i < _text.Length && !IsWordChar(_text[i])) i++;
        return i;
    }

    private void SelectWordAt(int i)
    {
        if (_text.Length == 0) return;
        int at = Math.Clamp(i, 0, _text.Length - 1);
        if (!IsWordChar(_text[at])) { _anchor = at; _caret = at + 1; return; }
        int lo = at, hi = at;
        while (lo > 0 && IsWordChar(_text[lo - 1])) lo--;
        while (hi < _text.Length && IsWordChar(_text[hi])) hi++;
        _anchor = lo; _caret = hi;
    }

    private void Blink() { _blinkMs = 0; _caretOn = true; }
}
