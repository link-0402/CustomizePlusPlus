using CustomizePlusPlus.Core.Data;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using Xunit;

namespace CustomizePlusPlus.Tests.Core;

/// <summary> Values back at their default are stored as exactly the default, so the editor never shows "-0.000". </summary>
public class BoneTransformNormalizeTests
{
    [Fact]
    public void Setters_TurnNegativeZeroIntoZero()
    {
        var transform = new BoneTransform
        {
            Translation = new Vector3(-0f, 0.5f, -0f),
            Rotation = new Vector3(-0f, -0f, 20),
            Scaling = new Vector3(-0f, 1, 1),
            ChildScaling = new Vector3(1, -0f, 1),
        };

        AssertNoNegativeZero(transform.Translation);
        AssertNoNegativeZero(transform.Rotation);
        AssertNoNegativeZero(transform.Scaling);
        AssertNoNegativeZero(transform.ChildScaling);
    }

    [Fact]
    public void Setters_SnapResidualsToTheDefault()
    {
        var transform = new BoneTransform
        {
            Translation = new Vector3(5e-7f, -5e-7f, 2e-6f),
            Rotation = new Vector3(-9e-7f, 1e-7f, -2e-6f),
            Scaling = new Vector3(1 + 5e-7f, 1 - 5e-7f, 1.5f),
            ChildScaling = new Vector3(1 - 5e-7f, 0.5f, 1),
        };

        Assert.Equal(new Vector3(0, 0, 2e-6f), transform.Translation);
        Assert.Equal(new Vector3(0, 0, -2e-6f), transform.Rotation);
        Assert.Equal(new Vector3(1, 1, 1.5f), transform.Scaling);
        Assert.Equal(new Vector3(1, 0.5f, 1), transform.ChildScaling);
        AssertNoNegativeZero(transform.Translation);
        AssertNoNegativeZero(transform.Rotation);
    }

    [Fact]
    public void Reflections_OfZerosHaveNoNegativeZeros()
    {
        var transform = new BoneTransform { Translation = new Vector3(0.1f, 0, 0), Rotation = new Vector3(0, 0, 15) };

        var standard = transform.GetStandardReflection();
        var special = transform.GetSpecialReflection();

        AssertNoNegativeZero(standard.Translation);
        AssertNoNegativeZero(standard.Rotation);
        AssertNoNegativeZero(special.Translation);
        AssertNoNegativeZero(special.Rotation);
        Assert.Equal(new Vector3(0, 0, 15), standard.Rotation);
    }

    /// <summary>
    /// Newtonsoft can't build BoneTransform's contract here (it reflects over methods taking FFXIVClientStructs types), so the
    /// stored fields are set directly, as a serializer that skips the setters would, before the deserialization callback runs.
    /// </summary>
    [Fact]
    public void Deserialized_NegativeZerosAndResidualsBecomeTheDefault()
    {
        var transform = new BoneTransform();
        SetField(transform, "_translation", new Vector3(-0f, 1e-7f, 0.05f));
        SetField(transform, "_rotation", new Vector3(-0f, -1e-7f, 10));
        SetField(transform, "_scaling", new Vector3(1.0000001f, -0f, 1));

        transform.OnDeserialized(default);

        Assert.Equal(new Vector3(0, 0, 0.05f), transform.Translation);
        Assert.Equal(new Vector3(0, 0, 10), transform.Rotation);
        Assert.Equal(new Vector3(1, 0, 1), transform.Scaling);
        AssertNoNegativeZero(transform.Translation);
        AssertNoNegativeZero(transform.Rotation);
        AssertNoNegativeZero(transform.Scaling);
    }

    [Theory]
    [InlineData(-0.0004f, 3, "0.000")]
    [InlineData(-0f, 3, "0.000")]
    [InlineData(-0.0006f, 3, "-0.001")]
    [InlineData(-0.004f, 2, "0.00")]
    [InlineData(-0.005f, 2, "0.00")] //really -0.00499999989
    [InlineData(-0.4f, 0, "0")]
    [InlineData(-0.5f, 0, "0")]
    [InlineData(0.0004f, 3, "0.000")]
    [InlineData(12.5f, 1, "12.5")]
    public void ForDisplay_ShowsValuesThatRoundToZeroAsZero(float value, int precision, string expected)
    {
        var shown = BoneTransform.ForDisplay(value, precision);

        Assert.Equal(expected, shown.ToString($"F{precision}", CultureInfo.InvariantCulture));
        if (expected.TrimStart('-').All(x => x is '0' or '.'))
            Assert.False(float.IsNegative(shown));
        else
            Assert.Equal(value, shown);
    }

    private static void SetField(BoneTransform transform, string name, Vector3 value)
        => typeof(BoneTransform).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(transform, value);

    private static void AssertNoNegativeZero(Vector3 v)
    {
        Assert.False(float.IsNegative(v.X) && v.X == 0, $"{v}");
        Assert.False(float.IsNegative(v.Y) && v.Y == 0, $"{v}");
        Assert.False(float.IsNegative(v.Z) && v.Z == 0, $"{v}");
    }
}
