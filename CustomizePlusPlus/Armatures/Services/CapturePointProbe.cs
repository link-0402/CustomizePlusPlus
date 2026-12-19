using System.Globalization;
using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace CustomizePlusPlus.Armatures.Services;

/// <summary> A bone's model-space scale and translation just before the game's render function and just after it. </summary>
internal readonly record struct CapturePointReading(Vector3 BeforeScale, Vector3 BeforeTranslation, Vector3 AfterScale, Vector3 AfterTranslation)
{
    /// <summary> How far apart two values may be and still count as the same. </summary>
    public const float Tolerance = 1e-4f;

    public static CapturePointReading Of(hkQsTransformf before, hkQsTransformf after)
        => new(before.Scale.ToVector3(), before.Translation.ToVector3(), after.Scale.ToVector3(), after.Translation.ToVector3());

    /// <summary> Whether the bone left the render function changed: something inside it set the bone (Customize+'s detour, when it runs inside ours). </summary>
    public bool RenderChanged
        => !Near(BeforeScale, AfterScale) || !Near(BeforeTranslation, AfterTranslation);

    /// <summary> The scale after divided by the one before, per axis; NaN on an axis that was 0 before. </summary>
    public Vector3 ScaleRatio
        => new(Ratio(AfterScale.X, BeforeScale.X), Ratio(AfterScale.Y, BeforeScale.Y), Ratio(AfterScale.Z, BeforeScale.Z));

    public Vector3 TranslationDelta
        => AfterTranslation - BeforeTranslation;

    /// <summary> One line for the log and the debug tab, the working copy's (local) values of the bone next to the reading. </summary>
    public string Describe(string bone, BoneTransform? working)
    {
        var copy = working ?? new BoneTransform();
        return $"{bone}: before the render s {Show(BeforeScale)} t {Show(BeforeTranslation)}; after it s {Show(AfterScale)} t {Show(AfterTranslation)}"
             + $" (s after/before {Show(ScaleRatio)}, t moved {Show(TranslationDelta)}); working copy s {Show(copy.Scaling)} t {Show(copy.Translation)};"
             + $" the render {(RenderChanged ? "changed" : "did not change")} the bone";
    }

    private static bool Near(Vector3 a, Vector3 b)
        => MathF.Abs(a.X - b.X) <= Tolerance && MathF.Abs(a.Y - b.Y) <= Tolerance && MathF.Abs(a.Z - b.Z) <= Tolerance;

    private static float Ratio(float after, float before)
        => before == 0 ? float.NaN : after / before;

    private static string Show(Vector3 v)
        => string.Create(CultureInfo.InvariantCulture, $"({v.X:0.####}, {v.Y:0.####}, {v.Z:0.####})");
}

/// <summary>
/// Debug only, for the in-game check of where the pose capture reads: while debug mode is on and a bone is selected in the bone
/// editor, the render hook reads that bone's model-space transform on the shown character just before it calls the game's render
/// function, and again just after, where the capture reads. The State Monitoring tab shows the last reading; each newly selected
/// bone logs its first one. It changes nothing in the game, and nothing outside debug mode.
/// </summary>
public sealed unsafe class CapturePointProbe : IDisposable
{
    private readonly PluginConfiguration _configuration;
    private readonly EditorBoneFocus _focus;
    private readonly TemplateEditorManager _editor;
    private readonly PreviewSkeleton _previewSkeleton;
    private readonly IFramework _framework;
    private readonly Logger _logger;
    private readonly object _lock = new();

    private ModelBone? _bone;
    private hkQsTransformf _before;
    private nint _beforeModel;
    private bool _logPending;
    private CapturePointReading? _last;

    public CapturePointProbe(PluginConfiguration configuration, EditorBoneFocus focus, TemplateEditorManager editor, PreviewSkeleton previewSkeleton,
        IFramework framework, Logger logger)
    {
        _configuration = configuration;
        _focus = focus;
        _editor = editor;
        _previewSkeleton = previewSkeleton;
        _framework = framework;
        _logger = logger;

        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    /// <summary> Whether the render hook reads around the game's render function. </summary>
    public bool IsArmed
        => _bone != null;

    /// <summary> The bone read, null while not armed. </summary>
    public string? BoneName
        => _bone?.BoneName;

    /// <summary> The last reading of <see cref="BoneName"/>, null before the first. </summary>
    internal CapturePointReading? Last
    {
        get
        {
            lock (_lock)
                return _last;
        }
    }

    /// <summary> The working copy's transform of <paramref name="boneName"/>, null when it doesn't edit the bone or no editor is open. </summary>
    internal BoneTransform? WorkingBone(string boneName)
        => _editor.CurrentlyEditedTemplate?.Bones.GetValueOrDefault(boneName);

    /// <summary> Whether the probe reads: debug mode on, the bone editor open on a read skeleton, a bone selected. </summary>
    internal static bool ShouldArm(bool debugMode, bool skeletonShown, string? selectedBone)
        => debugMode && skeletonShown && selectedBone != null;

    /// <summary> In the render hook, just before it calls the game's render function. </summary>
    internal void ReadBefore()
    {
        _beforeModel = 0;
        if (_bone is not { } bone)
            return;

        var model = _previewSkeleton.ShownModel();
        if (model == null)
            return;

        _before = bone.GetGameTransform(model, ModelBone.PoseType.Model);
        _beforeModel = (nint)model;
    }

    /// <summary> In the render hook, just after the game's render function returned, where the pose capture reads. </summary>
    internal void ReadAfter()
    {
        if (_bone is not { } bone || _beforeModel == 0)
            return;

        var model = _previewSkeleton.ShownModel();
        if ((nint)model != _beforeModel)
            return;

        var after = bone.GetGameTransform(model, ModelBone.PoseType.Model);
        if (_before.Equals(Constants.NullTransform) || after.Equals(Constants.NullTransform))
            return;

        var reading = CapturePointReading.Of(_before, after);
        lock (_lock)
            _last = reading;

        if (!_logPending)
            return;

        _logPending = false;
        _logger.Information($"Pose capture point: {reading.Describe(bone.BoneName, WorkingBone(bone.BoneName))}");
    }

    private void OnUpdate(IFramework _)
    {
        var selected = _focus.SelectedBoneName;
        var armature = _editor.PreviewArmature;
        ModelBone? bone = null;
        if (ShouldArm(_configuration.DebuggingModeEnabled, armature != null, selected))
            bone = _bone != null && _bone.BoneName == selected && ReferenceEquals(_bone.MasterArmature, armature)
                ? _bone
                : armature!.GetAllBones().FirstOrDefault(b => b.BoneName == selected);

        if (bone == _bone)
            return;

        _bone = bone;
        _logPending = bone != null;
        lock (_lock)
            _last = null;
    }
}
