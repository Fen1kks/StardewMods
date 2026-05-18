using AutonomousCutsceneSkipper.Heuristics;
using StardewModdingAPI;
using StardewValley;

namespace AutonomousCutsceneSkipper.Services;

/// <summary>Pushes skip results through Stardew's native HUD message queue.</summary>
internal sealed class NotificationService
{
    private const int MaxDetailedLines = 5;

    private readonly IModHelper helper;
    private readonly Func<ModConfig> getConfig;

    public NotificationService(IModHelper helper, Func<ModConfig> getConfig)
    {
        this.helper = helper;
        this.getConfig = getConfig;
    }

    public void NotifySkipped(RewardInjectionSummary summary, HeuristicSelection selection)
    {
        int level = this.getConfig().NotificationLevel;
        if (level <= 0)
            return;

        this.AddHudMessage(this.Translate("notifications.skipped"));

        if (level < 2)
            return;

        foreach (string line in this.BuildDetailedLines(summary, selection).Take(MaxDetailedLines))
            this.AddHudMessage(line);
    }

    public void NotifyManualChoiceRequired()
    {
        if (this.getConfig().NotificationLevel > 0)
            this.AddHudMessage(this.Translate("notifications.manual-choice-required"));
    }

    private IEnumerable<string> BuildDetailedLines(RewardInjectionSummary summary, HeuristicSelection selection)
    {
        if (selection.SelectedBranchIndex is not null)
        {
            yield return this.Translate("notifications.branch", new
            {
                label = selection.SelectedBranchLabel ?? selection.SelectedBranchIndex.Value.ToString(),
                score = selection.SelectedScore
            });
        }

        if (summary.MoneyAdded > 0)
            yield return this.Translate("notifications.money-gained", new { amount = summary.MoneyAdded });
        else if (summary.MoneyAdded < 0)
            yield return this.Translate("notifications.money-lost", new { amount = Math.Abs(summary.MoneyAdded) });

        foreach (string friendship in summary.FriendshipChanges)
            yield return this.Translate("notifications.friendship", new { change = friendship });

        foreach (string item in summary.InventoryItems)
            yield return this.Translate("notifications.item-received", new { item });

        foreach (string item in summary.MailedItems)
            yield return this.Translate("notifications.item-mailed", new { item });
    }

    private void AddHudMessage(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            Game1.addHUDMessage(new HUDMessage(message, HUDMessage.newQuest_type));
    }

    private string Translate(string key, object? tokens = null)
    {
        return this.helper.Translation.Get(key, tokens).ToString();
    }
}
