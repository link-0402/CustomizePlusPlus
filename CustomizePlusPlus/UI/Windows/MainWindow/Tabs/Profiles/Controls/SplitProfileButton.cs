using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Templates;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Profiles.Controls;

public sealed class SplitProfileButton(
    ProfileFileSystem fileSystem,
    ProfileManager profileManager,
    TemplateEditorManager editorManager,
    MessageService messageService) : BaseIconButton<AwesomeIcon>
{
    private readonly WeakReference<Profile> _profile = new(null!);
    private readonly HashSet<BoneData.BoneFamily> _families = new();
    private IReadOnlyList<(BoneData.BoneFamily Family, int Count)> _counts = [];
    private string _name = string.Empty;
    private bool _nameEdited;
    private bool _removeFromSource;

    private Profile? SelectedProfile
        => fileSystem.Selection.Selection?.GetValue<Profile>();

    public override AwesomeIcon Icon
        => FontAwesomeIcon.Cut;

    public override bool HasTooltip
        => true;

    public override bool Enabled
        => SelectedProfile is { IsTemporary: false } && !editorManager.IsEditorActive;

    public override void DrawTooltip()
    {
        var profile = SelectedProfile;
        if (profile == null)
            Im.Text("No profile selected."u8);
        else if (profile.IsTemporary)
            Im.Text("Temporary profiles cannot be split."u8);
        else if (editorManager.IsEditorActive)
            Im.Text("Close the template editor before splitting a profile."u8);
        else
            Im.Text("Split bone regions of the selected profile into a new profile."u8);
    }

    public override void OnClick()
    {
        var profile = SelectedProfile;
        if (profile == null)
            return;

        _profile.SetTarget(profile);
        _counts = ProfileSplit.CountFamilies(profile.Templates);
        _families.Clear();
        _name = ProfileSplit.ProfileName(profile.Name, _families);
        _nameEdited = false;
        _removeFromSource = false;
        Im.Popup.Open("##SplitProfile"u8);
    }

    protected override void PostDraw()
    {
        using var popup = Im.Popup.Begin("##SplitProfile"u8);
        if (!popup)
            return;

        //the footer draws with no item spacing or rounding
        using var style = Im.Style.PushDefault();
        if (!_profile.TryGetTarget(out var profile) || Im.Keyboard.IsPressed(Key.Escape))
        {
            Im.Popup.CloseCurrent();
            return;
        }

        Im.Item.SetNextWidth(300 * Im.Style.GlobalScale);
        if (Im.Input.Text("##SplitProfileName"u8, ref _name, "New Profile Name..."u8, maxLength: 128))
            _nameEdited = true;

        if (_counts.Count == 0)
            Im.Text("This profile has no bone edits."u8);

        var familiesChanged = false;
        foreach (var (family, count) in _counts)
        {
            var ticked = _families.Contains(family);
            if (!Im.Checkbox($"{family} ({count})##{family}", ref ticked))
                continue;

            if (ticked)
                _families.Add(family);
            else
                _families.Remove(family);
            familiesChanged = true;
        }

        if (familiesChanged && !_nameEdited)
            _name = ProfileSplit.ProfileName(profile.Name, _families);

        Im.Separator();
        using (Im.Disabled(profile.IsWriteProtected))
        {
            Im.Checkbox("Remove split bones from this profile"u8, ref _removeFromSource);
        }

        Im.Tooltip.OnHover(HoveredFlags.AllowWhenDisabled, profile.IsWriteProtected
            ? "This profile is write-protected, so the bones can only be copied."
            : "Off: the bones are copied and this profile stays as it is.\nOn: the bones leave this profile. Templates other profiles use or that are write-protected are swapped for a copy without them.");

        Im.Text("Only one profile applies to a character, so the new profile starts disabled."u8, Im.Color.Get(ImGuiColor.TextDisabled));

        var noFamilies = _families.Count == 0;
        var noName = _name.Trim().Length == 0;
        var tooltip = noFamilies ? "Tick at least one bone region." : noName ? "Enter a name for the new profile." : "Create the new profile.";
        if (UiHelpers.DrawDisabledButton("Split", Vector2.Zero, tooltip, noFamilies || noName))
        {
            Split(profile);
            Im.Popup.CloseCurrent();
        }

        Im.Line.Same();
        if (Im.Button("Cancel"u8))
            Im.Popup.CloseCurrent();
    }

    private void Split(Profile profile)
    {
        try
        {
            var created = profileManager.SplitByBoneFamilies(profile, _families, _name.Trim(), _removeFromSource && !profile.IsWriteProtected);
            if (created == null)
                messageService.NotificationMessage("The selected bone regions have no bones in this profile.", NotificationType.Warning, false);
        }
        catch (Exception ex)
        {
            messageService.NotificationMessage(ex, $"Could not split profile {profile.Name}.", NotificationType.Error, false);
        }
    }
}
