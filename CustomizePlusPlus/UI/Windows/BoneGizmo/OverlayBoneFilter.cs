using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Which bones the overlay draws dots for on the preview character.
/// </summary>
public enum OverlayBoneFilterMode
{
    /// <summary> The main body and face bones of <see cref="OverlayBoneFilter.MainBones"/>. </summary>
    Main,

    /// <summary> The bones of one <see cref="BoneData.BoneFamily"/>. </summary>
    Area,

    /// <summary> Only the selected bone (and its twin while mirroring). </summary>
    SelectedOnly,

    /// <summary> Every bone of the skeleton. </summary>
    All,
}

/// <summary>
/// Decides which bones the overlay shows, so big modded skeletons don't bury the character in dots.
/// </summary>
public static class OverlayBoneFilter
{
    /// <summary>
    /// Longest parent chain walked looking for a shown ancestor, against cycles and endless physics chains.
    /// </summary>
    public const int MaxAncestorDepth = 64;

    /// <summary>
    /// Bones shown in <see cref="OverlayBoneFilterMode.Main"/>: the body chain, then the key face bones of both the
    /// pre-Dawntrail and the Dawntrail face skeletons (usually a character has only one of the two, see <see cref="DawntrailFaceBones"/>).
    /// </summary>
    public static readonly IReadOnlySet<string> MainBones = new HashSet<string>(StringComparer.Ordinal)
    {
        //body
        "n_hara", "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao",
        "j_mune_l", "j_mune_r", "j_sako_l", "j_sako_r",
        "j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r", "j_te_l", "j_te_r",
        "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r", "j_asi_c_l", "j_asi_c_r", "j_asi_d_l", "j_asi_d_r",

        //face, both generations
        "j_f_hana", "j_f_hoho_l", "j_f_hoho_r", "j_mimi_l", "j_mimi_r",

        //face, before Dawntrail
        "j_f_eye_l", "j_f_eye_r", "j_f_mayu_l", "j_f_mayu_r", "j_f_lip_l", "j_f_lip_r", "j_ago",

        //face, Dawntrail
        "j_f_mab_l", "j_f_mab_r", "j_f_mmayu_l", "j_f_mmayu_r", "j_f_uslip_l", "j_f_uslip_r", "j_f_ago",
    };

    /// <summary>
    /// The Dawntrail counterpart of each pre-Dawntrail face bone in <see cref="MainBones"/>. Some skeletons (modded faces) carry both
    /// generations; Main then shows only the Dawntrail one, as the two would draw doubled dots.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> DawntrailFaceBones = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["j_f_eye_l"] = "j_f_mab_l",
        ["j_f_eye_r"] = "j_f_mab_r",
        ["j_f_lip_l"] = "j_f_uslip_l",
        ["j_f_lip_r"] = "j_f_uslip_r",
        ["j_ago"] = "j_f_ago",
    };

    /// <summary>
    /// Whether the overlay shows <paramref name="boneName"/>. The selected bone and its twin are always shown so the
    /// gizmo never loses its bone.
    /// </summary>
    /// <param name="boneFamily"> Family of <paramref name="boneName"/>, only read in <see cref="OverlayBoneFilterMode.Area"/>. </param>
    /// <param name="hasBone"> Whether the skeleton has a bone of that name, for <see cref="DawntrailFaceBones"/>; null shows both generations. </param>
    public static bool Shows(
        OverlayBoneFilterMode mode,
        BoneData.BoneFamily areaFamily,
        string boneName,
        BoneData.BoneFamily boneFamily,
        string? selectedName,
        string? selectedTwinName,
        Func<string, bool>? hasBone = null)
    {
        if (boneName == selectedName || boneName == selectedTwinName)
            return true;

        return mode switch
        {
            OverlayBoneFilterMode.Main => MainBones.Contains(boneName)
                && !(hasBone != null && DawntrailFaceBones.TryGetValue(boneName, out var newer) && hasBone(newer)),
            OverlayBoneFilterMode.Area => boneFamily == areaFamily,
            OverlayBoneFilterMode.SelectedOnly => false,
            _ => true,
        };
    }

    /// <summary>
    /// The closest ancestor of <paramref name="bone"/> that <paramref name="isShown"/> accepts, null if none within
    /// <paramref name="maxDepth"/> steps. Lets a culled skeleton still draw as one connected skeleton.
    /// </summary>
    public static T? NearestShownAncestor<T>(T bone, Func<T, T?> parentOf, Func<T, bool> isShown, int maxDepth = MaxAncestorDepth)
        where T : class
    {
        var current = parentOf(bone);
        for (var depth = 0; current != null && depth < maxDepth; ++depth)
        {
            if (isShown(current))
                return current;

            current = parentOf(current);
        }

        return null;
    }
}
