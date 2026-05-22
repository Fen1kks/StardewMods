namespace AutonomousCutsceneSkipper;

/// <summary>Player-facing settings persisted by SMAPI in config.json.</summary>
public sealed class ModConfig
{
    /// <summary>
    /// Number of update ticks to wait after an event appears before skipping it.
    /// This prevents visible flicker during map/event initialization.
    /// </summary>
    public int DelayBeforeSkipTicks { get; set; } = 5;

    /// <summary>
    /// Notification mode reserved for the GMCM/HUD phase.
    /// 0 = silent, 1 = basic, 2 = detailed.
    /// </summary>
    public int NotificationLevel { get; set; } = 2;

    /// <summary>
    /// If false, events with questions that the lookahead engine can't resolve are left running.
    /// This protects mandatory choices like the first pet adoption event.
    /// </summary>
    public bool SkipUnresolvedQuestionEvents { get; set; } = false;

    /// <summary>If true, festival and holiday events are left running.</summary>
    public bool ProtectFestivalEvents { get; set; } = true;

    /// <summary>If true, only events mentioning one of <see cref="NpcNamesToSkip"/> are auto-skipped.</summary>
    public bool SkipOnlyListedNpcs { get; set; } = false;

    /// <summary>NPC filtering behavior. See <see cref="NpcFilterModes"/>.</summary>
    public int NpcFilterMode { get; set; } = NpcFilterModes.Disabled;

    /// <summary>Comma-separated NPC internal names used when NPC filtering is enabled.</summary>
    public string NpcNamesToSkip { get; set; } = string.Empty;

    /// <summary>Heuristic score applied per friendship point found in a possible branch.</summary>
    public int FriendshipPointWeight { get; set; } = 1;

    /// <summary>Heuristic score applied per regular item stack found in a possible branch.</summary>
    public int ItemRewardWeight { get; set; } = 100;

    /// <summary>Heuristic score applied per big craftable stack found in a possible branch.</summary>
    public int BigCraftableRewardWeight { get; set; } = 150;

    /// <summary>Gold is divided by this value before being added to the heuristic score.</summary>
    public int MoneyScoreDivisor { get; set; } = 10;

    /// <summary>Clamp unsafe config values loaded from disk.</summary>
    public void Normalize()
    {
        if (this.DelayBeforeSkipTicks < 0)
            this.DelayBeforeSkipTicks = 0;

        this.NotificationLevel = Math.Clamp(this.NotificationLevel, 0, 2);
        this.MoneyScoreDivisor = Math.Max(1, this.MoneyScoreDivisor);
        if (this.SkipOnlyListedNpcs && this.NpcFilterMode == NpcFilterModes.Disabled)
            this.NpcFilterMode = NpcFilterModes.OnlyListed;

        this.NpcFilterMode = NpcFilterModes.Clamp(this.NpcFilterMode);
        this.SkipOnlyListedNpcs = this.NpcFilterMode == NpcFilterModes.OnlyListed;
        this.NpcNamesToSkip = string.Join(", ", this.GetNpcNamesToSkip());
    }

    public IReadOnlyList<string> GetNpcNamesToSkip()
    {
        return (this.NpcNamesToSkip ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}

internal static class NpcFilterModes
{
    public const int Disabled = 0;
    public const int OnlyListed = 1;
    public const int ExcludeListed = 2;

    public static int Clamp(int value)
    {
        return Math.Clamp(value, Disabled, ExcludeListed);
    }
}
