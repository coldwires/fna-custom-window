using Microsoft.Xna.Framework;

namespace FnaWindow;

/// <summary>
/// A box drawn as a card on the page: a dark border and a hard shadow offset down and to the right,
/// with no blur. Under the pointer the card lifts a pixel and its shadow grows to match. Pressed, it
/// moves down into its shadow, which disappears. Made of rectangles only, so it stays sharp at any
/// scale beside pixel art.
/// </summary>
public static class Card
{
    public enum State { Normal, Hot, Down }

    /// <summary>Draws a card over the place <paramref name="box"/> and returns its face, the
    /// rectangle inside the border where the content goes. The face moves with the state, so draw
    /// the content there and it moves with the card.</summary>
    /// <param name="fill">The face's colour.</param>
    /// <param name="edge">The border's and the shadow's colour, usually near black.</param>
    /// <param name="border">The border's width.</param>
    /// <param name="shadow">How far the shadow falls down and right at rest. 0 for none.</param>
    public static Rectangle Draw(Win31Renderer r, Rectangle box, Color fill, Color edge, State state = State.Normal, int border = 2, int shadow = 3)
    {
        var at = box;
        int fall = shadow;
        if (shadow > 0 && state == State.Hot) { at.Offset(-1, -1); fall = shadow + 1; }
        else if (state == State.Down) { at.Offset(shadow, shadow); fall = 0; }
        if (fall > 0) r.Fill(new Rectangle(at.X + fall, at.Y + fall, at.Width, at.Height), edge);
        r.Fill(at, edge);
        var face = new Rectangle(at.X + border, at.Y + border, at.Width - 2 * border, at.Height - 2 * border);
        r.Fill(face, fill);
        return face;
    }

    /// <summary>The room a card takes beyond its box, right and below, for its shadow when lifted.</summary>
    public static int Spill(int shadow = 3) => shadow + 1;
}
