using System.Text.Json;
using AutonomousCutsceneSkipper.Parsing;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace AutonomousCutsceneSkipper.Services;

/// <summary>Applies deterministic rewards before the native event skip is called.</summary>
internal sealed class RewardInjectionService
{
    private const string MailAssetName = "Data/mail";

    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly string uniqueId;
    private readonly string pendingMailDataKey;
    private readonly List<QueuedMailReward> pendingMailRewards = new();

    public RewardInjectionService(IModHelper helper, IMonitor monitor, string uniqueId)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.uniqueId = uniqueId;
        this.pendingMailDataKey = $"{uniqueId}/PendingMailRewards";
    }

    public void LoadPendingMailRewards()
    {
        this.pendingMailRewards.Clear();

        string? raw = Game1.player?.modData.GetValueOrDefault(this.pendingMailDataKey);
        if (string.IsNullOrWhiteSpace(raw))
            return;

        try
        {
            List<QueuedMailReward>? loaded = JsonSerializer.Deserialize<List<QueuedMailReward>>(raw);
            if (loaded is not null)
                this.pendingMailRewards.AddRange(loaded);
        }
        catch (Exception ex)
        {
            this.monitor.Log($"Could not load pending mailed cutscene rewards. They will remain in modData for inspection. Error: {ex}", LogLevel.Warn);
        }
    }

    public RewardInjectionSummary Inject(ParsedEventRewards rewards, string eventId)
    {
        RewardInjectionSummary summary = new();

        if (Game1.player is null)
            return summary;

        if (rewards.Money > 0)
        {
            Game1.player.Money += rewards.Money;
            summary.MoneyAdded = rewards.Money;
        }
        else if (rewards.Money < 0)
        {
            Game1.player.Money = Math.Max(0, Game1.player.Money + rewards.Money);
            summary.MoneyAdded = rewards.Money;
        }

        foreach (ParsedFriendshipChange change in rewards.FriendshipChanges)
            this.ApplyFriendshipChange(change, summary);

        foreach (ParsedItemReward reward in rewards.Items)
        {
            Item? item = this.TryCreateItem(reward);
            if (item is null)
            {
                summary.FailedRewards.Add($"{reward.QualifiedItemId} x{reward.Stack}");
                continue;
            }

            // The bool API is used first because it respects normal inventory stacking rules.
            bool added = Game1.player.addItemToInventoryBool(item);
            if (added)
            {
                summary.InventoryItems.Add(FormatItemName(item, reward.Stack));
                continue;
            }

            // If the inventory is full, queue the reward as a real mailbox attachment.
            int remainingStack = item.Stack > 0 ? item.Stack : reward.Stack;
            this.QueueMailedReward(reward, remainingStack, eventId);
            summary.MailedItems.Add(FormatItemName(item, remainingStack));
        }

        return summary;
    }

    private void ApplyFriendshipChange(ParsedFriendshipChange change, RewardInjectionSummary summary)
    {
        NPC? npc = Game1.getCharacterFromName(change.NpcName);
        if (npc is null)
        {
            summary.FailedRewards.Add($"friendship {change.NpcName} {change.Amount}");
            return;
        }

        Game1.player.changeFriendship(change.Amount, npc);
        summary.FriendshipChanges.Add($"{change.Amount:+#;-#;0} {npc.displayName}");
    }

    private static string FormatItemName(Item item, int stack)
    {
        return stack > 1 ? $"{item.DisplayName} x{stack}" : item.DisplayName;
    }

    public void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (!e.NameWithoutLocale.IsEquivalentTo(MailAssetName) || this.pendingMailRewards.Count == 0)
            return;

        e.Edit(asset =>
        {
            IDictionary<string, string> mailData = asset.AsDictionary<string, string>().Data;

            foreach (QueuedMailReward queued in this.pendingMailRewards)
            {
                if (!mailData.ContainsKey(queued.MailId))
                    mailData[queued.MailId] = BuildMailText(queued);
            }
        });
    }

    public void RemoveDeliveredMailRewards()
    {
        if (Game1.player is null || this.pendingMailRewards.Count == 0)
            return;

        int removed = this.pendingMailRewards.RemoveAll(queued => Game1.player.mailReceived.Contains(queued.MailId));
        if (removed <= 0)
            return;

        this.SavePendingMailRewards();
        this.helper.GameContent.InvalidateCache(MailAssetName);
    }

    private Item? TryCreateItem(ParsedItemReward reward)
    {
        try
        {
            return ItemRegistry.Create(reward.QualifiedItemId, reward.Stack);
        }
        catch (Exception ex)
        {
            this.monitor.Log($"Could not create parsed reward '{reward.QualifiedItemId}' from command '{reward.SourceCommand}'. Error: {ex.Message}", LogLevel.Warn);
            return null;
        }
    }

    private void QueueMailedReward(ParsedItemReward reward, int stack, string eventId)
    {
        string mailId = this.CreateMailId(eventId);

        this.pendingMailRewards.Add(new QueuedMailReward(
            mailId,
            reward.MailCommandType,
            reward.ItemId,
            stack));

        if (!Game1.player.mailbox.Contains(mailId))
            Game1.player.mailbox.Add(mailId);

        this.SavePendingMailRewards();
        this.helper.GameContent.InvalidateCache(MailAssetName);
    }

    private void SavePendingMailRewards()
    {
        if (Game1.player is null)
            return;

        if (this.pendingMailRewards.Count == 0)
            Game1.player.modData.Remove(this.pendingMailDataKey);
        else
            Game1.player.modData[this.pendingMailDataKey] = JsonSerializer.Serialize(this.pendingMailRewards);
    }

    private string CreateMailId(string eventId)
    {
        string safeEventId = string.Concat(eventId.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
        return $"{this.uniqueId}_Reward_{safeEventId}_{Guid.NewGuid():N}";
    }

    private static string BuildMailText(QueuedMailReward queued)
    {
        return $"A reward from a skipped event did not fit in your inventory, so it was mailed to you.%item {queued.MailCommandType} {queued.ItemId} {queued.Stack} %%[#]Skipped event reward";
    }
}

internal sealed class RewardInjectionSummary
{
    public int MoneyAdded { get; set; }

    public List<string> InventoryItems { get; } = new();

    public List<string> MailedItems { get; } = new();

    public List<string> FailedRewards { get; } = new();

    public List<string> FriendshipChanges { get; } = new();

    public bool HasAnyReward => this.MoneyAdded != 0 || this.InventoryItems.Count > 0 || this.MailedItems.Count > 0 || this.FriendshipChanges.Count > 0;
}

internal sealed record QueuedMailReward(string MailId, string MailCommandType, int ItemId, int Stack);
