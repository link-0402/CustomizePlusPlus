using CustomizePlusPlus.UI.Windows.MainWindow;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;
using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin.Services;

namespace CustomizePlusPlus.Core.Services;

/// <summary> /c++ and /customize++ toggle the main window. Customize+ keeps /customize and /c+, profile commands included. </summary>
public class CommandService : IDisposable
{
    private readonly ICommandManager _commandManager;
    private readonly MainWindow _mainWindow;
    private readonly BoneEditorPanel _boneEditorPanel;
    private readonly MessageService _messageService;

    private static readonly string[] Commands = ["/customize++", "/c++"];

    public CommandService(
        ICommandManager commandManager,
        MainWindow mainWindow,
        BoneEditorPanel boneEditorPanel,
        MessageService messageService)
    {
        _commandManager = commandManager;
        _mainWindow = mainWindow;
        _boneEditorPanel = boneEditorPanel;
        _messageService = messageService;

        foreach (var command in Commands)
            _commandManager.AddHandler(command, new CommandInfo(OnMainCommand) { HelpMessage = "Toggles the Customize++ window." });
    }

    public void Dispose()
    {
        foreach (var command in Commands)
            _commandManager.RemoveHandler(command);
    }

    private void OnMainCommand(string command, string arguments)
    {
        //the window can't close while the editor is open
        if (_boneEditorPanel.IsEditorActive)
        {
            _messageService.NotificationMessage("Customize++ commands cannot be used when editor is active", NotificationType.Error);
            return;
        }

        _mainWindow.Toggle();
    }
}
