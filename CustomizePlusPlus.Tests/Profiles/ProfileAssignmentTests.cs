using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Enums;
using Penumbra.GameData.Enums;
using Xunit;
using AppliesTo = CustomizePlusPlus.Profiles.ProfileAssignment.AppliesTo;
using CharacterState = CustomizePlusPlus.Profiles.ProfileAssignment.CharacterState;
using PickerGroup = CustomizePlusPlus.Profiles.ProfileAssignment.PickerGroup;
using SwitchBlock = CustomizePlusPlus.Profiles.ProfileAssignment.SwitchBlock;

namespace CustomizePlusPlus.Tests.Profiles;

/// <summary> The profile panel's "Applies to" rules, character statuses and nearby-list groups. </summary>
public class ProfileAssignmentTests
{
    [Theory]
    [InlineData(false, false, AppliesTo.Characters)]
    [InlineData(true, false, AppliesTo.LocalPlayer)]
    [InlineData(false, true, AppliesTo.AllPlayers)]
    [InlineData(true, true, AppliesTo.LocalPlayer)]
    public void CurrentMode_FollowsTheRolesHeld(bool localPlayer, bool allPlayers, AppliesTo expected)
        => Assert.Equal(expected, ProfileAssignment.CurrentMode(localPlayer, allPlayers));

    [Fact]
    public void CanSwitch_ToTheCurrentMode_IsNeverBlocked()
    {
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.Characters, false, false, true, true, true));
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.LocalPlayer, true, false, true, false, true));
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.AllPlayers, false, true, true, true, false));
    }

    [Fact]
    public void CanSwitch_WithEverythingDisabled_IsAllowed()
    {
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.LocalPlayer, false, false, false, false, false));
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.AllPlayers, true, false, false, false, false));
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.Characters, true, true, false, false, false));
    }

    [Fact]
    public void CanSwitch_AnEnabledProfile_IsBlocked_IncludingBackToCharacters()
    {
        Assert.Equal(SwitchBlock.ProfileEnabled, ProfileAssignment.CanSwitch(AppliesTo.LocalPlayer, false, false, true, false, false));
        Assert.Equal(SwitchBlock.ProfileEnabled, ProfileAssignment.CanSwitch(AppliesTo.Characters, true, false, true, false, false));
        Assert.Equal(SwitchBlock.ProfileEnabled, ProfileAssignment.CanSwitch(AppliesTo.Characters, false, true, true, false, false));
    }

    [Fact]
    public void CanSwitch_TakingARoleAnotherEnabledProfileHolds_NamesThatRole()
    {
        Assert.Equal(SwitchBlock.LocalPlayerHolderEnabled, ProfileAssignment.CanSwitch(AppliesTo.LocalPlayer, false, false, false, true, true));
        Assert.Equal(SwitchBlock.AllPlayersHolderEnabled, ProfileAssignment.CanSwitch(AppliesTo.AllPlayers, false, false, false, true, true));
    }

    [Fact]
    public void CanSwitch_OnlyLooksAtTheRolesItTouches()
    {
        //from characters to "any character I log in as" leaves the all-players role alone
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.LocalPlayer, false, false, false, false, true));
        Assert.Equal(SwitchBlock.None, ProfileAssignment.CanSwitch(AppliesTo.Characters, false, true, false, true, false));
    }

    [Fact]
    public void CanSwitch_BetweenTheTwoRoles_ReportsEveryReason()
        => Assert.Equal(SwitchBlock.ProfileEnabled | SwitchBlock.AllPlayersHolderEnabled,
            ProfileAssignment.CanSwitch(AppliesTo.AllPlayers, true, false, true, false, true));

    [Fact]
    public void Status_ProfileOff_WinsOverEverything()
    {
        Assert.Equal(CharacterState.ProfileOff, ProfileAssignment.Status(false, (false, ProfileType.Temporary)));
        Assert.Equal(CharacterState.ProfileOff, ProfileAssignment.Status(false, null));
    }

    [Theory]
    [InlineData(ProfileType.Normal)]
    [InlineData(ProfileType.Editor)]
    [InlineData(ProfileType.Temporary)]
    public void Status_ThisProfileFirst_IsApplied(ProfileType type)
        => Assert.Equal(CharacterState.Applied, ProfileAssignment.Status(true, (true, type)));

    [Theory]
    [InlineData(ProfileType.Editor, CharacterState.EditorPreview)]
    [InlineData(ProfileType.Temporary, CharacterState.TemporaryProfile)]
    [InlineData(ProfileType.Normal, CharacterState.Overridden)]
    public void Status_AnotherProfileFirst_SaysWhichKind(ProfileType type, CharacterState expected)
        => Assert.Equal(expected, ProfileAssignment.Status(true, (false, type)));

    [Fact]
    public void Status_NothingApplies_IsNotApplied()
        => Assert.Equal(CharacterState.NotApplied, ProfileAssignment.Status(true, null));

    [Theory]
    [InlineData(IdentifierType.Player, false, PickerGroup.Players)]
    [InlineData(IdentifierType.Retainer, false, PickerGroup.Yours)]
    [InlineData(IdentifierType.Owned, true, PickerGroup.Yours)]
    [InlineData(IdentifierType.Owned, false, PickerGroup.None)]
    [InlineData(IdentifierType.Npc, false, PickerGroup.Npcs)]
    [InlineData(IdentifierType.Special, false, PickerGroup.None)]
    [InlineData(IdentifierType.UnkObject, false, PickerGroup.None)]
    [InlineData(IdentifierType.Invalid, false, PickerGroup.None)]
    public void GroupOf_LeavesOutWhatProfilesIgnore(IdentifierType type, bool ownedByLocalPlayer, PickerGroup expected)
        => Assert.Equal(expected, ProfileAssignment.GroupOf(type, ownedByLocalPlayer));
}
