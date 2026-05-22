using System.Collections;
using System.Reflection;
using StardewValley;
using SEvent = StardewValley.Event;

namespace AutonomousCutsceneSkipper.Heuristics;

/// <summary>Matches configured NPC internal names against the active event actors and commands.</summary>
internal static class EventNpcMatcher
{
    private static readonly BindingFlags MemberFlags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;

    private static readonly char[] NpcTokenSeparators =
    {
        ' ', '\t', '\r', '\n', '/', '\\', ',', ';', ':', '"', '\'', '(', ')', '[', ']', '{', '}', '<', '>', '!', '?', '.', '|'
    };

    private static readonly string[] DirectActorNameMembers =
    {
        "Name",
        "NpcName",
        "CharacterName",
        "ActorName"
    };

    private static readonly string[] NestedActorMembers =
    {
        "Character",
        "Npc",
        "NPC"
    };

    public static IReadOnlyList<string> GetMatchingNpcNames(SEvent currentEvent, string[] commands, IReadOnlyList<string> configuredNpcNames)
    {
        HashSet<string> actorNames = GetActorNames(currentEvent);
        string[][] commandTokens = commands
            .Select(TokenizeNameParts)
            .Where(tokens => tokens.Length > 0)
            .ToArray();

        List<string> matches = new();
        foreach (string npcName in configuredNpcNames)
        {
            if (string.IsNullOrWhiteSpace(npcName))
                continue;

            if (actorNames.Contains(npcName) || CommandsMentionName(commandTokens, npcName))
                matches.Add(npcName);
        }

        return matches;
    }

    private static HashSet<string> GetActorNames(SEvent currentEvent)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

        if (!TryGetMemberValue(currentEvent, "actors", out object? actors) || actors is not IEnumerable enumerable || actors is string)
            return names;

        foreach (object? actor in enumerable)
        {
            if (TryGetActorName(actor, out string actorName))
                names.Add(actorName);
        }

        return names;
    }

    private static bool CommandsMentionName(IReadOnlyList<string[]> commandTokens, string npcName)
    {
        string[] npcTokens = TokenizeNameParts(npcName);
        if (npcTokens.Length == 0)
            return false;

        foreach (string[] tokens in commandTokens)
        {
            if (ContainsTokenSequence(tokens, npcTokens))
                return true;
        }

        return false;
    }

    private static bool ContainsTokenSequence(string[] tokens, string[] expected)
    {
        if (expected.Length > tokens.Length)
            return false;

        for (int start = 0; start <= tokens.Length - expected.Length; start++)
        {
            bool matched = true;
            for (int offset = 0; offset < expected.Length; offset++)
            {
                if (!tokens[start + offset].Equals(expected[offset], StringComparison.OrdinalIgnoreCase))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
                return true;
        }

        return false;
    }

    private static string[] TokenizeNameParts(string value)
    {
        return value.Split(NpcTokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool TryGetActorName(object? value, out string name)
    {
        name = string.Empty;

        if (TryGetNameValue(value, out name))
            return true;

        if (value is null)
            return false;

        foreach (string memberName in DirectActorNameMembers)
        {
            if (TryGetMemberValue(value, memberName, out object? memberValue) && TryGetNameValue(memberValue, out name))
                return true;
        }

        foreach (string memberName in NestedActorMembers)
        {
            if (TryGetMemberValue(value, memberName, out object? memberValue) && !ReferenceEquals(memberValue, value) && TryGetActorName(memberValue, out name))
                return true;
        }

        return false;
    }

    private static bool TryGetNameValue(object? value, out string name)
    {
        name = string.Empty;

        switch (value)
        {
            case NPC npc:
                return TryUseName(npc.Name, out name);

            case string rawName:
                return TryUseName(rawName, out name);

            default:
                return false;
        }
    }

    private static bool TryUseName(string? rawName, out string name)
    {
        name = rawName?.Trim() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(name);
    }

    private static bool TryGetMemberValue(object target, string memberName, out object? value)
    {
        value = null;

        try
        {
            Type type = target.GetType();
            FieldInfo? field = type.GetField(memberName, MemberFlags);
            if (field is not null)
            {
                value = field.GetValue(target);
                return true;
            }

            PropertyInfo? property = type.GetProperty(memberName, MemberFlags);
            if (property is null || property.GetIndexParameters().Length > 0)
                return false;

            value = property.GetValue(target);
            return true;
        }
        catch (AmbiguousMatchException)
        {
            return false;
        }
        catch (TargetInvocationException)
        {
            return false;
        }
    }
}
