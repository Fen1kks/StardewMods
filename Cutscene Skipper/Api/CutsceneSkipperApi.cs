namespace AutonomousCutsceneSkipper.Api;

internal sealed class CutsceneSkipperApi : IAutonomousCutsceneSkipperApi
{
    private readonly ExternalCommandRegistry registry;

    public CutsceneSkipperApi(ExternalCommandRegistry registry)
    {
        this.registry = registry;
    }

    public bool RegisterCommandWeight(string ownerModId, string commandName, int score)
    {
        return this.registry.RegisterCommandScorer(ownerModId, commandName, _ => score);
    }

    public bool RegisterCommandScorer(string ownerModId, string commandName, Func<EventCommandContext, int> scorer)
    {
        return this.registry.RegisterCommandScorer(ownerModId, commandName, scorer);
    }

    public bool RegisterCommandExecutor(string ownerModId, string commandName, Action<EventCommandContext> executor)
    {
        return this.registry.RegisterCommandExecutor(ownerModId, commandName, executor);
    }

    public bool RegisterBranchSelector(string ownerModId, Func<BranchSelectionContext, int?> selector)
    {
        return this.registry.RegisterBranchSelector(ownerModId, selector);
    }
}
