using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Templates;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public class TemplatesTab : TwoPanelLayout, ITab<MainTabType>
{
    private readonly PluginConfiguration _configuration;
    private readonly TemplateEditorManager _templateEditorManager;

    public TemplatesTab(
        TemplateFileSystemDrawer drawer,
        TemplatePanel panel,
        TemplateHeader header,
        PluginConfiguration configuration,
        TemplateEditorManager templateEditorManager)
    {
        _configuration = configuration;
        _templateEditorManager = templateEditorManager;

        LeftHeader = drawer.Header;
        LeftFooter = drawer.Footer;
        LeftPanel = drawer;

        RightHeader = header;
        RightFooter = EmptyHeaderFooter.Instance;
        RightPanel = panel;
    }

    public override ReadOnlySpan<byte> Label
        => "Templates"u8;

    public MainTabType Identifier
        => MainTabType.Templates;

    protected override float MinimumWidth
        => LeftFooter.MinimumWidth;

    protected override float MaximumWidth
        => Im.Window.Width - 500 * Im.Style.GlobalScale;

    protected override void SetWidth(float width, ScalingMode mode)
        => _configuration.LunaUiConfiguration.TemplatesTabScale = new TwoPanelWidth(width, mode);

    public void DrawContent()
    {
        if (!_templateEditorManager.IsEditorActive)
        {
            Draw(_configuration.LunaUiConfiguration.TemplatesTabScale);
            return;
        }

        //while editing, only the editor at full width: no list, splitter or gap. The saved list width isn't touched,
        //so the list comes back as it was. Same id scope as Draw, so the right panel keeps its state.
        using var id = Im.Id.Push(Label);
        DrawRightGroup();
    }
}
