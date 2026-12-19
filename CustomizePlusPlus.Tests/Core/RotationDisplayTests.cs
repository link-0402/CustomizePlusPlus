using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.Core;

/// <summary> The inspector's body relative rotation columns (Nod, Turn, Tilt), checked against what the stored rotation does in game. </summary>
public class RotationDisplayTests
{
    private const int Nod = 0;
    private const int Turn = 1;
    private const int Tilt = 2;

    //rest rotations measured on a c0801 compat skeleton, as the model space images of the bone's local X and Y axes
    private static readonly Quaternion MuneL = Frame(new Vector3(0.226f, 0.087f, 0.97f), new Vector3(-0.01f, 0.996f, -0.087f), new Vector3(-0.974f, 0.01f, 0.226f));
    private static readonly Quaternion MuneR = Frame(new Vector3(-0.226f, 0.087f, 0.97f), new Vector3(0.01f, 0.996f, -0.087f), new Vector3(-0.974f, -0.01f, -0.226f));
    private static readonly Quaternion Kao = Frame(new Vector3(0, 0, 1), new Vector3(0, -1, 0), new Vector3(1, 0, 0));
    private static readonly Quaternion UdeAL = Frame(new Vector3(0.703f, -0.703f, -0.104f), new Vector3(-0.073f, 0.073f, -0.995f), new Vector3(0.707f, 0.707f, 0));

    private static readonly Vector3 MuneLPosition = new(0.033f, 1.177f, -0.009f);
    private static readonly Vector3 MuneRPosition = new(-0.033f, 1.177f, -0.009f);

    public static TheoryData<string, int, string, Vector3> Meanings => new()
    {
        //bone, column, which of the bone's axes moves (the one closest to forward or up), the way it moves for +10
        { "j_mune_l", Nod, "forward", Vector3.UnitY },
        { "j_mune_l", Turn, "forward", Vector3.UnitX },
        { "j_mune_l", Tilt, "up", Vector3.UnitX },
        { "j_mune_r", Nod, "forward", Vector3.UnitY },
        { "j_mune_r", Turn, "forward", -Vector3.UnitX },
        { "j_mune_r", Tilt, "up", -Vector3.UnitX },
        { "j_kao", Nod, "forward", Vector3.UnitY },
        { "j_kao", Turn, "forward", Vector3.UnitX },
        { "j_kao", Tilt, "up", Vector3.UnitX },
    };

    [Theory]
    [MemberData(nameof(Meanings))]
    public void PlusTenMovesTheBoneTheWayTheColumnSays(string bone, int column, string movingAxis, Vector3 expected)
    {
        var (reference, display) = Bone(bone);
        var shown = Vector3.Zero;
        shown = column switch { Nod => shown with { X = 10 }, Turn => shown with { Y = 10 }, _ => shown with { Z = 10 } };
        var stored = display.ToStored(shown);

        var (axis, sign) = BoneAxisNear(reference, movingAxis == "up" ? Vector3.UnitY : Vector3.UnitZ);
        var before = Vector3.Transform(axis, reference) * sign;
        //the game puts the edit after the bone's rotation, as in TwinMirrorTests
        var after = Vector3.Transform(axis, reference * GizmoMath.FromEulerDegrees(stored)) * sign;
        var moved = after - before;

        Assert.True(Vector3.Dot(moved, expected) > 0.15f, $"{bone} {display.ColumnName(column)}: {movingAxis} axis moved by {moved}");
        Assert.True(Vector3.Dot(Vector3.Normalize(moved), expected) > 0.9f, $"{bone} {display.ColumnName(column)}: {movingAxis} axis moved by {moved}");
    }

    [Fact]
    public void BreastColumnsMapToTheStoredFields()
    {
        var left = RotationDisplay.FromReference(MuneL, BodySide.Left);
        var right = RotationDisplay.FromReference(MuneR, BodySide.Right);

        //Nod = Rotation.Z, Turn = Rotation.X, Tilt = -Rotation.Y on the left; the twin's Turn and Tilt fields flip with the standard reflection
        Assert.Equal(new Vector3(3, 1, -2), left.ToDisplay(new Vector3(1, 2, 3)));
        Assert.Equal(new Vector3(3, -1, 2), right.ToDisplay(new Vector3(1, 2, 3)));
        Assert.Equal(new[] { "Nod", "Turn", "Tilt" }, new[] { left.ColumnName(0), left.ColumnName(1), left.ColumnName(2) });
    }

    [Theory]
    [InlineData(10, 0, 0)]
    [InlineData(0, 10, 0)]
    [InlineData(0, 0, 10)]
    [InlineData(12, -20, 7)]
    [InlineData(-35, 50, -80)]
    public void TwinsShowTheSameNumbers(float nod, float turn, float tilt)
    {
        var shown = new Vector3(nod, turn, tilt);
        var left = RotationDisplay.FromReference(MuneL, BodySide.Left);
        var right = RotationDisplay.FromReference(MuneR, BodySide.Right);
        var mirror = TwinMirror.Between(MuneLPosition, MuneL, MuneRPosition, MuneR);
        Assert.NotNull(mirror);

        var edit = new BoneTransform { Rotation = left.ToStored(shown) };
        var reflected = TwinMirror.Reflect(edit, mirror.Value);

        var twinShown = right.ToDisplay(reflected.Rotation);
        Assert.True(Vector3.Distance(shown, twinShown) < 0.05f, $"left shows {shown}, right shows {twinShown}");
    }

    /// <summary>
    /// The upper arm sits at 45°, so two column assignments fit it equally well; a bit of float noise in the twin's rest pose must
    /// not make the two arms pick different ones.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(-1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 0, -1)]
    public void AngledTwinsShowTheSameNumbersDespiteNoise(float noiseX, float noiseY, float noiseZ)
    {
        var noise = new Vector3(noiseX, noiseY, noiseZ);
        var udeAR = Frame(Mirror(new Vector3(0.703f, -0.703f, -0.104f)), Mirror(new Vector3(-0.073f, 0.073f, -0.995f)), new Vector3(0.707f, -0.707f, 0));
        if (noise != Vector3.Zero)
            udeAR = Quaternion.Normalize(udeAR * Quaternion.CreateFromAxisAngle(noise, 1e-4f));

        var position = new Vector3(0.2f, 1.3f, -0.01f);
        var left = RotationDisplay.FromReference(UdeAL, BodySide.Left);
        var right = RotationDisplay.FromReference(udeAR, BodySide.Right);
        var mirror = TwinMirror.Between(position, UdeAL, Mirror(position), udeAR);
        Assert.NotNull(mirror);

        var shown = new Vector3(12, -20, 7);
        var reflected = TwinMirror.Reflect(new BoneTransform { Rotation = left.ToStored(shown) }, mirror.Value);

        var twinShown = right.ToDisplay(reflected.Rotation);
        Assert.True(Vector3.Distance(shown, twinShown) < 0.05f, $"left shows {shown}, right shows {twinShown}");
    }

    [Fact]
    public void RoundTripIsExact()
    {
        var displays = new[]
        {
            RotationDisplay.FromReference(MuneL, BodySide.Left),
            RotationDisplay.FromReference(MuneR, BodySide.Right),
            RotationDisplay.FromReference(Kao, BodySide.Centre),
            RotationDisplay.FromReference(UdeAL, BodySide.Left),
            RotationDisplay.Fallback,
        };
        var random = new Random(5);
        foreach (var display in displays)
        {
            for (var i = 0; i < 50; i++)
            {
                var value = new Vector3(Angle(random), Angle(random), Angle(random));

                Assert.Equal(value, display.ToStored(display.ToDisplay(value)));
                Assert.Equal(value, display.ToDisplay(display.ToStored(value)));
            }
        }
    }

    [Fact]
    public void FlippedZerosAreNotNegative()
    {
        var display = RotationDisplay.FromReference(Kao, BodySide.Centre);

        //every j_kao column flips its field's sign
        AssertNoNegativeZero(display.ToDisplay(Vector3.Zero));
        AssertNoNegativeZero(display.ToStored(Vector3.Zero));
    }

    [Fact]
    public void FallbackShowsTheBonesOwnAxesUnchanged()
    {
        var display = RotationDisplay.Fallback;

        Assert.False(display.IsBodyRelative);
        Assert.Equal(new Vector3(2, 1, 3), display.ToDisplay(new Vector3(1, 2, 3)));
        Assert.Equal(new[] { "Around X", "Around Y", "Around Z" }, new[] { display.ColumnName(0), display.ColumnName(1), display.ColumnName(2) });
        Assert.Same(RotationDisplay.Fallback, RotationDisplay.FromReference(default, BodySide.Centre));
    }

    [Fact]
    public void AngledOnlyForBonesFarFromTheBodyAxes()
    {
        Assert.True(RotationDisplay.FromReference(UdeAL, BodySide.Left).IsAngled);
        Assert.False(RotationDisplay.FromReference(MuneL, BodySide.Left).IsAngled);
        Assert.False(RotationDisplay.FromReference(Kao, BodySide.Centre).IsAngled);
        Assert.Contains("at an angle", RotationDisplay.FromReference(UdeAL, BodySide.Left).ColumnTooltip(Turn));
        Assert.DoesNotContain("at an angle", RotationDisplay.FromReference(MuneL, BodySide.Left).ColumnTooltip(Turn));
    }

    [Fact]
    public void SideComesFromTheTwinAndTheReferencePosition()
    {
        Assert.Equal(BodySide.Left, RotationDisplay.SideOf("j_mune_l", MuneLPosition, MuneRPosition));
        Assert.Equal(BodySide.Right, RotationDisplay.SideOf("j_mune_r", MuneRPosition, MuneLPosition));
        Assert.Equal(BodySide.Centre, RotationDisplay.SideOf("j_mune_l", MuneLPosition, null));
    }

    [Fact]
    public void TwinsThatPositionsCannotTellApartGoByTheirNames()
    {
        //in game: face parameter twins sit at X -0 (both read as right before), iv_koumon twins both at X +1.15 mm (both read as left)
        var centre = new Vector3(-1e-7f, 1.5f, 0.05f);
        Assert.Equal(BodySide.Left, RotationDisplay.SideOf("j_f_eyeprm_01_l", centre, centre));
        Assert.Equal(BodySide.Right, RotationDisplay.SideOf("j_f_eyeprm_01_r", centre, centre));

        var offCentre = new Vector3(0.00115f, 0.9f, -0.05f);
        Assert.Equal(BodySide.Left, RotationDisplay.SideOf("iv_koumon_l", offCentre, offCentre with { Y = 0.901f }));
        Assert.Equal(BodySide.Right, RotationDisplay.SideOf("iv_koumon_r", offCentre with { Y = 0.901f }, offCentre));

        Assert.Equal(BodySide.Centre, RotationDisplay.SideOf("j_kao", centre, centre));
    }

    [Fact]
    public void ValueTooltipNamesTheStoredField()
    {
        var display = RotationDisplay.FromReference(MuneL, BodySide.Left);

        Assert.Equal("Stored as Rotation.Y = -2.00 (a turn around the bone's own X axis)", display.ValueTooltip(Tilt, new Vector3(1, -2, 3), 2));
    }

    private static (Quaternion Reference, RotationDisplay Display) Bone(string name)
        => name switch
        {
            "j_mune_l" => (MuneL, RotationDisplay.FromReference(MuneL, BodySide.Left)),
            "j_mune_r" => (MuneR, RotationDisplay.FromReference(MuneR, BodySide.Right)),
            _ => (Kao, RotationDisplay.FromReference(Kao, BodySide.Centre)),
        };

    /// <summary> The bone's local axis, and the sign, whose model space image is closest to <paramref name="bodyAxis"/>. </summary>
    private static (Vector3 Axis, float Sign) BoneAxisNear(Quaternion reference, Vector3 bodyAxis)
    {
        var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        var best = axes.MaxBy(x => MathF.Abs(Vector3.Dot(Vector3.Transform(x, reference), bodyAxis)));
        return (best, MathF.Sign(Vector3.Dot(Vector3.Transform(best, reference), bodyAxis)));
    }

    /// <summary> The rotation whose local X and Y axes land on <paramref name="x"/> and <paramref name="y"/>, orthonormalised. </summary>
    private static Quaternion Frame(Vector3 x, Vector3 y, Vector3 measuredZ)
    {
        x = Vector3.Normalize(x);
        y = Vector3.Normalize(y - Vector3.Dot(y, x) * x);
        var z = Vector3.Cross(x, y);
        //the measured frames are right handed, or the test data is wrong
        Assert.True(Vector3.Distance(z, measuredZ) < 0.01f, $"measured Z {measuredZ}, X × Y is {z}");

        var rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            0, 0, 0, 1)));
        Assert.True(Vector3.Distance(x, Vector3.Transform(Vector3.UnitX, rotation)) < 1e-4f);
        Assert.True(Vector3.Distance(y, Vector3.Transform(Vector3.UnitY, rotation)) < 1e-4f);
        return rotation;
    }

    private static Vector3 Mirror(Vector3 v)
        => new(-v.X, v.Y, v.Z);

    private static float Angle(Random random)
        => (float)(random.NextDouble() * 360 - 180);

    private static void AssertNoNegativeZero(Vector3 v)
    {
        Assert.False(float.IsNegative(v.X), $"{v}");
        Assert.False(float.IsNegative(v.Y), $"{v}");
        Assert.False(float.IsNegative(v.Z), $"{v}");
    }
}
