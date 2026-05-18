using System.Text.RegularExpressions;

namespace AutonomousCutsceneSkipper.Parsing;

/// <summary>
/// Conservative parser for deterministic vanilla rewards.
/// Branch-dependent commands are intentionally left to the later heuristic phase.
/// </summary>
public sealed class EventParser
{
    private static readonly Regex MailItemPattern = new(
        @"%item\s+(?:(?<type>object|bigobject|bigcraftable|furniture|\(O\)|\(BC\)|\(F\)|o|bc|f)\s+)?(?<id>-?\d+)(?:\s+(?<stack>\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex QualifiedMailItemPattern = new(
        @"%item\s+\((?<prefix>O|BC|F)\)(?<id>-?\d+)(?:\s+(?<stack>\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AddBigCraftablePattern = new(
        @"(?:^|\s)addBigCraftable\s+(?<id>-?\d+)(?:\s+(?<stack>\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AddItemPattern = new(
        @"(?:^|\s)(?<command>addItem|addFurniture)\s+(?:(?<type>object|bigobject|bigcraftable|furniture|\(O\)|\(BC\)|\(F\)|o|bc|f)\s+)?(?<id>-?\d+)(?:\s+(?<stack>\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AddQualifiedItemPattern = new(
        @"(?:^|\s)addItem\s+\((?<prefix>O|BC|F)\)(?<id>-?\d+)(?:\s+(?<stack>\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex MoneyPattern = new(
        @"(?:^|\s)money\s+(?<amount>-?\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FriendshipPattern = new(
        @"(?:^|\s)friendship\s+(?<npc>[A-Za-z0-9_]+)\s+(?<amount>-?\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public ParsedEventRewards Parse(IEnumerable<string> eventCommands)
    {
        ParsedEventRewards rewards = new();

        foreach (string command in eventCommands)
        {
            if (string.IsNullOrWhiteSpace(command))
                continue;

            this.ParseItemMailTokens(command, rewards);
            this.ParseAddBigCraftable(command, rewards);
            this.ParseAddItem(command, rewards);
            this.ParseMoney(command, rewards);
            this.ParseFriendship(command, rewards);

            if (ContainsDeferredCommand(command))
                rewards.IgnoredCommands.Add(command);
        }

        return rewards;
    }

    private void ParseItemMailTokens(string command, ParsedEventRewards rewards)
    {
        foreach (Match match in QualifiedMailItemPattern.Matches(command))
        {
            this.AddParsedItemReward(
                rewards,
                ToItemKindFromPrefix(match.Groups["prefix"].Value),
                match.Groups["id"].Value,
                match.Groups["stack"].Value,
                command);
        }

        foreach (Match match in MailItemPattern.Matches(command))
        {
            this.AddParsedItemReward(
                rewards,
                ToItemKind(match.Groups["type"].Value, defaultKind: ParsedItemKind.Object),
                match.Groups["id"].Value,
                match.Groups["stack"].Value,
                command);
        }
    }

    private void ParseAddBigCraftable(string command, ParsedEventRewards rewards)
    {
        foreach (Match match in AddBigCraftablePattern.Matches(command))
        {
            int id = ParsePositiveInt(match.Groups["id"].Value);
            int stack = ParsePositiveInt(match.Groups["stack"].Value, defaultValue: 1);

            if (id > 0 && stack > 0)
                rewards.Items.Add(new ParsedItemReward(ParsedItemKind.BigCraftable, id, stack, command));
        }
    }

    private void ParseAddItem(string command, ParsedEventRewards rewards)
    {
        foreach (Match match in AddQualifiedItemPattern.Matches(command))
        {
            this.AddParsedItemReward(
                rewards,
                ToItemKindFromPrefix(match.Groups["prefix"].Value),
                match.Groups["id"].Value,
                match.Groups["stack"].Value,
                command);
        }

        foreach (Match match in AddItemPattern.Matches(command))
        {
            ParsedItemKind defaultKind = match.Groups["command"].Value.Equals("addFurniture", StringComparison.OrdinalIgnoreCase)
                ? ParsedItemKind.Furniture
                : ParsedItemKind.Object;

            this.AddParsedItemReward(
                rewards,
                ToItemKind(match.Groups["type"].Value, defaultKind),
                match.Groups["id"].Value,
                match.Groups["stack"].Value,
                command);
        }
    }

    private void ParseMoney(string command, ParsedEventRewards rewards)
    {
        foreach (Match match in MoneyPattern.Matches(command))
        {
            int amount = ParseInt(match.Groups["amount"].Value);

            if (amount != 0)
                rewards.Money += amount;
        }
    }

    private void ParseFriendship(string command, ParsedEventRewards rewards)
    {
        foreach (Match match in FriendshipPattern.Matches(command))
        {
            string npcName = match.Groups["npc"].Value;
            int amount = ParseInt(match.Groups["amount"].Value);

            if (!string.IsNullOrWhiteSpace(npcName) && amount != 0)
                rewards.FriendshipChanges.Add(new ParsedFriendshipChange(npcName, amount, command));
        }
    }

    private static bool ContainsDeferredCommand(string command)
    {
        return command.Contains("question", StringComparison.OrdinalIgnoreCase)
               || command.Contains("fork", StringComparison.OrdinalIgnoreCase)
               || command.Contains("addQuest", StringComparison.OrdinalIgnoreCase)
               || command.Contains("removeQuest", StringComparison.OrdinalIgnoreCase)
               || command.Contains("mail", StringComparison.OrdinalIgnoreCase);
    }

    private void AddParsedItemReward(ParsedEventRewards rewards, ParsedItemKind? kind, string rawId, string rawStack, string command)
    {
        int id = ParsePositiveInt(rawId);
        int stack = ParsePositiveInt(rawStack, defaultValue: 1);

        if (id <= 0 || stack <= 0)
            return;

        if (kind is null)
        {
            rewards.IgnoredCommands.Add(command);
            return;
        }

        rewards.Items.Add(new ParsedItemReward(kind.Value, id, stack, command));
    }

    private static ParsedItemKind? ToItemKind(string rawType, ParsedItemKind defaultKind)
    {
        if (string.IsNullOrWhiteSpace(rawType))
            return defaultKind;

        return rawType.Trim().ToLowerInvariant() switch
        {
            "object" or "o" or "(o)" => ParsedItemKind.Object,
            "bigobject" or "bigcraftable" or "bc" or "(bc)" => ParsedItemKind.BigCraftable,
            "furniture" or "f" or "(f)" => ParsedItemKind.Furniture,
            _ => null
        };
    }

    private static ParsedItemKind? ToItemKindFromPrefix(string rawPrefix)
    {
        return rawPrefix.Trim().ToLowerInvariant() switch
        {
            "o" => ParsedItemKind.Object,
            "bc" => ParsedItemKind.BigCraftable,
            "f" => ParsedItemKind.Furniture,
            _ => null
        };
    }

    private static int ParsePositiveInt(string value, int defaultValue = 0)
    {
        return int.TryParse(value, out int parsed) ? parsed : defaultValue;
    }

    private static int ParseInt(string value, int defaultValue = 0)
    {
        return int.TryParse(value, out int parsed) ? parsed : defaultValue;
    }
}
