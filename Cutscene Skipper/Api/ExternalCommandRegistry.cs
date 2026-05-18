using StardewModdingAPI;

namespace AutonomousCutsceneSkipper.Api;

internal sealed class ExternalCommandRegistry
{
    private readonly IMonitor monitor;
    private readonly List<RegisteredCommandScorer> scorers = new();
    private readonly List<RegisteredCommandExecutor> executors = new();
    private readonly List<RegisteredBranchSelector> branchSelectors = new();

    public ExternalCommandRegistry(IMonitor monitor)
    {
        this.monitor = monitor;
    }

    public bool RegisterCommandScorer(string ownerModId, string commandName, Func<EventCommandContext, int> scorer)
    {
        if (!IsValidRegistration(ownerModId, commandName) || scorer is null)
            return false;

        this.scorers.Add(new RegisteredCommandScorer(ownerModId, NormalizeCommandName(commandName), scorer));
        this.monitor.Log($"Registered custom command scorer '{commandName}' from {ownerModId}.", LogLevel.Trace);
        return true;
    }

    public bool RegisterCommandExecutor(string ownerModId, string commandName, Action<EventCommandContext> executor)
    {
        if (!IsValidRegistration(ownerModId, commandName) || executor is null)
            return false;

        this.executors.Add(new RegisteredCommandExecutor(ownerModId, NormalizeCommandName(commandName), executor));
        this.monitor.Log($"Registered custom command executor '{commandName}' from {ownerModId}.", LogLevel.Trace);
        return true;
    }

    public bool RegisterBranchSelector(string ownerModId, Func<BranchSelectionContext, int?> selector)
    {
        if (string.IsNullOrWhiteSpace(ownerModId) || selector is null)
            return false;

        this.branchSelectors.Add(new RegisteredBranchSelector(ownerModId, selector));
        this.monitor.Log($"Registered branch selector from {ownerModId}.", LogLevel.Trace);
        return true;
    }

    public int ScoreCustomCommand(EventCommandContext context)
    {
        string commandName = GetCommandName(context.Command);
        int score = 0;

        foreach (RegisteredCommandScorer scorer in this.scorers.Where(entry => entry.CommandName == commandName))
        {
            try
            {
                score += scorer.Scorer(context);
            }
            catch (Exception ex)
            {
                this.monitor.Log($"Custom scorer '{commandName}' from {scorer.OwnerModId} failed. Ignoring its score. Error: {ex}", LogLevel.Warn);
            }
        }

        return score;
    }

    public int? SelectBranch(BranchSelectionContext context)
    {
        foreach (RegisteredBranchSelector selector in this.branchSelectors)
        {
            int? selectedIndex;

            try
            {
                selectedIndex = selector.Selector(context);
            }
            catch (Exception ex)
            {
                this.monitor.Log($"Branch selector from {selector.OwnerModId} failed. Ignoring it. Error: {ex}", LogLevel.Warn);
                continue;
            }

            if (selectedIndex is null)
                continue;

            if (selectedIndex.Value < 0 || selectedIndex.Value >= context.Branches.Count)
            {
                this.monitor.Log($"Branch selector from {selector.OwnerModId} returned invalid index {selectedIndex.Value}.", LogLevel.Warn);
                continue;
            }

            return selectedIndex.Value;
        }

        return null;
    }

    public void ExecuteCustomCommands(IEnumerable<string> commands, string eventId, string locationName, int? branchIndex, string? branchLabel)
    {
        foreach (string command in commands)
        {
            string commandName = GetCommandName(command);
            if (string.IsNullOrWhiteSpace(commandName))
                continue;

            List<RegisteredCommandExecutor> matchingExecutors = this.executors
                .Where(entry => entry.CommandName == commandName)
                .ToList();

            if (matchingExecutors.Count == 0)
                continue;

            EventCommandContext context = CreateCommandContext(eventId, locationName, command, branchIndex, branchLabel);

            foreach (RegisteredCommandExecutor executor in matchingExecutors)
            {
                try
                {
                    executor.Executor(context);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"Custom executor '{commandName}' from {executor.OwnerModId} failed. Auto-skip was aborted.",
                        ex);
                }
            }
        }
    }

    public static EventCommandContext CreateCommandContext(
        string eventId,
        string locationName,
        string command,
        int? branchIndex,
        string? branchLabel)
    {
        return new EventCommandContext(
            eventId,
            locationName,
            command,
            Tokenize(command),
            branchIndex,
            branchLabel);
    }

    public static string GetCommandName(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return string.Empty;

        int firstSpace = command.IndexOf(' ');
        string name = firstSpace >= 0 ? command[..firstSpace] : command;
        return NormalizeCommandName(name);
    }

    private static IReadOnlyList<string> Tokenize(string command)
    {
        return string.IsNullOrWhiteSpace(command)
            ? Array.Empty<string>()
            : command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool IsValidRegistration(string ownerModId, string commandName)
    {
        return !string.IsNullOrWhiteSpace(ownerModId) && !string.IsNullOrWhiteSpace(commandName);
    }

    private static string NormalizeCommandName(string commandName)
    {
        return commandName.Trim().ToLowerInvariant();
    }

    private sealed record RegisteredCommandScorer(string OwnerModId, string CommandName, Func<EventCommandContext, int> Scorer);

    private sealed record RegisteredCommandExecutor(string OwnerModId, string CommandName, Action<EventCommandContext> Executor);

    private sealed record RegisteredBranchSelector(string OwnerModId, Func<BranchSelectionContext, int?> Selector);
}
