using System.Globalization;

namespace CustomizePlusPlus.Core.Data;

/// <summary> Which side of the character a bone sits on, for <see cref="RotationDisplay"/>. </summary>
internal enum BodySide
{
    Left,
    Right,
    Centre,
}

/// <summary>
/// How the editor shows a bone's rotation: as turns about the body's axes (Nod, Turn, Tilt) rather than the bone's own, so the same
/// motion has the same column and sign on every bone and on both twins. Only uses System.Numerics so it can be tested without the game.
/// </summary>
/// <remarks>
/// The template stores euler degrees: Rotation.X turns about the bone's local Y axis, Rotation.Y about local X and Rotation.Z about
/// local Z. The game applies the turn after the bone's model rotation R, so a turn about local axis i is a turn about R·e_i in model
/// space (+X the character's left, +Y up, +Z forward). Each body axis takes the local axis closest to it, and each column is that
/// axis's stored component times +-1, so the mapping is exact both ways and the stored values don't change.
/// Column 0 (Nod) turns about the left-right axis, + tips the front up. Column 1 (Turn) about the up-down axis, + swings the front
/// outward. Column 2 (Tilt) about the front-back axis, + leans the top outward. Outward is toward the character's left for centre bones.
/// </remarks>
internal sealed class RotationDisplay
{
    /// <summary> Smallest |cos| between a body axis and its bone axis for the columns to count as exact. </summary>
    private const float AngledThreshold = 0.9f;

    //the stored component (0 = Rotation.X, 1 = Rotation.Y, 2 = Rotation.Z) that turns about local axis X, Y, Z
    private static readonly int[] ComponentOfLocalAxis = [1, 0, 2];

    //body axis (X, Y, Z) -> local axis, in a fixed order so near ties always pick the same one
    private static readonly int[][] Permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];

    /// <summary>
    /// How much better a later permutation must fit to win. Bones at 45° (upper arms) fit two permutations equally well, and float
    /// noise must not pick differently for a bone and its twin.
    /// </summary>
    private const float TieMargin = 1e-3f;

    private static readonly string[] BodyNames = ["Nod", "Turn", "Tilt"];
    private static readonly string[] LocalNames = ["Around X", "Around Y", "Around Z"];

    /// <summary> Without a reference pose: the bone's own axes X, Y, Z (Rotation.Y, Rotation.X, Rotation.Z), signs unchanged. </summary>
    public static readonly RotationDisplay Fallback = new([1, 0, 2], [1, 1, 1], false, false, BodySide.Centre);

    private readonly int[] _components;
    private readonly float[] _signs;

    /// <summary> True when the columns are Nod, Turn and Tilt; false for <see cref="Fallback"/>. </summary>
    public bool IsBodyRelative { get; }

    /// <summary> True when a column's bone axis is more than about 25° off its body axis, so its name is only approximate. </summary>
    public bool IsAngled { get; }

    public BodySide Side { get; }

    private RotationDisplay(int[] components, float[] signs, bool isBodyRelative, bool isAngled, BodySide side)
    {
        _components = components;
        _signs = signs;
        IsBodyRelative = isBodyRelative;
        IsAngled = isAngled;
        Side = side;
    }

    /// <summary> How far apart (metres) a bone and its twin must sit across the body for their positions to tell the sides apart. </summary>
    private const float SideSeparation = 0.001f;

    /// <summary>
    /// Left or right for a bone with a twin: the one further toward +X is the left one. Twins on the centre line (face parameter
    /// bones at X 0) or both off to one side (iv_koumon) go by the name's _l / _r ending, so a pair always gets opposite sides and shows
    /// the same numbers. Centre without a twin.
    /// </summary>
    public static BodySide SideOf(string boneName, Vector3 referencePosition, Vector3? twinReferencePosition)
    {
        if (twinReferencePosition is not { } twin)
            return BodySide.Centre;

        var across = referencePosition.X - twin.X;
        if (MathF.Abs(across) > SideSeparation)
            return across > 0 ? BodySide.Left : BodySide.Right;

        return boneName.EndsWith("_l", StringComparison.Ordinal) ? BodySide.Left
            : boneName.EndsWith("_r", StringComparison.Ordinal) ? BodySide.Right
            : BodySide.Centre;
    }

    /// <summary> The display for a bone with model space reference rotation <paramref name="referenceRotation"/>. </summary>
    public static RotationDisplay FromReference(Quaternion referenceRotation, BodySide side)
    {
        var rotation = Quaternion.Normalize(referenceRotation);
        Vector3[] axes =
        [
            Vector3.Transform(Vector3.UnitX, rotation),
            Vector3.Transform(Vector3.UnitY, rotation),
            Vector3.Transform(Vector3.UnitZ, rotation),
        ];
        //a zero scaled reference bone has no rotation
        if (!axes.All(x => float.IsFinite(x.X) && float.IsFinite(x.Y) && float.IsFinite(x.Z)))
            return Fallback;

        var best = Permutations[0];
        var bestScore = -1f;
        foreach (var permutation in Permutations)
        {
            var score = 0f;
            for (var body = 0; body < 3; body++)
                score += MathF.Abs(Component(axes[permutation[body]], body));

            if (score > bestScore + TieMargin)
            {
                best = permutation;
                bestScore = score;
            }
        }

        var components = new int[3];
        var axisSigns = new float[3];
        var smallest = 1f;
        for (var body = 0; body < 3; body++)
        {
            var dot = Component(axes[best[body]], body);
            components[body] = ComponentOfLocalAxis[best[body]];
            axisSigns[body] = dot < 0 ? -1 : 1;
            smallest = MathF.Min(smallest, MathF.Abs(dot));
        }

        //a turn about +X tips the front down, one about +Y swings it toward +X (left), one about +Z leans the top toward -X (right)
        var outward = side == BodySide.Right ? -1 : 1;
        float[] signs = [-axisSigns[0], axisSigns[1] * outward, -axisSigns[2] * outward];
        return new RotationDisplay(components, signs, true, smallest < AngledThreshold, side);
    }

    /// <summary> The stored component (0 = Rotation.X, 1 = Rotation.Y, 2 = Rotation.Z) column <paramref name="column"/> shows. </summary>
    public int StoredComponent(int column)
        => _components[column];

    /// <summary> Column <paramref name="column"/>'s value for a stored value of its component. </summary>
    public float Shown(int column, float storedValue)
        => WithoutNegativeZero(_signs[column] * storedValue);

    /// <summary> The three columns' values for the stored rotation <paramref name="stored"/>. </summary>
    public Vector3 ToDisplay(Vector3 stored)
        => new(Shown(0, Component(stored, _components[0])), Shown(1, Component(stored, _components[1])), Shown(2, Component(stored, _components[2])));

    /// <summary> The stored rotation for the column values <paramref name="shown"/>; the inverse of <see cref="ToDisplay"/>. </summary>
    public Vector3 ToStored(Vector3 shown)
    {
        Span<float> stored = stackalloc float[3];
        for (var column = 0; column < 3; column++)
            stored[_components[column]] = WithoutNegativeZero(_signs[column] * Component(shown, column));

        return new Vector3(stored);
    }

    public string ColumnName(int column)
        => IsBodyRelative ? BodyNames[column] : LocalNames[column];

    /// <summary> What column <paramref name="column"/> turns about and which way + goes. </summary>
    public string ColumnTooltip(int column)
    {
        if (!IsBodyRelative)
            return $"{ColumnName(column)}: turns around the bone's own {"XYZ"[column]} axis (stored as {StoredName(_components[column])}).\n"
                + "Without the character's skeleton the editor can't relate the bone's axes to the body.";

        var outward = Side switch
        {
            BodySide.Left => "outward, toward the character's left",
            BodySide.Right => "outward, toward the character's right",
            _ => "toward the character's left",
        };
        var text = column switch
        {
            0 => "Nod: turns around the left-right axis.\n+ tips the bone's front up.",
            1 => $"Turn: turns around the up-down axis.\n+ swings the bone's front {outward}.",
            _ => $"Tilt: turns around the front-back axis.\n+ leans the bone's top {outward}.",
        };
        return IsAngled
            ? text + "\nClosest body direction; this bone sits at an angle, so this is approximate."
            : text;
    }

    /// <summary> The stored field behind column <paramref name="column"/> and its raw value in <paramref name="stored"/>. </summary>
    public string ValueTooltip(int column, Vector3 stored, int precision)
    {
        var component = _components[column];
        var value = BoneTransform.ForDisplay(Component(stored, component), precision).ToString($"F{precision}", CultureInfo.InvariantCulture);
        return $"Stored as {StoredName(component)} = {value} (a turn around the bone's own {"YXZ"[component]} axis)";
    }

    private static string StoredName(int component)
        => $"Rotation.{"XYZ"[component]}";

    //a flipped zero would otherwise show as -0
    private static float WithoutNegativeZero(float value)
        => value == 0 ? 0 : value;

    private static float Component(Vector3 v, int index)
        => index switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };
}
