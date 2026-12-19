using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.UI.Windows.BoneMap;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

public class BoneMapLayoutTests
{
    public static TheoryData<string> AllSections()
    {
        var data = new TheoryData<string>();
        foreach (var section in BoneMapLayout.Sections.Concat(BoneMapLayout.FaceSections))
            data.Add(section.Key);
        return data;
    }

    [Fact]
    public void Place_MirrorsLeftSpotsAcrossTheMiddleWithTheirTwin()
    {
        var spots = BoneMapLayout.Place(BoneMapLayout.Body, false).ToList();
        var left = spots.Single(spot => spot.Bone == "j_te_l");
        var right = spots.Single(spot => spot.Bone == "j_te_r");

        Assert.Equal(new Vector2(140, 1045), left.Position);
        Assert.Equal(new Vector2(BoneMapLayout.Body.Size.X - 140, 1045), right.Position);
        //a bone in the middle has no twin
        Assert.Single(spots, spot => spot.Bone == "j_kao");
    }

    [Fact]
    public void Place_SwapSidesPutsTheLeftSideOnTheRight()
    {
        var spots = BoneMapLayout.Place(BoneMapLayout.Body, true).ToList();

        Assert.Equal(BoneMapLayout.Body.Size.X - 140, spots.Single(spot => spot.Bone == "j_te_l").Position.X);
        Assert.Equal(140, spots.Single(spot => spot.Bone == "j_te_r").Position.X);
        Assert.Equal(635, spots.Single(spot => spot.Bone == "j_kao").Position.X);
    }

    [Fact]
    public void Place_LeavesAnUnmirroredPictureAlone()
    {
        var spots = BoneMapLayout.Place(BoneMapLayout.Tail, true).ToList();

        Assert.Equal(BoneMapLayout.Tail.Spots.Length, spots.Count);
        Assert.Equal(BoneMapLayout.Tail.Spots[0].Position, spots[0].Position);
    }

    [Theory]
    [MemberData(nameof(AllSections))]
    public void Place_EverySpotLiesInsideItsPicture(string key)
    {
        var section = BoneMapLayout.Sections.Concat(BoneMapLayout.FaceSections).Single(x => x.Key == key);
        foreach (var swap in new[] { false, true })
        {
            foreach (var spot in BoneMapLayout.Place(section, swap))
            {
                Assert.InRange(spot.Position.X, 0, section.Size.X);
                Assert.InRange(spot.Position.Y, 0, section.Size.Y);
            }
        }
    }

    /// <summary> Every face picture, the Viera head with each ear pair too. </summary>
    private static IEnumerable<BoneMapSection> Faces()
        => BoneMapLayout.FaceSections
            .Concat("abcd".Select(type => BoneMapLayout.FaceSection("c1801", bone => bone.StartsWith($"j_zer{type}_", StringComparison.Ordinal))));

    /// <summary> Every picture, the Viera head with each ear pair too. </summary>
    private static IEnumerable<BoneMapSection> EverySection()
        => BoneMapLayout.Sections.Concat(Faces());

    [Theory]
    [MemberData(nameof(AllSections))]
    public void Place_MirrorEditPutsExtrasInsteadOfTwins(string key)
    {
        var section = BoneMapLayout.Sections.Concat(BoneMapLayout.FaceSections).Single(x => x.Key == key);
        foreach (var swap in new[] { false, true })
        {
            var off = BoneMapLayout.Place(section, swap).ToList();
            var on = BoneMapLayout.Place(section, swap, true).ToList();

            //today's dots on their own half stay where they were, the twins go
            var spots = on.Where(spot => !spot.Extra).ToList();
            Assert.Equal(section.Mirrored ? section.Spots.Length : off.Count, spots.Count);
            Assert.DoesNotContain(on, spot => spot.Bone.EndsWith("_r", StringComparison.Ordinal));
            foreach (var spot in spots)
                Assert.Equal(off.First(x => x.Bone == spot.Bone).Position, spot.Position);

            //each extra on the twins' half: the right of the picture as in a mirror, the left as seen from the front
            var extras = on.Where(spot => spot.Extra).ToList();
            Assert.Equal(section.Mirrored ? section.Extras.Select(x => x.Bone) : Enumerable.Empty<string>(),extras.Select(x => x.Bone));
            foreach (var extra in extras)
            {
                Assert.True(swap ? extra.Position.X < section.Size.X / 2 : extra.Position.X > section.Size.X / 2, $"{extra.Bone} at {extra.Position}");
                Assert.InRange(extra.Position.Y, 0, section.Size.Y);
            }

            Assert.DoesNotContain(off, spot => spot.Extra);
        }
    }

    [Fact]
    public void Place_MirrorEditDotsKeepApart()
    {
        foreach (var section in EverySection())
        {
            //no closer than the closest of today's dots on the same picture
            var today = BoneMapLayout.Place(section, false).Select(spot => spot.Position).ToList();
            var closest = float.MaxValue;
            for (var i = 0; i < today.Count; ++i)
            {
                for (var j = i + 1; j < today.Count; ++j)
                    closest = Math.Min(closest, Vector2.Distance(today[i], today[j]));
            }

            foreach (var swap in new[] { false, true })
            {
                var dots = BoneMapLayout.Place(section, swap, true).ToList();
                for (var i = 0; i < dots.Count; ++i)
                {
                    for (var j = i + 1; j < dots.Count; ++j)
                    {
                        if (!dots[i].Extra && !dots[j].Extra)
                            continue;

                        var distance = Vector2.Distance(dots[i].Position, dots[j].Position);
                        Assert.True(distance >= closest, $"{section.Key}: {dots[i].Bone} and {dots[j].Bone} are {distance} apart, under {closest}");
                    }
                }
            }
        }
    }

    [Fact]
    public void PageBones_MirrorEditGivesEveryTableBoneADot()
    {
        BoneData.BoneFamily[] head = [BoneData.BoneFamily.Face, BoneData.BoneFamily.Eyes, BoneData.BoneFamily.Ears, BoneData.BoneFamily.Cheeks,
            BoneData.BoneFamily.Lips, BoneData.BoneFamily.Tongue, BoneData.BoneFamily.Jaw, BoneData.BoneFamily.Earrings];
        string[] hrothgarOnly = ["j_f_hige_l", "j_f_hige_r", "n_f_lip_l", "n_f_lip_r", "n_f_ulip_l", "n_f_ulip_r", "j_f_uago", "j_f_ulip", "j_f_dlip"];
        var table = BoneData.GetBoneCodenames();

        //the body page: every bone but the root and the head's
        var body = BoneMapLayout.Sections.SelectMany(section => BoneMapLayout.PageBones(section, true)).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(table.Where(bone => BoneData.GetBoneFamily(bone) != BoneData.BoneFamily.Root && !head.Contains(BoneData.GetBoneFamily(bone))
            && !body.Contains(bone)));

        //each face: every head bone but other races' own and the Viera ear pairs it doesn't show
        foreach (var face in Faces())
        {
            var mapped = BoneMapLayout.PageBones(face, true).ToHashSet(StringComparer.Ordinal);
            var ears = face.Key.StartsWith("viera-head-", StringComparison.Ordinal) ? $"j_zer{face.Key[^1]}_" : null;
            var missing = table.Where(bone => head.Contains(BoneData.GetBoneFamily(bone)) && !mapped.Contains(bone)
                && (face.Key == "hrothgar-head" || !hrothgarOnly.Contains(bone))
                && (!bone.StartsWith("j_zer", StringComparison.Ordinal) || (ears != null && bone.StartsWith(ears, StringComparison.Ordinal))));
            Assert.True(!missing.Any(), $"{face.Key} lacks {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void PageBones_CountExtrasOnlyWithMirrorEdit()
    {
        var off = BoneMapLayout.PageBones(BoneMapLayout.Body, false).ToList();
        var on = BoneMapLayout.PageBones(BoneMapLayout.Body, true).ToList();

        Assert.Contains("j_te_r", off);
        Assert.Contains("j_te_r", on);
        Assert.DoesNotContain("iv_c_mune_l", off);
        Assert.Contains("iv_c_mune_l", on);
        Assert.Contains("iv_c_mune_r", on);
        Assert.Contains("iv_fukubu_phys", on);
        Assert.Contains("j_f_eyepuru_r", BoneMapLayout.PageBones(BoneMapLayout.HumanHead, true));
    }

    [Fact]
    public void Placed_KeepsMirrorEditApart()
    {
        Assert.NotEqual(BoneMapLayout.Placed(BoneMapLayout.HumanHead, false).Count, BoneMapLayout.Placed(BoneMapLayout.HumanHead, false, true).Count);
        Assert.Equal(BoneMapLayout.Place(BoneMapLayout.HumanHead, true, true), BoneMapLayout.Placed(BoneMapLayout.HumanHead, true, true));
    }

    [Fact]
    public void Extras_CountsExtraBonesWithMirrorEdit()
    {
        var hat = new HashSet<string> { "j_ex_met_a" };
        Assert.Equal((false, false, false, false, false), BoneMapLayout.Extras(hat.Contains));
        Assert.Equal((true, false, false, false, false), BoneMapLayout.Extras(hat.Contains, true));
        Assert.Equal((true, false, false, false, false), BoneMapLayout.Extras(new HashSet<string> { "n_hijisoubi_r" }.Contains, true));
        Assert.Equal((false, true, false, false, false), BoneMapLayout.Extras(new HashSet<string> { "j_hito_a_r" }.Contains, true));
        //the body picture's own extras bring in no other picture
        Assert.Equal((false, false, false, false, false), BoneMapLayout.Extras(new HashSet<string> { "iv_c_mune_l" }.Contains, true));
    }

    [Theory]
    [InlineData("c0101", "human-head")]
    [InlineData("c1401", "human-head")]
    [InlineData("c0701", "miqote-head")]
    [InlineData("c0801", "miqote-head")]
    [InlineData("c1501", "hrothgar-head")]
    [InlineData("c1601", "hrothgar-head")]
    [InlineData("c1701", "viera-head")]
    [InlineData("c1801", "viera-head")]
    [InlineData("", "human-head")]
    public void FaceSection_PicksTheHeadOfTheRace(string race, string key)
    {
        Assert.Equal(key, BoneMapLayout.FaceSection(race, _ => false).Key);
    }

    [Fact]
    public void FaceSection_ShowsTheVieraEarPairTheSkeletonHas()
    {
        var has = new HashSet<string> { "j_zerc_a_l", "j_zerc_b_l", "j_zerd_a_l" };
        var face = BoneMapLayout.FaceSection("c1801", has.Contains);

        Assert.Contains(face.Spots, spot => spot.Bone == "j_zerc_a_l");
        Assert.Contains(face.Spots, spot => spot.Bone == "j_zerc_b_l");
        Assert.DoesNotContain(face.Spots, spot => spot.Bone.StartsWith("j_zerd", StringComparison.Ordinal));
        Assert.DoesNotContain(BoneMapLayout.FaceSection("c1801", _ => false).Spots, spot => spot.Bone.StartsWith("j_zer", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData((ushort)0, "")]
    [InlineData((ushort)801, "c0801")]
    [InlineData((ushort)1801, "c1801")]
    public void RaceCode_FormatsTheGameId(ushort id, string code)
    {
        Assert.Equal(code, BoneMapLayout.RaceCode(id));
    }

    [Fact]
    public void Extras_OnlyReturnsPicturesWithAShownDot()
    {
        Assert.Equal((false, false, false, false, false), BoneMapLayout.Extras(_ => false));
        Assert.Equal((true, true, true, true, true), BoneMapLayout.Extras(_ => true));

        //the hand and the foot have their dot on the body picture, so they don't bring in the hands or the toes
        var bodyOnly = new HashSet<string> { "j_te_l", "j_te_r", "j_asi_e_l", "j_kao" };
        Assert.Equal((false, false, false, false, false), BoneMapLayout.Extras(bodyOnly.Contains));

        Assert.Equal((false, true, false, false, false), BoneMapLayout.Extras(new HashSet<string> { "j_hito_a_r" }.Contains));
        Assert.Equal((false, false, true, false, false), BoneMapLayout.Extras(new HashSet<string> { "iv_asi_oya_a_l" }.Contains));
        Assert.Equal((true, false, false, false, false), BoneMapLayout.Extras(new HashSet<string> { "j_sk_f_a_r" }.Contains));
        Assert.Equal((false, false, false, true, false), BoneMapLayout.Extras(new HashSet<string> { "iv_koumon" }.Contains));
        Assert.Equal((false, false, false, false, true), BoneMapLayout.Extras(new HashSet<string> { "n_sippo_c" }.Contains));
    }

    [Theory]
    [InlineData(1200, 800, true, true, true, true, true)]
    [InlineData(1200, 800, false, true, false, false, false)]
    [InlineData(600, 1400, true, true, true, true, true)]
    [InlineData(400, 300, false, false, false, false, false)]
    [InlineData(900, 500, false, true, true, true, true)]
    public void Layout_KeepsPicturesInsideTheAreaWithoutOverlap(float width, float height, bool armor, bool hands, bool toes, bool groin,
        bool tail)
    {
        var area = new Vector2(width, height);
        var placements = BoneMapLayout.Layout(area, 8, armor, hands, toes, groin, tail);

        Assert.Equal(1 + (armor ? 1 : 0) + (hands ? 1 : 0) + (toes ? 1 : 0) + (groin ? 1 : 0) + (tail ? 1 : 0), placements.Count);
        var rects = placements.Select(p => (Min: p.Origin, Max: p.Origin + p.Section.Size * p.Scale)).ToList();
        foreach (var (min, max) in rects)
        {
            Assert.True(min.X >= -0.5f && min.Y >= -0.5f, $"{min} outside");
            Assert.True(max.X <= area.X + 0.5f && max.Y <= area.Y + 0.5f, $"{max} outside {area}");
        }

        for (var i = 0; i < rects.Count; ++i)
        {
            for (var j = i + 1; j < rects.Count; ++j)
            {
                var overlap = rects[i].Min.X < rects[j].Max.X - 0.5f && rects[j].Min.X < rects[i].Max.X - 0.5f
                    && rects[i].Min.Y < rects[j].Max.Y - 0.5f && rects[j].Min.Y < rects[i].Max.Y - 0.5f;
                Assert.False(overlap, $"{placements[i].Section.Key} overlaps {placements[j].Section.Key}");
            }
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(0, 0)]
    [InlineData(0, 500)]
    [InlineData(500, 0)]
    public void Layout_StaysFiniteOnDegenerateAreas(float width, float height)
    {
        var area = new Vector2(width, height);
        var placements = BoneMapLayout.Layout(area, 8, true, true, true, true, true)
            .Concat(BoneMapLayout.Layout(area, 8, false, false, false, false, false))
            .Concat(BoneMapLayout.FaceLayout(BoneMapLayout.HumanHead, area));

        foreach (var placement in placements)
        {
            var size = placement.Section.Size * placement.Scale;
            Assert.True(float.IsFinite(placement.Origin.X) && float.IsFinite(placement.Origin.Y) && float.IsFinite(placement.Scale),
                $"{placement.Section.Key} at {placement.Origin} scale {placement.Scale}");
            Assert.True(placement.Origin.X >= 0 && placement.Origin.Y >= 0, $"{placement.Section.Key} at {placement.Origin}");
            Assert.True(size.X >= 0 && size.Y >= 0, $"{placement.Section.Key} size {size}");
        }
    }

    [Fact]
    public void Placed_MatchesPlaceAndIsCached()
    {
        var face = BoneMapLayout.FaceSection("c1801", new HashSet<string> { "j_zerb_a_l", "j_zerb_b_l" }.Contains);

        Assert.Equal(BoneMapLayout.Place(face, true), BoneMapLayout.Placed(face, true));
        Assert.Same(BoneMapLayout.Placed(face, true), BoneMapLayout.Placed(face, true));
        Assert.Same(face, BoneMapLayout.FaceSection("c1701", new HashSet<string> { "j_zerb_a_l", "j_zerb_b_l" }.Contains));
        Assert.Contains("j_zerb_b_r", BoneMapLayout.MapBones("c1801", new HashSet<string> { "j_zerb_a_l", "j_zerb_b_l" }.Contains));
        Assert.DoesNotContain("j_zerb_b_r", BoneMapLayout.MapBones("c1801", _ => false));
    }

    [Fact]
    public void FaceLayout_FitsTheArea()
    {
        var area = new Vector2(300, 900);
        var placement = Assert.Single(BoneMapLayout.FaceLayout(BoneMapLayout.HumanHead, area));
        var max = placement.Origin + placement.Section.Size * placement.Scale;

        Assert.True(max.X <= area.X + 0.5f && max.Y <= area.Y + 0.5f);
        Assert.Equal(0, placement.Origin.Y);
    }

    [Fact]
    public void MapBones_HasBodyAndRaceFaceBonesBothSides()
    {
        var mapped = BoneMapLayout.MapBones("c0801", _ => true);

        Assert.Contains("j_te_r", mapped);
        Assert.Contains("j_f_mabup_01_r", mapped);
        Assert.Contains("j_sk_b_c_r", mapped);
        Assert.Contains("n_sippo_e", mapped);
        Assert.DoesNotContain("n_root", mapped);
        Assert.DoesNotContain("j_ex_h0101_ke_a", mapped);
        //the Miqo'te head has no whiskers, the Hrothgar one does
        Assert.DoesNotContain("j_f_hige_l", mapped);
        Assert.Contains("j_f_hige_l", BoneMapLayout.MapBones("c1501", _ => true));
    }

    [Fact]
    public void BoneGroups_GroupsEveryBoneByFamilyInOrder()
    {
        string[] bones =
        [
            "j_te_l", "j_kao", "j_f_hana_l",                         // Hands, Spine, Face: on the map, listed too
            "zz_modded", "j_ex_met_a", "j_ex_met_b", "n_root",       // Unknown, Hat, Hat, Root
            "n_ear_b_l", "j_ex_h0101_ke_a", "aa_modded", "j_f_face", // Earrings, Unknown (not in the table), Unknown, Face
            "j_ex_met_a",                                             // duplicate
        ];
        var edited = new HashSet<string> { "zz_modded" };
        var favorite = new HashSet<string> { "j_ex_met_b", "aa_modded" };

        var result = BoneMapLayout.BoneGroups(bones, edited.Contains, favorite.Contains);

        //families in the family order, only those with bones; in each: edited, favourite, table order, name
        Assert.Equal([BoneData.BoneFamily.Root, BoneData.BoneFamily.Spine, BoneData.BoneFamily.Face, BoneData.BoneFamily.Hands,
            BoneData.BoneFamily.Earrings, BoneData.BoneFamily.Hat, BoneData.BoneFamily.Unknown], result.Select(group => group.Family));
        Assert.Equal(["n_root"], result[0].Bones);
        Assert.Equal(["j_kao"], result[1].Bones);
        Assert.Equal(["j_f_face", "j_f_hana_l"], result[2].Bones);
        Assert.Equal(["j_te_l"], result[3].Bones);
        Assert.Equal(["n_ear_b_l"], result[4].Bones);
        Assert.Equal(["j_ex_met_b", "j_ex_met_a"], result[5].Bones);
        Assert.Equal(["zz_modded", "aa_modded", "j_ex_h0101_ke_a"], result[6].Bones);
    }

    [Fact]
    public void BoneGroups_IsEmptyWithoutBones()
        => Assert.Empty(BoneMapLayout.BoneGroups([], _ => false, _ => false));

    [Theory]
    [MemberData(nameof(AllSections))]
    public void Resource_IsEmbeddedInThePlugin(string key)
    {
        var section = BoneMapLayout.Sections.Concat(BoneMapLayout.FaceSections).Single(x => x.Key == key);

        Assert.Contains(BoneMapLayout.Resource(section), typeof(BoneMapLayout).Assembly.GetManifestResourceNames());
    }

    [Fact]
    public void Nearest_TakesTheClosestDotWithinReach()
    {
        Vector2[] dots = [new(0, 0), new(10, 0), new(30, 0)];

        Assert.Equal(1, BoneMapLayout.Nearest(dots, new Vector2(8, 0), 14));
        Assert.Equal(0, BoneMapLayout.Nearest(dots, new Vector2(4, 0), 14));
        Assert.Equal(-1, BoneMapLayout.Nearest(dots, new Vector2(60, 0), 14));
    }
}
