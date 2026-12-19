using CustomizePlusPlus.Armatures.Services;
using CustomizePlusPlus.Core.Data;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace CustomizePlusPlus.Core.Services;

/// <summary> Runs the pose capture until it throws once: the first exception is reported and turns capture off. </summary>
internal sealed class CaptureGuard
{
    public bool IsDisabled { get; private set; }

    public void Run(Action capture, Action<Exception> report)
    {
        if (IsDisabled)
            return;

        try
        {
            capture();
        }
        catch (Exception ex)
        {
            IsDisabled = true;
            report(ex);
        }
    }
}

/// <summary>
/// One hook, on the render function Customize+ applies its transforms in, to capture the own character's rendered pose for the
/// editor's overlay. It changes nothing in the game.
/// </summary>
public class HookingService : IDisposable
{
    private readonly ISigScanner _sigScanner;
    private readonly IGameInteropProvider _hooker;
    private readonly PreviewSkeleton _previewSkeleton;
    private readonly RenderedPoseSnapshot _poseSnapshot;
    private readonly CapturePointProbe _probe;
    private readonly Logger _logger;
    private readonly CaptureGuard _captureGuard = new();
    private readonly CaptureGuard _probeGuard = new();
    private readonly Action _capture;
    private readonly Action<Exception> _reportCaptureFailure;
    private readonly Action _probeBefore;
    private readonly Action _probeAfter;
    private readonly Action<Exception> _reportProbeFailure;

    private Hook<RenderDelegate>? _renderManagerHook;

    private delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);

    public bool RenderHookFailed { get; private set; }

    public HookingService(
        ISigScanner sigScanner,
        IGameInteropProvider hooker,
        PreviewSkeleton previewSkeleton,
        RenderedPoseSnapshot poseSnapshot,
        CapturePointProbe probe,
        Logger logger)
    {
        _sigScanner = sigScanner;
        _hooker = hooker;
        _previewSkeleton = previewSkeleton;
        _poseSnapshot = poseSnapshot;
        _probe = probe;
        _logger = logger;
        _capture = () => _previewSkeleton.CapturePoses(_poseSnapshot);
        _reportCaptureFailure = ex => _logger.Error($"Capturing the rendered pose failed, the editor's overlay shows the pose before Customize+'s edits from now on:\n{ex}");
        _probeBefore = _probe.ReadBefore;
        _probeAfter = _probe.ReadAfter;
        _reportProbeFailure = ex => _logger.Error($"The debug read around the render function failed and is off until a reload:\n{ex}");

        ReloadHooks();
    }

    public void Dispose()
    {
        _renderManagerHook?.Disable();
        _renderManagerHook?.Dispose();
    }

    public void ReloadHooks()
    {
        RenderHookFailed = false;

        try
        {
            if (_renderManagerHook == null)
            {
                var renderAddress = _sigScanner.ScanText(Constants.RenderHookAddress);
                _renderManagerHook = _hooker.HookFromAddress<RenderDelegate>(renderAddress, OnRender);
                _logger.Debug("Render hook established");
            }

            _renderManagerHook.Enable();
        }
        catch (Exception e)
        {
            _logger.Error($"Failed to hook into the game: {e}");
            RenderHookFailed = true;
            throw;
        }
    }

    private nint OnRender(nint a1, nint a2, nint a3, int a4)
    {
        //Original first. Customize+ applies its transforms in its own detour of this function, before calling its Original: if its
        //detour runs before ours, ours is its Original; if ours runs first, its detour is ours. Either way Customize+ has applied by
        //the time our Original returns, so the pose captured here holds its edits whatever order the hooks were made in. Whether the
        //edits survive the game's own work in the function is not proven in game yet: the debug probe below reads both sides.
        //debug mode only: the selected bone as it was before and after, for the in-game check of that order (CapturePointProbe)
        var probing = _probe.IsArmed;
        if (probing)
            _probeGuard.Run(_probeBefore, _reportProbeFailure);

        var result = _renderManagerHook!.Original(a1, a2, a3, a4);
        _captureGuard.Run(_capture, _reportCaptureFailure);

        if (probing)
            _probeGuard.Run(_probeAfter, _reportProbeFailure);
        return result;
    }
}
