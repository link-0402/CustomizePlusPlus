using System.Runtime.InteropServices;
using CustomizePlusPlus.Templates;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Ctrl+Z undoes and Ctrl+Y (or Ctrl+Shift+Z, Ctrl+Alt+Z) redoes the template editor. Every editor window (the main window, the gizmo
/// overlay and its toolbar) calls <see cref="Handle"/> in its draw; the keys act on the next framework update when one of those windows
/// has the focus or no window has it (a click on the character), never while a field is being typed in or a control is held.
/// </summary>
/// <remarks>
/// The keys are read from Windows, not ImGui: Dalamud hands key presses other than modifiers to ImGui only while ImGui asks for text
/// input, and asking for it from a draw doesn't reliably last until the key arrives.
/// </remarks>
public sealed partial class EditorUndoHotkeys : IDisposable
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkY = 0x59;
    private const int VkZ = 0x5A;

    private readonly TemplateEditorManager _editorManager;
    private readonly IFramework _framework;
    private readonly IKeyState _keyState;

    //what the editor windows saw in the last frame, taken by the next framework update
    private bool _drawn;
    private bool _ownWindowFocused;
    private bool _anyWindowFocused;
    private bool _busy;

    private bool _zWasDown;
    private bool _yWasDown;

    public EditorUndoHotkeys(TemplateEditorManager editorManager, IFramework framework, IKeyState keyState)
    {
        _editorManager = editorManager;
        _framework = framework;
        _keyState = keyState;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    /// <summary> Notes from inside an editor window's draw whether it has the focus and whether a field or control is in use. </summary>
    public void Handle()
    {
        _drawn = true;
        _ownWindowFocused |= Im.Window.Focused(FocusedFlags.RootAndChildWindows | FocusedFlags.NoPopupHierarchy);
        _anyWindowFocused |= Im.Window.Focused(FocusedFlags.AnyWindow);
        //a field being typed in is the active item, and keeps its own Ctrl+Z
        _busy |= Im.Item.AnyActive;
    }

    /// <summary> Keeps the keys from acting on the next framework update, for a window in the middle of an edit (a gizmo drag). </summary>
    public void Block()
        => _busy = true;

    private void OnUpdate(IFramework framework)
    {
        var allowed = _drawn && !_busy && (_ownWindowFocused || !_anyWindowFocused)
            && _editorManager.IsEditorActive
            && !_editorManager.IsEditorPaused
            && _editorManager.IsCharacterFound
            && GameHasFocus()
            && !GameTextInputActive();
        _drawn = _ownWindowFocused = _anyWindowFocused = _busy = false;

        var zDown = IsDown(VkZ);
        var yDown = IsDown(VkY);
        var zPressed = zDown && !_zWasDown;
        var yPressed = yDown && !_yWasDown;
        _zWasDown = zDown;
        _yWasDown = yDown;

        if (!allowed || !IsDown(VkControl))
            return;

        //keep the keys from the game while they are ours
        _keyState[VirtualKey.Z] = false;
        _keyState[VirtualKey.Y] = false;

        var shift = IsDown(VkShift);
        var alt = IsDown(VkMenu);
        if (zPressed && !shift && !alt)
            _editorManager.Undo();
        else if ((zPressed && (shift || alt)) || (yPressed && !shift && !alt))
            _editorManager.Redo();
    }

    private static bool IsDown(int key)
        => (GetAsyncKeyState(key) & 0x8000) != 0;

    /// <summary> Whether the game's window is the one taking keys, so a Ctrl+Z typed in another program does nothing here. </summary>
    private static bool GameHasFocus()
    {
        var window = GetForegroundWindow();
        if (window == nint.Zero)
            return false;

        GetWindowThreadProcessId(window, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    /// <summary> Whether a game text field (chat, macros) is being typed in, where Ctrl+Z belongs to the text. </summary>
    private static unsafe bool GameTextInputActive()
    {
        var atkModule = RaptureAtkModule.Instance();
        return atkModule != null && atkModule->IsTextInputActive();
    }

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);
}
