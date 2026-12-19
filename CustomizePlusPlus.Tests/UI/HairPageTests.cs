using CustomizePlusPlus.UI.Windows.BoneMap;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

/// <summary> The Hair page's chains and scalp layout, ported from Instant Pose's ExtrasScenarios. </summary>
public class HairPageTests
{
    private const float ScalpSep = 15.6f;
    private const float ScalpStep = 20f;
    private const float ScalpHead = 30f;

    private static string Names(HairChain chain)
        => string.Join(">", chain.Bones);

    /// <summary>
    /// The body: root, hips, neck, head, a fringe bone of the game's under the head and the left arm. The hair partial hangs from the head
    /// (its first bone repeats j_kao): the game's j_kami_a with a custom strand under it that forks, and a custom bone with no hair name.
    /// </summary>
    private static List<HairBone> Skeleton()
        =>
        [
            new("n_root", null, false), new("j_kosi", "n_root", false), new("j_kubi", "j_kosi", false), new("j_kao", "j_kubi", false),
            new("j_kami_f_l", "j_kao", false), new("j_ude_a_l", "j_kubi", false),
            new("j_kao", null, true), new("j_kami_a", "j_kao", true), new("strand_1", "j_kami_a", true), new("strand_2", "strand_1", true),
            new("strand_2b", "strand_1", true), new("bun", "j_kao", true),
        ];

    [Fact]
    public void Build_FollowsTheHair()
    {
        var chains = HairChains.Build(Skeleton());

        Assert.Contains(chains, chain => Names(chain) == "j_kami_f_l" && chain.From == null);
        Assert.Contains(chains, chain => chain.Bones[0] == "j_kami_a" && chain.Bones.Count == 3 && chain.From == null);
        Assert.Contains(chains, chain => Names(chain) is "strand_2" or "strand_2b" && chain.From == "strand_1");
        //a custom bone of the hair partial with no hair name is hair
        Assert.Contains(chains, chain => Names(chain) == "bun");
        //the head (repeated by the hair partial, which counts as listed first) and the body aren't
        Assert.DoesNotContain(chains, chain => chain.Bones.Any(bone => bone is "j_kao" or "j_ude_a_l" or "j_kubi"));
        Assert.Equal(6, chains.Sum(chain => chain.Bones.Count));
    }

    [Fact]
    public void Build_SkipsALeftOutBoneAndHangsItsForkFromTheLastShown()
    {
        var hidden = HairChains.Build(Skeleton(), bone => bone != "strand_1");

        Assert.Contains(hidden, chain => Names(chain) is "j_kami_a>strand_2" or "j_kami_a>strand_2b");
        Assert.Contains(hidden, chain => chain.From == "j_kami_a" && chain.Bones.Count == 1);
    }

    [Fact]
    public void Build_TakesTheHairSlotWhateverItsBonesAreCalled()
    {
        List<HairBone> modded =
        [
            new("n_root", null, false), new("j_kosi", "n_root", false), new("j_kubi", "j_kosi", false), new("j_kao", "j_kubi", false),
            new("tail_1", "j_kao", true), new("tail_2", "tail_1", true),
        ];
        var only = Assert.Single(HairChains.Build(modded));
        Assert.Null(only.From);
        Assert.Equal("tail_1>tail_2", Names(only));

        //outside the hair slot, bones with no hair name aren't hair
        Assert.Empty(HairChains.Build([.. modded.Select(bone => bone with { HairSlot = false })]));
    }

    [Fact]
    public void Build_TakesHairstyleBonesByName()
    {
        List<HairBone> skeleton =
        [
            new("j_kubi", null, false), new("j_kao", "j_kubi", false), new("j_ex_h0101_ke_l", "j_kao", false),
            new("j_ex_h0101_ke_s", "j_ex_h0101_ke_l", false),
        ];
        var only = Assert.Single(HairChains.Build(skeleton));
        Assert.Equal("j_ex_h0101_ke_l>j_ex_h0101_ke_s", Names(only));
    }

    /// <summary> <paramref name="count"/> bone names to make hair chains of. </summary>
    private static string[] ScalpBones(int count)
        => [.. Enumerable.Range(0, count).Select(i => $"strand_{i}")];

    /// <summary> Whether any two dots of different chains are at least the separation apart, and each chain's dots a step apart. </summary>
    private static bool ScalpSpaced(List<HairChain> chains, HairScalpLayout layout)
    {
        for (var a = 0; a < chains.Count; a++)
        {
            for (var i = 1; i < chains[a].Bones.Count; i++)
            {
                if (MathF.Abs(Vector2.Distance(layout.At[chains[a].Bones[i]], layout.At[chains[a].Bones[i - 1]]) - ScalpStep) > .01f)
                    return false;
            }

            for (var b = a + 1; b < chains.Count; b++)
            {
                foreach (var one in chains[a].Bones)
                {
                    foreach (var other in chains[b].Bones)
                    {
                        if (Vector2.Distance(layout.At[one], layout.At[other]) < ScalpSep * .99f)
                            return false;
                    }
                }
            }
        }

        return true;
    }

    private static bool Near(Vector2 at, float x, float y)
        => Vector2.Distance(at, new Vector2(x, y)) < .01f;

    [Fact]
    public void Place_PutsChainsInTheirQuadrants()
    {
        var bones = ScalpBones(8);
        List<HairChain> chains = [new(null, [bones[0], bones[1]]), new(null, [bones[2], bones[3]]), new(null, [bones[4], bones[5]]), new(null, [bones[6], bones[7]])];
        var layout = HairScalp.Place(chains, [0f, -MathF.PI / 2, MathF.PI / 2, MathF.PI], ScalpSep, ScalpStep, ScalpHead);
        var r = layout.HeadRadius;

        //four spokes fit the smallest head
        Assert.Equal(ScalpHead, r);
        Assert.True(Near(layout.At[bones[0]], 0, -r) && Near(layout.At[bones[1]], 0, -r - ScalpStep), "a front chain runs up from the circle");
        Assert.True(Near(layout.At[bones[2]], -r, 0) && Near(layout.At[bones[3]], -r - ScalpStep, 0), "a chain on the character's left runs left");
        Assert.True(Near(layout.At[bones[4]], r, 0) && Near(layout.At[bones[5]], r + ScalpStep, 0), "a chain on the character's right runs right");
        Assert.True(Near(layout.At[bones[6]], 0, r) && Near(layout.At[bones[7]], 0, r + ScalpStep), "a back chain runs down");
        Assert.True(MathF.Abs(layout.Reach - (r + ScalpStep)) < .01f, "the reach is the farthest dot's radius");

        var single = HairScalp.Place([new(null, [bones[0]])], [2f], ScalpSep, ScalpStep, ScalpHead);
        Assert.Equal(ScalpHead, single.HeadRadius);
        Assert.True(Near(single.At[bones[0]], MathF.Sin(2) * ScalpHead, -MathF.Cos(2) * ScalpHead), "one chain sits where it hangs");
    }

    [Fact]
    public void Place_SeparatesCrowds()
    {
        var bones = ScalpBones(6);
        List<HairChain> chains = [new(null, [bones[0], bones[1]]), new(null, [bones[2], bones[3]]), new(null, [bones[4], bones[5]])];
        var layout = HairScalp.Place(chains, [1f, 1f, 1f], ScalpSep, ScalpStep, ScalpHead);
        Assert.True(ScalpSpaced(chains, layout), "chains hanging at one angle are pushed apart");
        var angles = chains.Select(chain => MathF.Atan2(layout.At[chain.Bones[0]].X, -layout.At[chain.Bones[0]].Y)).ToArray();
        Assert.True(MathF.Abs(angles[1] - 1f) < .001f && angles[0] < 1f && angles[2] > 1f, "the crowd stays centred where it hung, in build order");

        //forty chains crowded in front, one of them a branch: the head grows and every dot keeps its distance
        var many = ScalpBones(120);
        var crowd = new List<HairChain>();
        for (var i = 0; i < 39; i++)
            crowd.Add(new HairChain(null, [many[i * 3], many[i * 3 + 1], many[i * 3 + 2]]));
        crowd.Add(new HairChain(many[1], [many[117], many[118]]));
        var wanted = Enumerable.Range(0, 40).Select(i => (float?)((i * 37 % 40) / 40f - .5f)).ToList();
        var big = HairScalp.Place(crowd, wanted, ScalpSep, ScalpStep, ScalpHead);
        Assert.True(big.HeadRadius > ScalpHead, "forty spokes grow the head");
        Assert.True(ScalpSpaced(crowd, big), "forty crowded spokes keep their dots apart");
        var same = HairScalp.Place(crowd, [.. Enumerable.Repeat((float?)0f, 40)], ScalpSep, ScalpStep, ScalpHead);
        Assert.True(ScalpSpaced(crowd, same), "forty spokes at one angle keep their dots apart");
        var across = HairScalp.Place(crowd, [.. Enumerable.Range(0, 40).Select(i => (float?)(i % 2 == 0 ? 3.1f : -3.1f))], ScalpSep, ScalpStep, ScalpHead);
        Assert.True(ScalpSpaced(crowd, across), "a crowd straddling the back keeps its dots apart");

        //crowds pushed into each other across the cut: no room left at the cut, so the spokes spread evenly in their order
        var full = HairScalp.Place(crowd, [.. Enumerable.Range(0, 40).Select(i => (float?)(i < 19 ? 0f : i < 21 ? 1.99f : -2.3f))], ScalpSep, ScalpStep, ScalpHead);
        var turned = MathF.Acos(Math.Clamp(Vector2.Dot(Vector2.Normalize(full.At[crowd[0].Bones[0]]), Vector2.Normalize(full.At[crowd[1].Bones[0]])), -1f, 1f));
        Assert.True(ScalpSpaced(crowd, full) && MathF.Abs(turned - 2 * MathF.PI / 40) < .001f, "crowds that can't share the circle spread evenly");

        var again = HairScalp.Place(crowd, wanted, ScalpSep, ScalpStep, ScalpHead);
        Assert.Equal(big.HeadRadius, again.HeadRadius);
        Assert.True(crowd.SelectMany(chain => chain.Bones).All(bone => again.At[bone] == big.At[bone]), "the same hair lays out the same");
    }

    [Fact]
    public void Place_StartsBranchesPastTheirForkAndSpreadsUnknownAngles()
    {
        var bones = ScalpBones(7);
        var root = new HairChain(null, [bones[0], bones[1], bones[2]]);
        var branch = new HairChain(bones[1], [bones[3], bones[4]]);
        var orphan = new HairChain(bones[6], [bones[5]]);
        var layout = HairScalp.Place([root, branch, orphan], [0f, .3f, 2f], ScalpSep, ScalpStep, ScalpHead);
        var fork = layout.At[bones[1]].Length();
        Assert.True(MathF.Abs(layout.At[bones[3]].Length() - (fork + ScalpStep)) < .01f && MathF.Abs(layout.At[bones[4]].Length() - (fork + 2 * ScalpStep)) < .01f,
            "a branch starts one step beyond the dot it forks from");
        Assert.True(MathF.Abs(layout.At[bones[5]].Length() - layout.HeadRadius) < .01f, "a branch whose fork isn't shown starts on the circle");

        var unknown = HairScalp.Place([root, branch, orphan], [null, .3f, 2f], ScalpSep, ScalpStep, ScalpHead);
        float Angle(string bone) => MathF.Atan2(unknown.At[bone].X, -unknown.At[bone].Y);
        Assert.True(MathF.Abs(Angle(bones[0])) < .001f && MathF.Abs(Angle(bones[3]) - 2 * MathF.PI / 3) < .001f && MathF.Abs(Angle(bones[5]) + 2 * MathF.PI / 3) < .001f,
            "unknown angles spread every chain evenly from the front, in order");
        var none = HairScalp.Place([root, branch, orphan], [null, null, null], ScalpSep, ScalpStep, ScalpHead);
        Assert.True(none.At.Keys.All(bone => none.At[bone] == unknown.At[bone]), "no angles at all spread the same way");
    }

    //a head at the origin facing +Z, its left on +X (eyes, nose and left arm there), and hair at its front, left, right and back
    private static readonly Vector3 Kao = new(0, 1.5f, 0);
    private static readonly Vector3 EyeL = new(.03f, 1.55f, .08f);
    private static readonly Vector3 EyeR = new(-.03f, 1.55f, .08f);
    private static readonly Vector3 Nose = new(0, 1.52f, .1f);
    private static readonly Vector3 Arm = new(.2f, 1.3f, 0);
    private static readonly Vector3[] Hair = [new(0, 1.6f, .1f), new(.1f, 1.6f, 0), new(-.1f, 1.6f, 0), new(0, 1.6f, -.1f)];
    private static readonly float[] Quadrants = [0, -MathF.PI / 2, MathF.PI / 2, MathF.PI];

    private static bool Same(IEnumerable<float> angles, float[] expected)
        => angles.Zip(expected).All(pair => MathF.Abs(MathF.IEEERemainder(pair.First - pair.Second, 2 * MathF.PI)) < 1e-4f);

    private static float[] Angles(HairFrame frame, Vector3 centre, Vector3[] points)
        => [.. points.Select(point => HairScalp.Angle(point - centre, frame))];

    [Fact]
    public void Frame_FollowsTheHead()
    {
        Assert.True(Same(Angles(HairScalp.Frame(Kao, EyeL, EyeR, Nose, Arm), Kao, Hair), Quadrants), "a head facing +Z: front up, left left, right right, back down");

        foreach (var degrees in new[] { 45f, 135f, -100f })
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);
            Vector3 Turned(Vector3 point) => Vector3.Transform(point, turn);
            var frame = HairScalp.Frame(Turned(Kao), Turned(EyeL), Turned(EyeR), Turned(Nose), Arm);
            Assert.True(Same(Angles(frame, Turned(Kao), [.. Hair.Select(Turned)]), Quadrants), $"a head turned {degrees} degrees keeps its hair where it was, unmirrored");
        }

        var body = HairScalp.Frame(Kao, null, null, Nose, Arm);
        Assert.Equal(new HairFrame(Vector2.UnitX, Vector2.UnitY), body);
        Assert.True(Same(Angles(body, Kao, Hair), Quadrants), "without eyes, the body's frame: left toward the left arm, front +Z");
        Assert.Equal(new HairFrame(-Vector2.UnitX, Vector2.UnitY), HairScalp.Frame(Kao, null, null, Nose, -Arm));
        //eyes one above the other (a rolled head) fall back to the body's frame
        Assert.Equal(body, HairScalp.Frame(Kao, new Vector3(0, 1.58f, .08f), new Vector3(0, 1.52f, .08f), Nose, Arm));
        //a nose level with the eyes' line can't tell the front: the body's frame
        Assert.Equal(body, HairScalp.Frame(Kao, EyeL, EyeR, new Vector3(.05f, 1.5f, 0), Arm));
        //hair straight below the head goes at the back
        Assert.Equal(MathF.PI, HairScalp.Angle(new Vector3(0, -.2f, 0), body));
    }

    [Fact]
    public void Angles_ReadEachChainAroundTheHead()
    {
        List<HairChain> chains = [new(null, ["front"]), new(null, ["left"]), new(null, ["right"]), new(null, ["back"]), new(null, ["unread"])];
        var at = new Dictionary<string, Vector3>
        {
            ["j_kao"] = Kao, ["j_f_eye_l"] = EyeL, ["j_f_eye_r"] = EyeR, ["j_f_uhana"] = Nose, ["j_ude_a_l"] = Arm,
            ["front"] = Hair[0], ["left"] = Hair[1], ["right"] = Hair[2], ["back"] = Hair[3],
        };
        var angles = HairScalp.Angles(chains, at);

        Assert.NotNull(angles);
        Assert.True(Same([angles["front"]!.Value, angles["left"]!.Value, angles["right"]!.Value, angles["back"]!.Value], Quadrants), "each chain where it hangs");
        //a chain not read goes at the back
        Assert.Equal(MathF.PI, angles["unread"]);
        //no chain read: none taken, so the page tries again
        Assert.Null(HairScalp.Angles(chains, new Dictionary<string, Vector3> { ["j_kao"] = Kao }));
    }
}
