using AiWidget.Animation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AiWidget.Views;

// Scenes played with a neighbour (MainWindow.Antics.cs starts them on both at once): a loud snore answered by
// a pillow, and a game of catch. A thrown thing crosses from one tile into the other: each mascot draws its own
// part of the flight, split where the tiles meet, so neither tile covers it.
public partial class Mascot
{
    private const double PillowThrow = 1.0;
    private const double PillowHit = 1.5;
    private const double SnoreLength = 3.4;

    private const int Passes = 4;
    private const double FirstPass = 0.6;
    private const double PassEvery = 1.0;
    private const double PassFlight = 0.6;
    private const double BallLength = FirstPass + Passes * PassEvery + 0.4;

    /// <summary>Where the paws are when raised: the left one (wave arm) and the right one (tool arm).</summary>
    private static readonly Point LeftHand = new(6, 14);
    private static readonly Point RightHand = new(33, 17.5);
    private static readonly Point Head = new(20, 11);

    private void Pet_Snore(Vector toThrower)
    {
        if (CanAct) StartOverlay(() => SnoreLoud(toThrower), SnoreLength);
    }

    private void Pet_ThrowPillow(Vector toSnorer)
    {
        if (CanAct) StartOverlay(() => ThrowPillowAt(toSnorer), SnoreLength);
    }

    private void Pet_PlayBall(Vector toPartner, bool first)
    {
        if (CanAct) StartOverlay(() => PlayCatch(toPartner, first), BallLength);
    }

    /// <summary>Snoring loudly (a nose bubble, a big Z) until a pillow lands on its head: "!", then a grumble.</summary>
    private void SnoreLoud(Vector toThrower)
    {
        var side = Side(toThrower);
        EyesClosed.IsVisible = true;
        _state.Run(EyesClosed, Alpha, Step(SnoreLength, PillowHit, 1, 0));
        _state.Run(EyesOpen, Alpha, Step(SnoreLength, PillowHit, 0, 1));

        SnoreBubble.IsVisible = true;
        _state.Run(SnoreBubbleScale, ScaleX, Anim.Loop(0.35, 1.3, 0.4, fps: 20, ease: Ease.SineInOut));
        _state.Run(SnoreBubbleScale, ScaleY, Anim.Loop(0.35, 1.3, 0.4, fps: 20, ease: Ease.SineInOut));
        _state.Run(SnoreBubble, Alpha, Step(SnoreLength, PillowHit, 1, 0));
        BigZ.IsVisible = true;
        _state.Run(BigZPop, ScaleX, Anim.Loop(0.6, 1.25, 0.4, fps: 20, ease: Ease.SineInOut));
        _state.Run(BigZPop, ScaleY, Anim.Loop(0.6, 1.25, 0.4, fps: 20, ease: Ease.SineInOut));
        _state.Run(BigZ, Alpha, Step(SnoreLength, PillowHit, 1, 0));
        _state.Run(RigScale, ScaleY, Anim.Keys(SnoreLength, (0, 1), (0.4, 1.07), (0.8, 1), (1.2, 1.07),
            (PillowHit, 1), (PillowHit + 0.1, 0.9), (PillowHit + 0.3, 1), (SnoreLength, 1)).Copy(fps: 24));

        // Hit: knocked away from the thrower, startled, then grumpy.
        _state.Run(RigTilt, Angle, Anim.Keys(SnoreLength, (0, 0), (PillowHit, 0), (PillowHit + 0.1, -10 * side),
            (PillowHit + 0.5, 0), (SnoreLength, 0)).Copy(fps: 30));
        Exclaim.IsVisible = true;
        var pop = Anim.Keys(SnoreLength, (0, 0), (PillowHit, 0), (PillowHit + 0.15, 1.2), (PillowHit + 0.3, 1),
            (2.4, 1), (2.6, 0), (SnoreLength, 0)).Copy(fps: 30);
        _state.Run(ExclaimPop, ScaleX, pop);
        _state.Run(ExclaimPop, ScaleY, pop);
        Grumble.IsVisible = true;
        _state.Run(Grumble, Alpha, Anim.Keys(SnoreLength, (0, 0), (2.3, 0), (2.45, 1), (3.2, 1), (SnoreLength, 0)).Copy(fps: 20));

        // The pillow: in from the thrower's side, off the head, down to the floor.
        var from = Offset(toThrower, side < 0 ? RightHand : LeftHand);
        var track = new Track(8, 5);
        track.Fly(PillowThrow, PillowHit, from, Head, arc: 6, Split(from, Head, toThrower), 1);
        track.Fly(PillowHit, PillowHit + 0.6, Head, new Point(20 - side * 9, 36), arc: 3, 0, 1);
        track.Run(_state, Pillow, PillowMove, SnoreLength);
        SpinPillow(-side);
    }

    /// <summary>Woken by the neighbour's snoring: winds up and throws a pillow at it, then smiles, satisfied.</summary>
    private void ThrowPillowAt(Vector toSnorer)
    {
        var side = Side(toSnorer);
        EyesShift.X = side * 1.1;
        Blink();
        Wobbly.IsVisible = true;
        Smile.IsVisible = true;
        _state.Run(Wobbly, Alpha, Step(SnoreLength, PillowHit + 0.1, 1, 0));
        _state.Run(Smile, Alpha, Step(SnoreLength, PillowHit + 0.1, 0, 1));
        RaiseArm(side, Anim.Keys(SnoreLength, (0, 0), (0.6, 0), (0.9, -45 * side), (PillowThrow + 0.1, 30 * side),
            (PillowThrow + 0.4, 10 * side), (SnoreLength, 10 * side)).Copy(fps: 30));

        var hand = side > 0 ? RightHand : LeftHand;
        var target = Offset(toSnorer, Head);
        var track = new Track(8, 5);
        track.Hold(0.6, PillowThrow, hand);
        track.Fly(PillowThrow, PillowHit, hand, target, arc: 6, 0, Split(hand, target, toSnorer));
        track.Run(_state, Pillow, PillowMove, SnoreLength);
        SpinPillow(side);
    }

    private void SpinPillow(int direction) =>
        _state.Run(PillowSpin, Angle, Anim.Keys(SnoreLength, (0, 0), (PillowThrow, 0), (PillowHit, 360 * direction),
            (PillowHit + 0.6, 470 * direction), (SnoreLength, 470 * direction)).Copy(fps: 30));

    /// <summary>A game of catch: the ball goes back and forth over the gap between the tiles.</summary>
    private void PlayCatch(Vector toPartner, bool first)
    {
        var side = Side(toPartner);
        Smile.IsVisible = true;
        Cheeks.IsVisible = true;
        EyesShift.X = side * 1.1;
        Blink();

        var myHand = side > 0 ? RightHand : LeftHand;
        var theirHand = Offset(toPartner, side > 0 ? LeftHand : RightHand);
        var track = new Track(4.6, 4.6);
        var arm = new List<(double, double)> { (0, 0) };
        var hops = new List<(double, double)> { (0, 0) };
        if (first) track.Hold(0, FirstPass, myHand);

        for (var i = 0; i < Passes; i++)
        {
            var t = FirstPass + i * PassEvery;
            if (i % 2 == 0 == first)
            {
                // My throw: wind up, release, back to rest.
                track.Fly(t, t + PassFlight, myHand, theirHand, arc: 8, 0, Split(myHand, theirHand, toPartner));
                arm.AddRange([(t - 0.2, 0), (t - 0.05, -30 * side), (t + 0.1, 22 * side), (t + 0.4, 0)]);
            }
            else
            {
                // Their throw: catch it with a hop and hold it until my turn (or the end).
                track.Fly(t, t + PassFlight, theirHand, myHand, arc: 8, Split(theirHand, myHand, toPartner), 1);
                var caught = t + PassFlight;
                track.Hold(caught, i == Passes - 1 ? BallLength - 0.2 : t + PassEvery, myHand);
                hops.AddRange([(caught, 0), (caught + 0.12, -2.5), (caught + 0.3, 0)]);
            }
        }
        arm.Add((BallLength, 0));
        hops.Add((BallLength, 0));

        RaiseArm(side, Anim.Keys(BallLength, arm.ToArray()).Copy(fps: 30));
        _state.Run(RigMove, Y, Anim.Keys(BallLength, hops.ToArray()).Copy(fps: 30));
        track.Run(_state, Ball, BallMove, BallLength);
    }

    /// <summary>Raises the paw on that side (+1 right, -1 left), its angle driven by <paramref name="swing"/>.</summary>
    private void RaiseArm(int side, Anim swing)
    {
        if (side > 0)
        {
            PawR.IsVisible = false;
            ToolArm.IsVisible = true;
            _state.Run(ToolSwing, Angle, swing);
        }
        else
        {
            PawL.IsVisible = false;
            WaveArm.IsVisible = true;
            _state.Run(WaveSpin, Angle, swing);
        }
    }

    private static int Side(Vector toOther) => toOther.X < 0 ? -1 : 1;

    /// <summary>A point of the neighbour at <paramref name="offset"/>, in this mascot's coordinates.</summary>
    private static Point Offset(Vector offset, Point p) => new(offset.X + p.X, offset.Y + p.Y);

    /// <summary>Holds <paramref name="before"/> until <paramref name="at"/>, then <paramref name="after"/>.</summary>
    private static Anim Step(double total, double at, double before, double after) =>
        Anim.Keys(total, (0, before), (at, before), (at + 0.01, after), (total, after)).Copy(fps: 20);

    /// <summary>
    /// How far along a flight (0-1) it leaves this tile for the neighbour's at <paramref name="toOther"/>:
    /// where it crosses the line halfway between the two tiles' centres.
    /// </summary>
    private static double Split(Point from, Point to, Vector toOther)
    {
        var length = Math.Sqrt(toOther.X * toOther.X + toOther.Y * toOther.Y);
        if (length < 1) return 0.5;
        var dir = toOther / length;
        var half = new Point(20, 20) + toOther / 2 - from;
        var span = to - from;
        var along = span.X * dir.X + span.Y * dir.Y;
        return Math.Abs(along) < 0.01 ? 0.5 : Math.Clamp((half.X * dir.X + half.Y * dir.Y) / along, 0.05, 0.95);
    }

    /// <summary>Key frames for a thrown prop: where its centre is over time, and when it shows.</summary>
    private sealed class Track(double width, double height)
    {
        private readonly List<(double T, Point P)> _points = new();
        private readonly List<(double From, double To)> _shown = new();

        public void Hold(double t0, double t1, Point at)
        {
            if (t1 <= t0) return;
            _points.Add((t0, at));
            _points.Add((t1, at));
            _shown.Add((t0, t1));
        }

        /// <summary>The part <paramref name="u0"/>-<paramref name="u1"/> of a flight over [t0, t1], arcing above the straight line.</summary>
        public void Fly(double t0, double t1, Point from, Point to, double arc, double u0, double u1)
        {
            const int steps = 6;
            for (var k = 0; k <= steps; k++)
            {
                var u = u0 + (u1 - u0) * k / steps;
                var p = from + (to - from) * u + new Vector(0, -4 * arc * u * (1 - u));
                _points.Add((t0 + (t1 - t0) * u, p));
            }
            _shown.Add((t0 + (t1 - t0) * u0, t0 + (t1 - t0) * u1));
        }

        public void Run(AnimSet set, Control prop, TranslateTransform move, double total)
        {
            if (_points.Count == 0) return;
            var points = _points.OrderBy(p => p.T).ToList();
            var xs = new List<(double, double)> { (0, points[0].P.X - width / 2) };
            var ys = new List<(double, double)> { (0, points[0].P.Y - height / 2) };
            foreach (var (t, p) in points)
            {
                xs.Add((t, p.X - width / 2));
                ys.Add((t, p.Y - height / 2));
            }
            xs.Add((total, xs[^1].Item2));
            ys.Add((total, ys[^1].Item2));

            var alpha = new List<(double, double)> { (0, 0) };
            foreach (var (from, to) in _shown.OrderBy(s => s.From))
                alpha.AddRange([(from, 0), (from, 1), (to, 1), (to, 0)]);
            alpha.Add((total, 0));

            prop.IsVisible = true;
            set.Run(move, X, Anim.Keys(total, xs.ToArray()).Copy(fps: 30));
            set.Run(move, Y, Anim.Keys(total, ys.ToArray()).Copy(fps: 30));
            set.Run(prop, Alpha, Anim.Keys(total, alpha.ToArray()).Copy(fps: 30));
        }
    }
}
