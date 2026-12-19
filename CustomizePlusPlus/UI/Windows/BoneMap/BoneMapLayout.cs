// Adapted from Instant Pose (same author) and Brio by Etheirys and contributors, GPL-3.0; see THIRD-PARTY-NOTICES.md
using CustomizePlusPlus.Core.Data;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace CustomizePlusPlus.UI.Windows.BoneMap;

/// <summary>
/// A bone's dot on the bone map: where it sits on its picture, in the picture's pixels. A handle draws no lines to other dots, nor does
/// an extra (<see cref="BoneMapSection.Extras"/>), which <see cref="BoneMapLayout.Place"/> marks.
/// </summary>
internal readonly record struct BoneMapSpot(string Bone, Vector2 Position, bool Handle = false, bool Extra = false);

/// <summary>
/// One picture of the bone map: its embedded image, its size in pixels and the bones it shows. A mirrored picture lists the left
/// side's bones; their right side twins sit mirrored across its middle.
/// </summary>
internal sealed record BoneMapSection(string Key, string Image, Vector2 Size, bool Mirrored, ImmutableArray<BoneMapSpot> Spots)
{
    /// <summary>
    /// Bones with no dot of their own, placed on the left side where they sit like <see cref="Spots"/>. While mirror editing is on, the
    /// right side twins' dots are left out and these show mirrored onto that half instead.
    /// </summary>
    public ImmutableArray<BoneMapSpot> Extras { get; init; } = [];
}

/// <summary> Where a picture is drawn: its top left in the map's area and its pixels' scale. </summary>
internal readonly record struct BoneMapPlacement(BoneMapSection Section, Vector2 Origin, float Scale);

/// <summary>
/// The template editor's bone map, copied from Instant Pose's <c>PoseMap</c>: Brio's posing artwork and bone positions, Instant Edit's
/// groin picture. The body's pictures, and a head picture for the face (<see cref="FaceSection"/>) chosen by the character's race.
/// Pure; the offline tests use it.
/// </summary>
internal static class BoneMapLayout
{
    /// <summary> The front of the body. The body (n_hara) sits on the dot between the feet: a handle. </summary>
    public static readonly BoneMapSection Body = new("body", "PoseBody", new Vector2(1270, 2160), true,
    [
        new("n_hara", new(635, 2110), true),
        new("j_kao", new(635, 200)),
        new("j_kubi", new(635, 325)),
        new("j_sebo_c", new(635, 440)),
        new("j_sebo_b", new(635, 620)),
        new("j_sebo_a", new(635, 760)),
        new("j_kosi", new(635, 870)),
        new("iv_shiri_l", new(350, 1160)),
        new("j_asi_a_l", new(530, 1120)),
        new("j_asi_b_l", new(530, 1410)),
        new("j_asi_c_l", new(530, 1530)),
        new("j_asi_d_l", new(530, 1900)),
        new("j_asi_e_l", new(530, 2000)),
        new("j_mune_l", new(520, 545)),
        new("j_sako_l", new(510, 425)),
        new("n_hkata_l", new(425, 420)),
        new("j_ude_a_l", new(423, 485)),
        new("j_ude_b_l", new(280, 730)),
        new("n_hhiji_l", new(355, 740)),
        new("j_te_l", new(140, 1045)),
    ])
    {
        Extras =
        [
            new("iv_c_mune_l", new(520, 560)),
            new("iv_nitoukin_l", new(375, 600)),
            new("iv_fukubu_phys", new(570, 700)),
            new("ya_fukubu_phys", new(570, 820)),
            new("ya_shiri_phys_l", new(370, 1240)),
            new("ya_daitai_phys_l", new(550, 1250)),
            new("iv_daitai_phys_l", new(470, 1290)),
        ],
    };

    /// <summary> Hair, skirt, armor and weapon bones on a clothed body. </summary>
    public static readonly BoneMapSection Armor = new("armor", "PoseArmor", new Vector2(1311, 2148), true,
    [
        new("j_kami_a", new(655.5f, 165)),
        new("j_kami_b", new(655.5f, 280)),
        new("j_kami_f_l", new(560, 165)),
        new("n_kataarmor_l", new(470, 450)),
        new("j_buki_sebo_l", new(550, 450)),
        new("j_buki2_kosi_l", new(477, 772)),
        new("j_buki_kosi_l", new(445, 850)),
        new("j_sk_s_a_l", new(433, 980)),
        new("j_sk_s_b_l", new(381, 1276)),
        new("j_sk_s_c_l", new(304, 1689)),
        new("j_sk_f_a_l", new(540, 980)),
        new("j_sk_f_b_l", new(520, 1300)),
        new("j_sk_f_c_l", new(470, 1750)),
        new("j_sk_b_a_l", new(604, 980)),
        new("j_sk_b_b_l", new(604, 1300)),
        new("j_sk_b_c_l", new(604, 1750)),
        new("n_hizasoubi_l", new(547, 1521)),
    ])
    {
        Extras =
        [
            new("j_ex_met_a", new(590, 90)),
            new("j_ex_met_b", new(520, 140)),
            new("j_ex_met_va", new(600, 220)),
            new("j_ex_top_a_l", new(520, 380)),
            new("j_ex_top_b_l", new(480, 600)),
            new("n_hijisoubi_l", new(230, 800)),
        ],
    };

    /// <summary> Both hands from the back, with the wrist and the weapon bone. </summary>
    public static readonly BoneMapSection Hands = new("hands", "PoseHand", new Vector2(2152, 1532), true,
    [
        new("j_oya_a_l", new(830, 1000)),
        new("j_oya_b_l", new(920, 830)),
        new("j_hito_a_l", new(645, 850)),
        new("j_hito_b_l", new(630, 540)),
        new("iv_hito_c_l", new(630, 250)),
        new("j_naka_a_l", new(440, 850)),
        new("j_naka_b_l", new(430, 540)),
        new("iv_naka_c_l", new(430, 250)),
        new("j_kusu_a_l", new(280, 850)),
        new("j_kusu_b_l", new(250, 540)),
        new("iv_kusu_c_l", new(250, 250)),
        new("j_ko_a_l", new(140, 920)),
        new("j_ko_b_l", new(120, 660)),
        new("iv_ko_c_l", new(80, 400)),
        new("n_hte_l", new(455, 1485)),
        new("j_te_l", new(450, 1320)),
        new("n_buki_l", new(450, 1100)),
    ])
    {
        Extras = [new("n_buki_tate_l", new(600, 1250))],
    };

    /// <summary> The toes IVCS adds, from above. </summary>
    public static readonly BoneMapSection Toes = new("toes", "PoseToes", new Vector2(2152, 773), true,
    [
        new("j_asi_e_l", new(600, 650)),
        new("iv_asi_oya_a_l", new(830, 400)),
        new("iv_asi_oya_b_l", new(830, 175)),
        new("iv_asi_hito_a_l", new(630, 420)),
        new("iv_asi_hito_b_l", new(630, 200)),
        new("iv_asi_naka_a_l", new(480, 460)),
        new("iv_asi_naka_b_l", new(450, 240)),
        new("iv_asi_kusu_a_l", new(330, 540)),
        new("iv_asi_kusu_b_l", new(310, 360)),
        new("iv_asi_ko_a_l", new(180, 620)),
        new("iv_asi_ko_b_l", new(160, 460)),
    ]);

    /// <summary>
    /// The groin bones IVCS adds, on the hips from the front. Laid out to be told apart rather than where they sit: the penis chain runs
    /// up the belly, the female bones down between the legs, front to back.
    /// </summary>
    public static readonly BoneMapSection Groin = new("groin", "PoseGroin", new Vector2(500, 420), true,
    [
        new("iv_ochinko_a", new(250, 235)),
        new("iv_ochinko_b", new(250, 195)),
        new("iv_ochinko_c", new(250, 155)),
        new("iv_ochinko_d", new(250, 115)),
        new("iv_ochinko_e", new(250, 75)),
        new("iv_ochinko_f", new(250, 35)),
        new("iv_kougan_l", new(190, 250)),
        new("iv_kuritto", new(250, 290)),
        new("iv_omanko", new(250, 340)),
        new("iv_inshin_l", new(195, 340)),
        new("iv_koumon", new(250, 390)),
        new("iv_koumon_l", new(195, 390)),
    ]);

    /// <summary> A tail from the side. </summary>
    public static readonly BoneMapSection Tail = new("tail", "PoseTail", new Vector2(1892, 1949), false,
    [
        new("n_sippo_a", new(216, 300)),
        new("n_sippo_b", new(570, 462)),
        new("n_sippo_c", new(1046, 885)),
        new("n_sippo_d", new(1177, 1380)),
        new("n_sippo_e", new(1727, 1807)),
    ]);

    // The head pictures: Brio's (GraphicalBonePosePositions.json at Etheirys/Brio fd01093), the face from the front with the
    // teeth and tongue as handles beside it. Each lists the left side and the middle; the right side mirrors across it.

    /// <summary> A Hyur, Elezen, Lalafell, Roegadyn or Au Ra face, with ears. </summary>
    public static readonly BoneMapSection HumanHead = new("human-head", "PoseHeadWithEars", new Vector2(917, 776), true,
    [
        new("j_mimi_l", new(102, 330)), new("n_ear_a_l", new(102, 390)), new("n_ear_b_l", new(102, 450)),
        new("j_f_mayu_l", new(250, 160)), new("j_f_mmayu_l", new(326, 175)), new("j_f_miken_01_l", new(380, 197)), new("j_f_miken_02_l", new(407, 211)),
        new("j_f_mabup_01_l", new(310, 200)), new("j_f_eye_l", new(310, 250)), new("j_f_mabdn_01_l", new(310, 300)),
        new("j_f_bero_01", new(750, 540), true), new("j_f_bero_02", new(750, 580), true), new("j_f_bero_03", new(750, 620), true),
        new("j_f_dmemoto_l", new(350, 450)), new("j_f_hoho_l", new(310, 390)), new("j_f_dhoho_l", new(310, 450)), new("j_f_shoho_l", new(310, 510)),
        new("j_f_hagukiup", new(310, 620), true), new("j_f_hagukidn", new(310, 660), true),
        new("j_f_uhana", new(458.5f, 294)), new("j_f_hana_l", new(420.5f, 420)),
        new("j_f_umlip_01_l", new(390, 490)), new("j_f_umlip_02_l", new(390, 520)), new("j_f_ulip_01_l", new(438, 490)), new("j_f_ulip_02_l", new(438, 520)),
        new("j_f_dlip_01_l", new(435, 610)), new("j_f_dlip_02_l", new(435, 580)), new("j_f_dmlip_01_l", new(390, 610)), new("j_f_dmlip_02_l", new(390, 580)),
        new("j_f_dslip_l", new(360, 570)), new("j_f_uslip_l", new(360, 540)),
        new("j_f_ago", new(458.5f, 700)),
    ])
    {
        Extras =
        [
            new("j_f_face", new(425, 110)),
            new("j_f_miken_l", new(380, 190)), new("j_f_dmiken_l", new(420, 225)), new("j_f_memoto", new(425, 262)),
            new("j_f_mab_l", new(230, 250)), new("j_f_eyepuru_l", new(310, 250)),
            new("j_f_umab_l", new(310, 205)), new("j_f_mabup_02out_l", new(268, 218)), new("j_f_mabup_03in_l", new(352, 218)),
            new("j_f_dmab_l", new(310, 295)), new("j_f_mabdn_02out_l", new(268, 282)), new("j_f_mabdn_03in_l", new(352, 282)),
            new("j_f_hana", new(420, 410)),
            new("j_f_lip_l", new(355, 555)),
            new("j_f_ulip_a", new(430, 505)), new("j_f_ulip_b", new(430, 537)), new("j_f_dlip_a", new(430, 595)), new("j_f_dlip_b", new(430, 627)),
            new("j_ago", new(420, 690)), new("j_f_dago", new(400, 735)),
        ],
    };

    /// <summary> A Miqo'te face, ears on top. </summary>
    public static readonly BoneMapSection MiqoteHead = new("miqote-head", "PoseHeadMiqote", new Vector2(1142, 1106), true,
    [
        new("j_mimi_l", new(142, 113)), new("n_ear_a_l", new(77, 183)), new("n_ear_b_l", new(77, 263)),
        new("j_f_mayu_l", new(311, 427)), new("j_f_mmayu_l", new(400, 457)),
        new("j_f_hagukiup", new(310, 970), true), new("j_f_hagukidn", new(310, 1010), true),
        new("j_f_miken_01_l", new(467, 482)), new("j_f_miken_02_l", new(509, 501)),
        new("j_f_mabup_01_l", new(395, 496)), new("j_f_eye_l", new(395, 548)), new("j_f_mabdn_01_l", new(395, 613)),
        new("j_f_bero_01", new(880, 870), true), new("j_f_bero_02", new(880, 920), true), new("j_f_bero_03", new(880, 970), true),
        new("j_f_dmemoto_l", new(440, 780)), new("j_f_hoho_l", new(395, 700)), new("j_f_dhoho_l", new(395, 780)), new("j_f_shoho_l", new(395, 860)),
        new("j_f_uhana", new(571, 617)), new("j_f_hana_l", new(540, 740)),
        new("j_f_umlip_01_l", new(500, 820)), new("j_f_umlip_02_l", new(500, 860)), new("j_f_ulip_01_l", new(545, 820)), new("j_f_ulip_02_l", new(545, 863)),
        new("j_f_dlip_01_l", new(545, 963)), new("j_f_dlip_02_l", new(545, 920)), new("j_f_dmlip_01_l", new(500, 963)), new("j_f_dmlip_02_l", new(500, 920)),
        new("j_f_ago", new(571, 1043)), new("j_f_uslip_l", new(460, 863)), new("j_f_dslip_l", new(460, 893)),
    ])
    {
        Extras =
        [
            new("j_f_face", new(530, 330)),
            new("j_f_miken_l", new(470, 470)), new("j_f_dmiken_l", new(515, 540)), new("j_f_memoto", new(530, 580)),
            new("j_f_mab_l", new(300, 548)), new("j_f_eyepuru_l", new(395, 548)),
            new("j_f_umab_l", new(395, 492)), new("j_f_mabup_02out_l", new(345, 510)), new("j_f_mabup_03in_l", new(445, 510)),
            new("j_f_dmab_l", new(395, 610)), new("j_f_mabdn_02out_l", new(345, 590)), new("j_f_mabdn_03in_l", new(445, 590)),
            new("j_f_hana", new(530, 720)),
            new("j_f_lip_l", new(455, 878)),
            new("j_f_ulip_a", new(530, 820)), new("j_f_ulip_b", new(530, 862)), new("j_f_dlip_a", new(530, 920)), new("j_f_dlip_b", new(530, 963)),
            new("j_ago", new(530, 1035)), new("j_f_dago", new(490, 1075)),
        ],
    };

    /// <summary> A Hrothgar face, with its whiskers and outer lips. </summary>
    public static readonly BoneMapSection HrothgarHead = new("hrothgar-head", "PoseHeadHroth", new Vector2(1393, 1383), true,
    [
        new("n_ear_a_l", new(145, 180)), new("n_ear_b_l", new(145, 280)),
        new("j_f_mayu_l", new(340, 453)), new("j_f_mmayu_l", new(445, 480)), new("j_f_miken_01_l", new(535, 520)), new("j_f_miken_02_l", new(587, 547)),
        new("j_f_mabup_01_l", new(469, 543)),
        new("j_f_hagukiup", new(310, 1230), true), new("j_f_hagukidn", new(310, 1270), true),
        new("j_f_eye_l", new(469, 620)), new("j_f_mabdn_01_l", new(469, 690)), new("j_f_hige_l", new(450, 910)),
        new("j_f_bero_01", new(1100, 1130), true), new("j_f_bero_02", new(1100, 1180), true), new("j_f_bero_03", new(1100, 1230), true),
        new("j_f_dmemoto_l", new(500, 1050)), new("j_f_hoho_l", new(470, 980)), new("j_f_dhoho_l", new(450, 1050)), new("j_f_shoho_l", new(450, 1110)),
        new("n_f_ulip_l", new(480, 1075)), new("n_f_lip_l", new(480, 1160)),
        new("j_f_uhana", new(696.5f, 850)), new("j_f_hana_l", new(656.5f, 920)), new("j_f_uago", new(696.5f, 1040)),
        new("j_f_ulip_01_l", new(670, 1066)), new("j_f_ulip_02_l", new(670, 1116)), new("j_f_umlip_01_l", new(620, 1066)), new("j_f_umlip_02_l", new(620, 1116)),
        new("j_f_dlip_01_l", new(670, 1261)), new("j_f_dlip_02_l", new(670, 1201)), new("j_f_dmlip_01_l", new(620, 1261)), new("j_f_dmlip_02_l", new(620, 1201)),
        new("j_f_uslip_l", new(570, 1126)), new("j_f_dslip_l", new(570, 1176)),
        new("j_f_ago", new(696.5f, 1317)),
    ])
    {
        Extras =
        [
            new("j_mimi_l", new(240, 90)),
            new("j_f_face", new(640, 350)),
            new("j_f_miken_l", new(540, 510)), new("j_f_dmiken_l", new(600, 590)), new("j_f_memoto", new(640, 720)),
            new("j_f_mab_l", new(370, 620)), new("j_f_eyepuru_l", new(469, 620)),
            new("j_f_umab_l", new(469, 548)), new("j_f_mabup_02out_l", new(415, 580)), new("j_f_mabup_03in_l", new(525, 580)),
            new("j_f_dmab_l", new(469, 692)), new("j_f_mabdn_02out_l", new(415, 660)), new("j_f_mabdn_03in_l", new(525, 660)),
            new("j_f_hana", new(640, 880)),
            new("j_f_lip_l", new(560, 1150)),
            new("j_f_ulip_a", new(640, 1080)), new("j_f_ulip_b", new(640, 1130)), new("j_f_ulip", new(640, 1180)),
            new("j_f_dlip_a", new(640, 1230)), new("j_f_dlip_b", new(640, 1280)), new("j_f_dlip", new(590, 1260)),
            new("j_ago", new(640, 1340)), new("j_f_dago", new(590, 1350)),
        ],
    };

    /// <summary> A Viera face; its ears' dots come from the skeleton (<see cref="FaceSection"/>). </summary>
    public static readonly BoneMapSection VieraHead = new("viera-head", "PoseHeadVieraFloppy", new Vector2(1054, 1041), true,
    [
        new("n_ear_a_l", new(234, 93)), new("n_ear_b_l", new(234, 160)),
        new("j_f_mayu_l", new(320, 590)), new("j_f_mmayu_l", new(395, 600)), new("j_f_miken_01_l", new(441, 610)), new("j_f_miken_02_l", new(485, 640)),
        new("j_f_mabup_01_l", new(400, 645)), new("j_f_eye_l", new(400, 683)),
        new("j_f_hagukiup", new(310, 960), true), new("j_f_hagukidn", new(310, 1000), true),
        new("j_f_mabdn_01_l", new(400, 727)),
        new("j_f_bero_01", new(750, 900), true), new("j_f_bero_02", new(750, 930), true), new("j_f_bero_03", new(750, 960), true),
        new("j_f_dmemoto_l", new(435, 850)), new("j_f_hoho_l", new(400, 800)), new("j_f_dhoho_l", new(400, 850)), new("j_f_shoho_l", new(400, 900)),
        new("j_f_uhana", new(527, 714)), new("j_f_hana_l", new(500, 827)),
        new("j_f_ulip_01_l", new(512, 864)), new("j_f_ulip_02_l", new(512, 894)), new("j_f_umlip_01_l", new(472, 864)), new("j_f_umlip_02_l", new(472, 894)),
        new("j_f_dlip_01_l", new(512, 975)), new("j_f_dlip_02_l", new(512, 945)), new("j_f_dmlip_01_l", new(472, 975)), new("j_f_dmlip_02_l", new(472, 945)),
        new("j_f_dslip_l", new(442, 925)), new("j_f_uslip_l", new(442, 885)),
        new("j_f_ago", new(527, 1010)),
    ])
    {
        Extras =
        [
            new("j_mimi_l", new(330, 215)),
            new("j_f_face", new(495, 470)),
            new("j_f_miken_l", new(445, 605)), new("j_f_dmiken_l", new(480, 660)), new("j_f_memoto", new(490, 690)),
            new("j_f_mab_l", new(335, 683)), new("j_f_eyepuru_l", new(400, 683)),
            new("j_f_umab_l", new(400, 640)), new("j_f_mabup_02out_l", new(365, 655)), new("j_f_mabup_03in_l", new(435, 655)),
            new("j_f_dmab_l", new(400, 727)), new("j_f_mabdn_02out_l", new(365, 712)), new("j_f_mabdn_03in_l", new(435, 712)),
            new("j_f_hana", new(495, 800)),
            new("j_f_lip_l", new(440, 905)),
            new("j_f_ulip_a", new(495, 860)), new("j_f_ulip_b", new(495, 890)), new("j_f_dlip_a", new(495, 945)), new("j_f_dlip_b", new(495, 975)),
            new("j_ago", new(470, 1000)), new("j_f_dago", new(440, 1030)),
        ],
    };

    /// <summary> A Viera's ear pairs (j_zera to j_zerd); each ear type's pair sits in the same spots on the picture. </summary>
    private static readonly ImmutableArray<char> VieraEarTypes = ['a', 'b', 'c', 'd'];

    /// <summary> The Viera head with each ear type's pair, built once. </summary>
    private static readonly Dictionary<char, BoneMapSection> VieraHeadsWithEars = VieraEarTypes.ToDictionary(type => type,
        type => VieraHead with
        {
            Key = $"viera-head-{type}",
            Spots = [.. VieraHead.Spots, new($"j_zer{type}_a_l", new(400, 155)), new($"j_zer{type}_b_l", new(90, 190))],
        });

    public static readonly ImmutableArray<BoneMapSection> FaceSections = [HumanHead, MiqoteHead, HrothgarHead, VieraHead];

    /// <summary>
    /// <see cref="Place"/>'s results by section key, side and mirror editing, so drawing doesn't rebuild them (and the twins' names)
    /// every frame.
    /// </summary>
    private static readonly ConcurrentDictionary<(string Key, bool SwapSides, bool MirrorEdit), BoneMapSpot[]> PlacedSpots = new();

    /// <summary> <see cref="Twin"/>'s results by bone. </summary>
    private static readonly ConcurrentDictionary<string, string?> Twins = new(StringComparer.Ordinal);

    /// <summary> <see cref="MapBones"/>'s results by face picture key. </summary>
    private static readonly ConcurrentDictionary<string, IReadOnlySet<string>> MapBonesByFace = new();

    /// <summary> The body picture's bones, both sides. </summary>
    private static readonly HashSet<string> BodyBones = Place(Body, false).Select(spot => spot.Bone).ToHashSet(StringComparer.Ordinal);

    /// <summary> The Body page's pictures. </summary>
    public static readonly ImmutableArray<BoneMapSection> Sections = [Body, Armor, Hands, Toes, Groin, Tail];

    /// <summary> A human's race and sex as its skeleton files name them (801 gives "c0801"), an empty string for 0 (not a human). </summary>
    public static string RaceCode(ushort raceSexId)
        => raceSexId == 0 ? string.Empty : $"c{raceSexId:D4}";

    /// <summary> The Viera ear type whose pair <paramref name="has"/> both bones of (j_zerX_a_l and j_zerX_b_l), the first of a to d, or '\0'. </summary>
    public static char VieraEars(Func<string, bool> has)
        => VieraEarTypes.FirstOrDefault(type => has($"j_zer{type}_a_l") && has($"j_zer{type}_b_l"));

    /// <summary>
    /// The picture of a face of <paramref name="race"/> (such as "c0801"): Miqo'te, Hrothgar and Viera have their own, every other race
    /// the human one. A Viera's shows the ear pair the skeleton has (<paramref name="has"/>).
    /// </summary>
    public static BoneMapSection FaceSection(string race, Func<string, bool> has)
    {
        switch (race)
        {
            case "c0701" or "c0801":
                return MiqoteHead;
            case "c1501" or "c1601":
                return HrothgarHead;
            case "c1701" or "c1801":
                return VieraEars(has) is var type and not '\0' ? VieraHeadsWithEars[type] : VieraHead;
            default:
                return HumanHead;
        }
    }

    /// <summary> The embedded image of <paramref name="section"/>, as the project file names it. </summary>
    public static string Resource(BoneMapSection section)
        => $"CustomizePlusPlus.Pose.{section.Image}.png";

    /// <summary> The bone on the other side ("_l" and "_r" endings), or null for a bone in the middle. </summary>
    public static string? Mirror(string bone)
        => bone.Length > 2 && bone[^2] == '_' ? bone[^1] switch { 'l' => bone[..^1] + "r", 'r' => bone[..^1] + "l", _ => null } : null;

    /// <summary> <see cref="Mirror"/>, worked out once per bone, so drawing doesn't build the names every frame. </summary>
    public static string? Twin(string bone)
        => Twins.GetOrAdd(bone, Mirror);

    /// <summary>
    /// Where a section's bones sit on its picture, in pixels: every spot and, on a mirrored picture, its twin across the middle. The left
    /// side's bones show on the picture's left, as in a mirror; <paramref name="swapSides"/> puts them on the right, as seen from the front.
    /// With <paramref name="mirrorEdit"/> (an edit of a left bone also writes its twin) a mirrored picture leaves the twins out and puts
    /// its <see cref="BoneMapSection.Extras"/> on their half instead, marked <see cref="BoneMapSpot.Extra"/>.
    /// </summary>
    public static IEnumerable<BoneMapSpot> Place(BoneMapSection section, bool swapSides, bool mirrorEdit = false)
    {
        foreach (var spot in section.Spots)
        {
            if (!section.Mirrored)
            {
                yield return spot;
                continue;
            }

            var across = Across(section, spot);
            yield return swapSides ? across : spot;
            if (!mirrorEdit && Mirror(spot.Bone) is { } twin)
                yield return (swapSides ? spot : across) with { Bone = twin };
        }

        if (!mirrorEdit || !section.Mirrored)
            yield break;

        foreach (var extra in section.Extras)
            yield return (swapSides ? extra : Across(section, extra)) with { Extra = true };
    }

    /// <summary> <see cref="Place"/>, worked out once per section, side and mirror editing. </summary>
    public static IReadOnlyList<BoneMapSpot> Placed(BoneMapSection section, bool swapSides, bool mirrorEdit = false)
        => PlacedSpots.GetOrAdd((section.Key, swapSides, mirrorEdit), _ => Place(section, swapSides, mirrorEdit).ToArray());

    /// <summary>
    /// Every bone a section's picture stands for: its spots on both sides and, with <paramref name="mirrorEdit"/>, its extras with their
    /// twins, whose dots are their left side's.
    /// </summary>
    public static IEnumerable<string> PageBones(BoneMapSection section, bool mirrorEdit)
    {
        foreach (var spot in Placed(section, false))
            yield return spot.Bone;

        if (!mirrorEdit || !section.Mirrored)
            yield break;

        foreach (var extra in section.Extras)
        {
            yield return extra.Bone;
            if (Mirror(extra.Bone) is { } twin)
                yield return twin;
        }
    }

    /// <summary>
    /// Which pictures besides the body <see cref="Layout"/> places: each one with a dot that <paramref name="shown"/> keeps, on either side,
    /// counting its extras with <paramref name="mirrorEdit"/>. A picture's bones that the body picture shows too (the hand, the foot) don't
    /// count, as they have a dot there.
    /// </summary>
    public static (bool Armor, bool Hands, bool Toes, bool Groin, bool Tail) Extras(Func<string, bool> shown, bool mirrorEdit = false)
    {
        bool Any(BoneMapSection section)
        {
            foreach (var spot in Placed(section, false))
            {
                if (!spot.Handle && !BodyBones.Contains(spot.Bone) && shown(spot.Bone))
                    return true;
            }

            if (mirrorEdit && section.Mirrored)
            {
                foreach (var extra in section.Extras)
                {
                    if (shown(extra.Bone) || (Mirror(extra.Bone) is { } twin && shown(twin)))
                        return true;
                }
            }

            return false;
        }

        return (Any(Armor), Any(Hands), Any(Toes), Any(Groin), Any(Tail));
    }

    /// <summary>
    /// Where each picture goes in an area of <paramref name="area"/> pixels, in columns like Brio's: the body, the armor picture when
    /// asked, then the hands, the toes, the groin and the tail stacked in one column, those asked for. Pictures keep their proportions
    /// and sit at the top.
    /// </summary>
    public static List<BoneMapPlacement> Layout(Vector2 area, float gap, bool armor, bool hands, bool toes, bool groin, bool tail)
    {
        List<BoneMapSection> stack = [];
        if (hands)
            stack.Add(Hands);
        if (toes)
            stack.Add(Toes);
        if (groin)
            stack.Add(Groin);
        if (tail)
            stack.Add(Tail);

        var columns = 1 + (armor ? 1 : 0) + (stack.Count > 0 ? 1 : 0);
        var width = Math.Max(1, (area.X - gap * (columns - 1)) / columns);
        var height = Math.Max(1, area.Y);
        var placements = new List<BoneMapPlacement> { Fit(Body, new Vector2(0, 0), new Vector2(width, height)) };
        var x = width + gap;
        if (armor)
        {
            placements.Add(Fit(Armor, new Vector2(x, 0), new Vector2(width, height)));
            x += width + gap;
        }

        //as wide as the column, or all of them smaller together when they would be too tall
        var gaps = gap * Math.Max(0, stack.Count - 1);
        var tall = stack.Sum(section => section.Size.Y * width / section.Size.X);
        var shrink = Math.Min(1, Math.Max(1, height - gaps) / Math.Max(1, tall));
        var y = 0f;
        foreach (var section in stack)
        {
            var scale = width / section.Size.X * shrink;
            var size = section.Size * scale;
            placements.Add(new BoneMapPlacement(section, new Vector2(x + (width - size.X) / 2, y), scale));
            y += size.Y + gap;
        }

        return placements;
    }

    /// <summary> Where a face's picture goes in an area of <paramref name="area"/> pixels: as large as fits, at the top. </summary>
    public static List<BoneMapPlacement> FaceLayout(BoneMapSection face, Vector2 area)
        => [Fit(face, Vector2.Zero, area)];

    /// <summary> Every bone with a dot on the Body or the Face page of a skeleton of <paramref name="race"/>, worked out once per face picture. </summary>
    public static IReadOnlySet<string> MapBones(string race, Func<string, bool> has)
    {
        var face = FaceSection(race, has);
        return MapBonesByFace.GetOrAdd(face.Key, _ => Sections.Append(face)
            .SelectMany(section => Place(section, false))
            .Select(spot => spot.Bone)
            .ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>
    /// The bones of <paramref name="bones"/> for the All bones page, grouped by family in the family order, only families that have
    /// some. In a family: edited ones first, then favourites, then the bone table's order and name.
    /// </summary>
    public static List<(BoneData.BoneFamily Family, List<string> Bones)> BoneGroups(IEnumerable<string> bones, Func<string, bool> edited,
        Func<string, bool> favorite)
        => bones.Distinct(StringComparer.Ordinal)
            .GroupBy(BoneData.GetBoneFamily)
            .OrderBy(group => (int)group.Key)
            .Select(group => (group.Key, group
                .OrderBy(bone => edited(bone) ? 0 : 1)
                .ThenBy(bone => favorite(bone) ? 0 : 1)
                .ThenBy(BoneData.GetBoneRanking)
                .ThenBy(bone => bone, StringComparer.Ordinal)
                .ToList()))
            .ToList();

    /// <summary> The index of the point of <paramref name="points"/> nearest <paramref name="mouse"/> within <paramref name="reach"/>, or -1. </summary>
    public static int Nearest(IReadOnlyList<Vector2> points, Vector2 mouse, float reach)
    {
        var best = -1;
        var bestDistance = reach * reach;
        for (var i = 0; i < points.Count; ++i)
        {
            var distance = Vector2.DistanceSquared(points[i], mouse);
            if (distance <= bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static BoneMapSpot Across(BoneMapSection section, BoneMapSpot spot)
        => spot with { Position = spot.Position with { X = section.Size.X - spot.Position.X } };

    private static BoneMapPlacement Fit(BoneMapSection section, Vector2 at, Vector2 box)
    {
        var scale = Math.Min(box.X / section.Size.X, box.Y / section.Size.Y);
        return new BoneMapPlacement(section, at + new Vector2((box.X - section.Size.X * scale) / 2, 0), scale);
    }
}
