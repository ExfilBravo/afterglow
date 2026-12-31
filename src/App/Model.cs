using System.Windows;
using System.Windows.Media;

namespace Afterglow;

/// <summary>
/// The user's case as a 3D model, seen from its front corner as in their photo. x runs from the back (0) to the
/// front, y from the top (0) to the bottom (1), z from the glass side (0) to the far side. The case is 1 high.
/// </summary>
sealed class Model
{
    public const double Long = 0.92, Deep = 0.46;
    const double Yaw = 43 * Math.PI / 180, Pitch = 13 * Math.PI / 180, Distance = 3.4;
    static readonly double Cy = Math.Cos(Yaw), Sy = Math.Sin(Yaw), Cp = Math.Cos(Pitch), Sp = Math.Sin(Pitch);

    /// <summary>The point the front face comes to, halfway up.</summary>
    public static readonly (double X, double Y, double Z) Nose = (1.0, 0.5, 0.385), NoseFar = (0.98, 0.5, Deep);

    readonly double _size;
    readonly Vector _move;
    public Rect Bounds { get; }

    static Point Raw(double x, double y, double z)
    {
        (x, y, z) = (x - Long / 2, y - 0.5, z - Deep / 2);
        double toward = x * Sy - z * Cy, near = toward * Cp - y * Sp, k = Distance / (Distance - near);
        return new((x * Cy + z * Sy) * k, (y * Cp + toward * Sp) * k);
    }

    static readonly Rect Flat = Around([.. from x in new[] { 0, Long } from y in new[] { 0.0, 1 } from z in new[] { 0, Deep } select Raw(x, y, z)]);
    static readonly Rect Pointed = Rect.Union(Flat, Around([Raw(Nose.X, Nose.Y, Nose.Z), Raw(NoseFar.X, NoseFar.Y, NoseFar.Z)]));
    static Rect Around(Point[] p) { var r = new Rect(p[0], p[0]); foreach (var q in p) r.Union(q); return r; }

    /// <summary>Width divided by height, as drawn.</summary>
    public static double Aspect(bool angled) => angled ? Pointed.Width / Pointed.Height : Flat.Width / Flat.Height;

    /// <param name="angled">Whether the front comes to a point.</param>
    public Model(Point topLeft, double height, bool angled)
    {
        var Shape = angled ? Pointed : Flat;
        _size = height / Shape.Height;
        _move = topLeft - new Point(Shape.X * _size, Shape.Y * _size);
        Bounds = new(topLeft, new Size(Shape.Width * _size, height));
    }

    public double Size => _size;
    public Point At(double x, double y, double z) { var p = Raw(x, y, z); return new Point(p.X * _size, p.Y * _size) + _move; }

    /// <summary>Maps a flat drawing onto a surface at this point. Lengths in it are the case's own, times Size.</summary>
    Matrix Lay(double x, double y, double z, Vector3 right, Vector3 down)
    {
        const double e = 0.05;
        Vector Along(Vector3 v) => (At(x + v.X * e, y + v.Y * e, z + v.Z * e) - At(x - v.X * e, y - v.Y * e, z - v.Z * e)) / (2 * e * _size);
        Vector a = Along(right), b = Along(down);
        var c = At(x, y, z);
        return new(a.X, a.Y, b.X, b.Y, c.X, c.Y);
    }
    readonly record struct Vector3(double X, double Y, double Z);

    /// <summary>Upright, facing the front of the case.</summary>
    public Matrix FacingFront(double x, double y, double z) => Lay(x, y, z, new(0, 0, 1), new(0, 1, 0));
    /// <summary>Upright, facing the glass.</summary>
    public Matrix FacingGlass(double x, double y, double z) => Lay(x, y, z, new(1, 0, 0), new(0, 1, 0));

    public static Geometry Outline(params Point[] at)
    {
        var g = new StreamGeometry();
        using (var x = g.Open()) { x.BeginFigure(at[0], true, true); x.PolyLineTo(at[1..], true, true); }
        g.Freeze();
        return g;
    }

    public void Face(DrawingContext d, Brush? fill, Pen? line, params (double X, double Y, double Z)[] at) =>
        d.DrawGeometry(fill, line, Outline([.. at.Select(p => At(p.X, p.Y, p.Z))]));

    /// <summary>A solid block: its top, its glass side and its front, which are the three sides in view.</summary>
    public void Block(DrawingContext d, Brush top, Brush side, Brush front, Pen? line, double x0, double x1, double y0, double y1, double z0, double z1)
    {
        Face(d, top, line, (x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1));
        Face(d, side, line, (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0));
        Face(d, front, line, (x1, y0, z0), (x1, y0, z1), (x1, y1, z1), (x1, y1, z0));
    }
}
