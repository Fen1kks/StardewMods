using AutonomousCutsceneSkipper.Api;

namespace AutonomousCutsceneSkipper.Heuristics;

/// <summary>Detects event commands that require real player input and should not be blindly skipped.</summary>
internal static class EventSafetyInspector
{
    private static readonly string[] ManualInputCommandNameFragments =
    {
        "askplayer",
        "birthdayselectionmenu",
        "selectionmenu",
        "showmenu",
        "input",
        "choose",
        "question",
        "quickquestion"
    };

    private static readonly string[] ManualInputBodyFragments =
    {
        "askplayer",
        "birthdayselectionmenu",
        "selectionmenu",
        "showmenu"
    };

    public static bool RequiresManualInput(
        IReadOnlyList<string> commands,
        string eventId,
        HeuristicSelection selection,
        out string reason)
    {
        reason = string.Empty;

        // If the lookahead engine produced a concrete branch, this route is considered resolved.
        if (selection.SelectedBranchIndex is not null)
            return false;

        if (ContainsManualInputMarker(eventId))
        {
            reason = $"event id '{eventId}' looks like an input event";
            return true;
        }

        foreach (string command in commands)
        {
            if (ContainsManualInputMarker(command))
            {
                reason = $"command '{command}' requires player input";
                return true;
            }
        }

        return false;
    }

    private static bool ContainsManualInputMarker(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (value.Contains("$q", StringComparison.OrdinalIgnoreCase)
            || value.Contains("$r", StringComparison.OrdinalIgnoreCase))
            return true;

        string commandName = ExternalCommandRegistry.GetCommandName(value);
        if (ManualInputCommandNameFragments.Any(fragment => commandName.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
            return true;

        // Some custom event frameworks use full namespaces in the command body.
        return ManualInputBodyFragments.Any(fragment => value.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }
}
