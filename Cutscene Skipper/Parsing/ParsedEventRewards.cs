using System.Security.Cryptography;
using System.Text;

namespace AutonomousCutsceneSkipper.Parsing;

/// <summary>Container for the deterministic rewards found in an event command list.</summary>
public sealed class ParsedEventRewards
{
    public List<ParsedItemReward> Items { get; } = new();

    public int Money { get; set; }

    public List<ParsedFriendshipChange> FriendshipChanges { get; } = new();

    public List<string> IgnoredCommands { get; } = new();

    public bool HasRewards => this.Items.Count > 0 || this.Money != 0 || this.FriendshipChanges.Count > 0;

    /// <summary>
    /// Stable hash used by the save ledger. It prevents repeated injection when SMAPI calls
    /// UpdateTicked several times for the same active event.
    /// </summary>
    public string GetRewardHash()
    {
        StringBuilder builder = new();

        foreach (ParsedItemReward item in this.Items)
            builder.Append(item.ItemKind).Append(':').Append(item.ItemId).Append(':').Append(item.Stack).Append('|');

        builder.Append("money:").Append(this.Money);

        foreach (ParsedFriendshipChange friendship in this.FriendshipChanges)
            builder.Append("|friendship:").Append(friendship.NpcName).Append(':').Append(friendship.Amount);

        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(bytes)[..16];
    }
}

public enum ParsedItemKind
{
    Object,
    BigCraftable,
    Furniture
}

public sealed record ParsedItemReward(ParsedItemKind ItemKind, int ItemId, int Stack, string SourceCommand)
{
    public string QualifiedItemId => this.ItemKind switch
    {
        ParsedItemKind.BigCraftable => $"(BC){this.ItemId}",
        ParsedItemKind.Furniture => $"(F){this.ItemId}",
        _ => $"(O){this.ItemId}"
    };

    public string MailCommandType => this.ItemKind switch
    {
        ParsedItemKind.BigCraftable => "bigobject",
        ParsedItemKind.Furniture => "furniture",
        _ => "object"
    };
}

public sealed record ParsedFriendshipChange(string NpcName, int Amount, string SourceCommand);
