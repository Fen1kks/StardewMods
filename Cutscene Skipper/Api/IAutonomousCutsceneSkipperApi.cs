namespace AutonomousCutsceneSkipper.Api;

/// <summary>Public SMAPI API exposed through ModRegistry.GetApi.</summary>
public interface IAutonomousCutsceneSkipperApi
{
    /// <summary>Register a fixed score for a custom event command.</summary>
    bool RegisterCommandWeight(string ownerModId, string commandName, int score);

    /// <summary>Register dynamic scoring logic for a custom event command.</summary>
    bool RegisterCommandScorer(string ownerModId, string commandName, Func<EventCommandContext, int> scorer);

    /// <summary>
    /// Register execution logic for a custom event command selected by the lookahead engine.
    /// Throw from the delegate to abort the skip and leave the event running.
    /// </summary>
    bool RegisterCommandExecutor(string ownerModId, string commandName, Action<EventCommandContext> executor);

    /// <summary>
    /// Register a branch selector. The first selector returning a valid index overrides normal scoring.
    /// Return null when the selector has no opinion for the current event.
    /// </summary>
    bool RegisterBranchSelector(string ownerModId, Func<BranchSelectionContext, int?> selector);
}

public sealed class EventCommandContext
{
    public EventCommandContext(
        string eventId,
        string locationName,
        string command,
        IReadOnlyList<string> tokens,
        int? branchIndex,
        string? branchLabel)
    {
        this.EventId = eventId;
        this.LocationName = locationName;
        this.Command = command;
        this.Tokens = tokens;
        this.BranchIndex = branchIndex;
        this.BranchLabel = branchLabel;
    }

    public string EventId { get; }

    public string LocationName { get; }

    public string Command { get; }

    public IReadOnlyList<string> Tokens { get; }

    public int? BranchIndex { get; }

    public string? BranchLabel { get; }
}

public sealed class BranchSelectionContext
{
    public BranchSelectionContext(string eventId, string locationName, IReadOnlyList<BranchOption> branches)
    {
        this.EventId = eventId;
        this.LocationName = locationName;
        this.Branches = branches;
    }

    public string EventId { get; }

    public string LocationName { get; }

    public IReadOnlyList<BranchOption> Branches { get; }
}

public sealed class BranchOption
{
    public BranchOption(int index, string label, int score, IReadOnlyList<string> commands)
    {
        this.Index = index;
        this.Label = label;
        this.Score = score;
        this.Commands = commands;
    }

    public int Index { get; }

    public string Label { get; }

    public int Score { get; }

    public IReadOnlyList<string> Commands { get; }
}
