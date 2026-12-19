using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using CustomizePlusPlus.UI.Windows.BoneMap;
using CustomizePlusPlus.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using Penumbra.GameData.Interop;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private static readonly Vector4 AxisXHeaderColor = new(0.80f, 0.28f, 0.28f, 0.28f);
    private static readonly Vector4 AxisYHeaderColor = new(0.35f, 0.72f, 0.35f, 0.24f);
    private static readonly Vector4 AxisZHeaderColor = new(0.32f, 0.52f, 0.95f, 0.26f);

    private static readonly Vector4 AxisXCellColor = new(0.80f, 0.28f, 0.28f, 0.08f);
    private static readonly Vector4 AxisYCellColor = new(0.35f, 0.72f, 0.35f, 0.07f);
    private static readonly Vector4 AxisZCellColor = new(0.32f, 0.52f, 0.95f, 0.08f);
    private static readonly Vector4 AxisXEditedCellColor = new(0.80f, 0.28f, 0.28f, 0.18f);
    private static readonly Vector4 AxisYEditedCellColor = new(0.35f, 0.72f, 0.35f, 0.16f);
    private static readonly Vector4 AxisZEditedCellColor = new(0.32f, 0.52f, 0.95f, 0.18f);

    //private readonly TemplateFileSystemSelector _templateFileSystemSelector;
    private readonly TemplateFileSystem _fileSystem;
    private readonly TemplateEditorManager _editorManager;
    private readonly PluginConfiguration _configuration;
    private readonly PopupSystem _popupSystem;
    private readonly EditorBoneFocus _boneFocus;
    private readonly ActorObjectManager _objectManager;
    private readonly BoneMapView _mapView;
    private readonly EditorUndoHotkeys _undoHotkeys;
    private readonly Logger _logger;

    //read from the configuration every time, the on-screen bone gizmo switches change it too
    private BoneAttribute _editingAttribute
    {
        get => _configuration.EditorConfiguration.EditorMode;
        set => _configuration.EditorConfiguration.EditorMode = value;
    }

    private int _precision;

    private bool _isShowLiveBones;
    private bool _isMirrorModeEnabled;

    private bool _openSavePopup;

    private bool _isUnlocked = false;

    private string _boneSearch = string.Empty;

    private float _propagateButtonXPos = 0;
    private float _parentRowScreenPosY = 0;

    //the inspector widget whose activation opened the pending undo step
    private ImSharp.ImGuiId? _editWidget;
    //a widget activated this frame; its undo step opens once the row's changes are applied
    private bool _editBeginPending;

    //the selected bones' values when the inspector edit in progress first changed them, and the selection they were taken for
    private Dictionary<string, BoneTransform>? _editStarts;
    private int _editStartsVersion;

    // favorite bone stuff
    private HashSet<string> _favoriteBones;

    private string? _pendingClipboardText;
    private string? _pendingImportText;
    public bool HasChanges => _editorManager.HasChanges;
    public bool IsEditorActive => _editorManager.IsEditorActive;
    public bool IsEditorPaused => _editorManager.IsEditorPaused;
    public bool IsCharacterFound => _editorManager.IsCharacterFound;

    public BoneEditorPanel(
        // TemplateFileSystemSelector templateFileSystemSelector,
        TemplateFileSystem fileSystem,
        TemplateEditorManager editorManager,
        PluginConfiguration configuration,
        PopupSystem popupSystem,
        EditorBoneFocus boneFocus,
        ActorObjectManager objectManager,
        ITextureProvider textures,
        EditorUndoHotkeys undoHotkeys,
        Logger logger)
    {
        //   _templateFileSystemSelector = templateFileSystemSelector;
        _fileSystem = fileSystem;
        _editorManager = editorManager;
        _configuration = configuration;
        _popupSystem = popupSystem;
        _boneFocus = boneFocus;
        _objectManager = objectManager;
        _mapView = new BoneMapView(textures);
        _undoHotkeys = undoHotkeys;
        _logger = logger;
        _isShown = IsShown;
        _isEdited = IsEdited;
        _parentOf = ParentOf;
        _isFavorite = name => _favoriteBones.Contains(name);
        _skeletonHas = SkeletonHas;
        _isSelected = boneFocus.IsSelected;
        _isMirrorTwin = _mirrorTwins.Contains;
        _twinOf = TwinOf;
        _isKnownBone = name => _liveBones.Contains(name) || _rows.ContainsKey(name);

        _isShowLiveBones = configuration.EditorConfiguration.ShowLiveBones;
        _isMirrorModeEnabled = configuration.EditorConfiguration.BoneMirroringEnabled;
        _precision = configuration.EditorConfiguration.EditorValuesPrecision;
        _favoriteBones = new HashSet<string>(_configuration.EditorConfiguration.FavoriteBones);
    }

    public bool EnableEditor(Template template)
    {
        if (_editorManager.EnableEditor(template))
        {
            //_editorManager.SetLimitLookupToOwned(_configuration.EditorConfiguration.LimitLookupToOwnedObjects);
            return true;
        }

        return false;
    }

    /// <summary> Why the editor can't start on the template now, null if it can. </summary>
    public string? StartRefusal(Template template)
        => _editorManager.StartRefusal(template);

    /// <summary> Why the last start failed, null once one worked. </summary>
    public string? LastStartFailure
        => _editorManager.LastStartFailure;

    public bool DisableEditor()
    {
        if (!_editorManager.HasChanges)
            return _editorManager.DisableEditor();

        if (_editorManager.HasChanges && !IsEditorActive)
            throw new Exception("Invalid state in BoneEditorPanel: has changes but editor is not active");

        _openSavePopup = true;

        return false;
    }
}
