using AutonomousCutsceneSkipper.Api;
using AutonomousCutsceneSkipper.Parsing;

namespace AutonomousCutsceneSkipper.Heuristics;

/// <summary>
/// Runtime lookahead for branch-style event commands.
/// It scores possible fork paths without using hard-coded event ID lookup tables.
/// </summary>
internal sealed class BranchLookaheadEngine
{
    private readonly EventParser parser;
    private readonly ModConfig config;
    private readonly ExternalCommandRegistry externalCommands;

    public BranchLookaheadEngine(EventParser parser, ModConfig config, ExternalCommandRegistry externalCommands)
    {
        this.parser = parser;
        this.config = config;
        this.externalCommands = externalCommands;
    }

    public HeuristicSelection SelectCommands(string[] commands, string eventId, string locationName)
    {
        int questionIndex = Array.FindIndex(commands, IsQuestionCommand);
        if (questionIndex < 0)
            return HeuristicSelection.NoBranch(commands);

        List<string> baseCommands = commands.Take(questionIndex).ToList();
        List<BranchPath> branches = ExtractBranches(commands, questionIndex + 1);

        if (branches.Count == 0)
            return HeuristicSelection.BranchDetectedWithoutForks(baseCommands, "question command found, but no explicit fork blocks were available");

        BranchScore? bestScore = null;
        List<BranchScore> scores = new();

        for (int index = 0; index < branches.Count; index++)
        {
            BranchPath branch = branches[index];
            ParsedEventRewards rewards = this.parser.Parse(branch.Commands);
            int score = this.ScoreRewards(rewards) + this.ScoreCustomCommands(branch.Commands, eventId, locationName, index, branch.Label);
            BranchScore branchScore = new(index, branch.Label, score, rewards);
            scores.Add(branchScore);

            if (bestScore is null || branchScore.Score > bestScore.Score)
                bestScore = branchScore;
        }

        int selectedIndex = this.SelectBranchFromApi(eventId, locationName, branches, scores) ?? bestScore!.Index;
        BranchScore selectedScore = scores[selectedIndex];
        BranchPath selected = branches[selectedIndex];
        List<string> selectedCommands = new(baseCommands.Count + selected.Commands.Count);
        selectedCommands.AddRange(baseCommands);
        selectedCommands.AddRange(selected.Commands);

        return new HeuristicSelection(
            selectedCommands,
            branchingDetected: true,
            selectedBranchIndex: selectedScore.Index,
            selectedBranchLabel: selected.Label,
            selectedScore: selectedScore.Score,
            branchScores: scores,
            note: null);
    }

    private int ScoreRewards(ParsedEventRewards rewards)
    {
        int score = rewards.Money / this.config.MoneyScoreDivisor;

        foreach (ParsedItemReward item in rewards.Items)
        {
            int weight = item.ItemKind switch
            {
                ParsedItemKind.BigCraftable => this.config.BigCraftableRewardWeight,
                ParsedItemKind.Furniture => this.config.BigCraftableRewardWeight,
                _ => this.config.ItemRewardWeight
            };

            score += weight * item.Stack;
        }

        foreach (ParsedFriendshipChange friendship in rewards.FriendshipChanges)
            score += friendship.Amount * this.config.FriendshipPointWeight;

        return score;
    }

    private int ScoreCustomCommands(IEnumerable<string> commands, string eventId, string locationName, int branchIndex, string branchLabel)
    {
        int score = 0;

        foreach (string command in commands)
        {
            EventCommandContext context = ExternalCommandRegistry.CreateCommandContext(
                eventId,
                locationName,
                command,
                branchIndex,
                branchLabel);

            score += this.externalCommands.ScoreCustomCommand(context);
        }

        return score;
    }

    private int? SelectBranchFromApi(string eventId, string locationName, IReadOnlyList<BranchPath> branches, IReadOnlyList<BranchScore> scores)
    {
        List<BranchOption> options = new();

        foreach (BranchScore score in scores)
        {
            BranchPath branch = branches[score.Index];
            options.Add(new BranchOption(score.Index, score.Label, score.Score, branch.Commands));
        }

        return this.externalCommands.SelectBranch(new BranchSelectionContext(eventId, locationName, options));
    }

    private static List<BranchPath> ExtractBranches(string[] commands, int startIndex)
    {
        List<BranchPath> branches = new();
        BranchPath? current = null;

        for (int index = startIndex; index < commands.Length; index++)
        {
            string command = commands[index];

            if (IsQuestionCommand(command))
                break;

            if (IsForkCommand(command))
            {
                current = new BranchPath(GetForkLabel(command));
                branches.Add(current);
                continue;
            }

            if (current is not null)
                current.Commands.Add(command);
        }

        return branches;
    }

    private static bool IsQuestionCommand(string command)
    {
        string name = ExternalCommandRegistry.GetCommandName(command);
        return name.Equals("question", StringComparison.OrdinalIgnoreCase)
               || name.Equals("quickquestion", StringComparison.OrdinalIgnoreCase)
               || command.Contains("$q", StringComparison.OrdinalIgnoreCase)
               || command.Contains("$r", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsForkCommand(string command)
    {
        return ExternalCommandRegistry.GetCommandName(command).Equals("fork", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetForkLabel(string command)
    {
        string[] parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[1] : "unnamed";
    }

    private sealed class BranchPath
    {
        public BranchPath(string label)
        {
            this.Label = label;
        }

        public string Label { get; }

        public List<string> Commands { get; } = new();
    }
}

internal sealed class HeuristicSelection
{
    public HeuristicSelection(
        IReadOnlyList<string> commandsToExecute,
        bool branchingDetected,
        int? selectedBranchIndex,
        string? selectedBranchLabel,
        int selectedScore,
        IReadOnlyList<BranchScore> branchScores,
        string? note)
    {
        this.CommandsToExecute = commandsToExecute;
        this.BranchingDetected = branchingDetected;
        this.SelectedBranchIndex = selectedBranchIndex;
        this.SelectedBranchLabel = selectedBranchLabel;
        this.SelectedScore = selectedScore;
        this.BranchScores = branchScores;
        this.Note = note;
    }

    public IReadOnlyList<string> CommandsToExecute { get; }

    public bool BranchingDetected { get; }

    public int? SelectedBranchIndex { get; }

    public string? SelectedBranchLabel { get; }

    public int SelectedScore { get; }

    public IReadOnlyList<BranchScore> BranchScores { get; }

    public string? Note { get; }

    public static HeuristicSelection NoBranch(IReadOnlyList<string> commands)
    {
        return new HeuristicSelection(commands, false, null, null, 0, Array.Empty<BranchScore>(), null);
    }

    public static HeuristicSelection BranchDetectedWithoutForks(IReadOnlyList<string> baseCommands, string note)
    {
        return new HeuristicSelection(baseCommands, true, null, null, 0, Array.Empty<BranchScore>(), note);
    }
}

internal sealed record BranchScore(int Index, string Label, int Score, ParsedEventRewards Rewards);
