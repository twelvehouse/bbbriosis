using Brio.Game.Clips;
using Brio.Game.GPose;
using Brio.Services;
using Brio.UI;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System;
using System.IO;

namespace Brio.Game.Chat;

public class CommandHandlerService : IDisposable
{
    private const string BriosisCommandName = "/briosis";

    private readonly ICommandManager _commandManager;
    private readonly IChatGui _chatGui;
    private readonly UIManager _uiManager;
    private readonly Mediator _mediator;
    private readonly SceneService _sceneService;
    private readonly ClipTimelineService _clipTimeline;
    private readonly GPoseService _gPoseService;
    private readonly string _dataFolder;

    public CommandHandlerService(ICommandManager commandManager, IChatGui chatGui, UIManager uiManager, Mediator mediator,
        SceneService sceneService, ClipTimelineService clipTimeline, GPoseService gPoseService, IDalamudPluginInterface pluginInterface)
    {
        _commandManager = commandManager;
        _chatGui = chatGui;
        _uiManager = uiManager;
        _mediator = mediator;
        _sceneService = sceneService;
        _clipTimeline = clipTimeline;
        _gPoseService = gPoseService;
        _dataFolder = Path.Combine(pluginInterface.GetPluginConfigDirectory(), "Data");

        _commandManager.AddHandler(BriosisCommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggles the Briosis window.",
            ShowInHelp = true,
        });
    }

    private void OnCommand(string command, string arguments)
    {
        if(arguments.Length == 0)
            arguments = "window";

        var argumentList = arguments.Split(' ', 2);

        switch(argumentList[0].ToLowerInvariant())
        {
            case "window":
                _uiManager.ToggleMainWindow();
                break;

            case "timeline":
                _uiManager.ToggleTimelineWindow();
                break;

            case "settings":
                _uiManager.ToggleSettingsWindow();
                break;

            case "about":
                _uiManager.ToggleWelcomeWindow();
                break;

            case "mcdf":
                _uiManager.ToggleMCDFWindow();
                break;

            case "mediator":
                _mediator.PrintSubscriberInfo();
                break;

            case "dev":
                DevScene(argumentList.Length > 1 ? argumentList[1].Trim() : "");
                break;

            case "help":
            default:
                PrintHelp();
                break;
        }

    }

    private void DevScene(string argument)
    {
        if(!_gPoseService.IsGPosing)
        {
            _chatGui.PrintError("[Briosis] Enter GPose first.");
            return;
        }

        var scenePath = Path.Combine(_dataFolder, "Debug", "dev.scene");
        if(argument == "save")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(scenePath)!);
            File.WriteAllBytes(scenePath, _sceneService.Serialize(_sceneService.CaptureScene()));
            _chatGui.Print($"[Briosis] Saved the dev scene to {scenePath}");
            return;
        }

        if(!File.Exists(scenePath))
        {
            _chatGui.PrintError("[Briosis] No dev scene yet. Set it up once and run /briosis dev save");
            return;
        }

        _sceneService.ImportScene(_sceneService.Deserialize(File.ReadAllBytes(scenePath)));

        if(argument.Length > 0)
        {
            var timelinePath = Path.Combine(_dataFolder, "Timelines", $"{argument}.json");
            if(!File.Exists(timelinePath) || !_clipTimeline.LoadJson(File.ReadAllText(timelinePath)))
                _chatGui.PrintError($"[Briosis] No timeline preset named {argument}");
        }

        _uiManager.OpenTimelineWindow();
        _chatGui.Print("[Briosis] Dev scene loaded.");
    }

    private void PrintHelp()
    {
        _chatGui.Print("Valid Briosis commands are:");
        _chatGui.Print("<none> - Toggle main Briosis window");
        _chatGui.Print("window - Toggle main Briosis window");
        _chatGui.Print("settings - Toggle Briosis settings window");
        _chatGui.Print("about - Toggle Briosis info window");
        _chatGui.Print("mcdf - Toggle Briosis MCDF window");
        _chatGui.Print("help - Print this help prompt");
    }

    public void Dispose()
    {
        _commandManager.RemoveHandler(BriosisCommandName);
    }
}
