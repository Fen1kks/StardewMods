using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using AutonomousCutsceneSkipper.Api;
using AutonomousCutsceneSkipper.Heuristics;
using AutonomousCutsceneSkipper.Integrations;
using AutonomousCutsceneSkipper.Parsing;
using AutonomousCutsceneSkipper.Services;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using SEvent = StardewValley.Event;

namespace AutonomousCutsceneSkipper;

/// <summary>SMAPI entry point and phase-1 state machine.</summary>
public sealed class ModEntry : Mod
{
    private static readonly string[] NotificationLevelOptions = { "0", "1", "2" };
    private static readonly string[] NpcFilterModeOptions =
    {
        NpcFilterModes.Disabled.ToString(),
        NpcFilterModes.OnlyListed.ToString(),
        NpcFilterModes.ExcludeListed.ToString()
    };

    private ModConfig config = null!;
    private EventParser parser = null!;
    private ExternalCommandRegistry externalCommands = null!;
    private CutsceneSkipperApi api = null!;
    private BranchLookaheadEngine lookaheadEngine = null!;
    private RewardInjectionService rewardInjector = null!;
    private NotificationService notificationService = null!;
    private ActiveSkipSession? activeSession;
    private bool isProcessingSkip;

    public override void Entry(IModHelper helper)
    {
        this.config = helper.ReadConfig<ModConfig>();
        this.config.Normalize();
        helper.WriteConfig(this.config);

        this.parser = new EventParser();
        this.externalCommands = new ExternalCommandRegistry(this.Monitor);
        this.api = new CutsceneSkipperApi(this.externalCommands);
        this.lookaheadEngine = new BranchLookaheadEngine(this.parser, this.config, this.externalCommands);
        this.rewardInjector = new RewardInjectionService(helper, this.Monitor, this.ModManifest.UniqueID);
        this.notificationService = new NotificationService(helper, () => this.config);

        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        helper.Events.GameLoop.DayStarted += this.OnDayStarted;
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        helper.Events.Content.AssetRequested += this.rewardInjector.OnAssetRequested;
    }

    public override object GetApi()
    {
        return this.api;
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        IGenericModConfigMenuApi? gmcm = this.Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
        if (gmcm is null)
            return;

        gmcm.Register(
            this.ModManifest,
            reset: () =>
            {
                this.config = new ModConfig();
                this.config.Normalize();
                this.lookaheadEngine = new BranchLookaheadEngine(this.parser, this.config, this.externalCommands);
            },
            save: () =>
            {
                this.config.Normalize();
                this.Helper.WriteConfig(this.config);
            });

        gmcm.AddSectionTitle(this.ModManifest, () => this.Translate("config.general"));
        gmcm.AddNumberOption(
            this.ModManifest,
            getValue: () => this.config.DelayBeforeSkipTicks,
            setValue: value => this.config.DelayBeforeSkipTicks = Math.Max(0, value),
            name: () => this.Translate("config.delay.name"),
            tooltip: () => this.Translate("config.delay.tooltip"),
            min: 0,
            max: 60,
            interval: 1);

        gmcm.AddTextOption(
            this.ModManifest,
            getValue: () => Math.Clamp(this.config.NotificationLevel, 0, 2).ToString(),
            setValue: value => this.config.NotificationLevel = Math.Clamp(ParseOptionValue(value, this.config.NotificationLevel), 0, 2),
            name: () => this.Translate("config.notification-level.name"),
            tooltip: () => this.Translate("config.notification-level.tooltip"),
            allowedValues: NotificationLevelOptions,
            formatAllowedValue: value => this.Translate($"config.notification-level.{Math.Clamp(ParseOptionValue(value, 1), 0, 2)}"));

        gmcm.AddBoolOption(
            this.ModManifest,
            getValue: () => this.config.SkipUnresolvedQuestionEvents,
            setValue: value => this.config.SkipUnresolvedQuestionEvents = value,
            name: () => this.Translate("config.skip-unresolved-questions.name"),
            tooltip: () => this.Translate("config.skip-unresolved-questions.tooltip"));

        gmcm.AddBoolOption(
            this.ModManifest,
            getValue: () => this.config.ProtectFestivalEvents,
            setValue: value => this.config.ProtectFestivalEvents = value,
            name: () => this.Translate("config.skip-festivals.name"),
            tooltip: () => this.Translate("config.skip-festivals.tooltip"));

        gmcm.AddSectionTitle(this.ModManifest, () => this.Translate("config.npc-filter"));
        gmcm.AddTextOption(
            this.ModManifest,
            getValue: () => NpcFilterModes.Clamp(this.config.NpcFilterMode).ToString(),
            setValue: value => this.config.NpcFilterMode = NpcFilterModes.Clamp(ParseOptionValue(value, this.config.NpcFilterMode)),
            name: () => this.Translate("config.npc-filter-mode.name"),
            tooltip: () => this.Translate("config.npc-filter-mode.tooltip"),
            allowedValues: NpcFilterModeOptions,
            formatAllowedValue: value => this.Translate($"config.npc-filter-mode.{NpcFilterModes.Clamp(ParseOptionValue(value, NpcFilterModes.Disabled))}"));

        gmcm.AddTextOption(
            this.ModManifest,
            getValue: () => this.config.NpcNamesToSkip ?? string.Empty,
            setValue: value => this.config.NpcNamesToSkip = value ?? string.Empty,
            name: () => this.Translate("config.npc-names-to-skip.name"),
            tooltip: () => this.Translate("config.npc-names-to-skip.tooltip"));
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        this.rewardInjector.LoadPendingMailRewards();
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        this.rewardInjector.RemoveDeliveredMailRewards();
    }

    [EventPriority(EventPriority.Low)]
    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady)
        {
            this.activeSession = null;
            return;
        }

        if (e.IsMultipleOf(60))
            this.rewardInjector.RemoveDeliveredMailRewards();

        SEvent? currentEvent = Game1.CurrentEvent;
        if (currentEvent is null)
        {
            this.activeSession = null;
            return;
        }

        if (this.activeSession is null || !ReferenceEquals(this.activeSession.Event, currentEvent))
            this.activeSession = this.CreateActiveSkipSession(currentEvent);

        if (this.activeSession.Completed || this.isProcessingSkip)
            return;

        if (this.activeSession.WaitedTicks < this.config.DelayBeforeSkipTicks)
        {
            this.activeSession.WaitedTicks++;
            return;
        }

        this.ProcessAndSkip(this.activeSession);
    }

    private ActiveSkipSession CreateActiveSkipSession(SEvent currentEvent)
    {
        string initialLocationName = Game1.currentLocation?.NameOrUniqueName ?? "UnknownLocation";
        bool startedOnFestivalDay = this.IsFestivalDay();

        return new ActiveSkipSession(currentEvent, initialLocationName, startedOnFestivalDay);
    }

    private void ProcessAndSkip(ActiveSkipSession session)
    {
        this.isProcessingSkip = true;

        try
        {
            SEvent currentEvent = session.Event;
            string eventId = EventInspector.GetEventId(currentEvent);
            string locationName = Game1.currentLocation?.NameOrUniqueName ?? "UnknownLocation";
            string[] commands = EventInspector.GetEventCommands(currentEvent);

            if (!this.ShouldSkipFestivalEvent(session, currentEvent, commands, eventId, out string festivalReason))
            {
                session.Completed = true;
                this.Monitor.Log($"Auto-skip ignored for event '{eventId}': {festivalReason}. Initial location: {session.InitialLocationName}.", LogLevel.Info);
                return;
            }

            if (!this.ShouldSkipForConfiguredNpcs(currentEvent, commands, out string npcFilterReason))
            {
                session.Completed = true;
                this.Monitor.Log($"Auto-skip ignored for event '{eventId}': {npcFilterReason}.", LogLevel.Trace);
                return;
            }

            HeuristicSelection selection = this.lookaheadEngine.SelectCommands(commands, eventId, locationName);

            if (this.ShouldLeaveUnresolvedQuestionForPlayer(commands, eventId, selection, out string manualReason))
            {
                session.Completed = true;
                this.Monitor.Log($"Auto-skip paused for event '{eventId}': {manualReason}.", LogLevel.Info);
                this.notificationService.NotifyManualChoiceRequired();
                return;
            }

            string[] executableCommands = selection.CommandsToExecute.ToArray();
            ParsedEventRewards rewards = this.parser.Parse(executableCommands);
            string ledgerKey = this.GetProcessedLedgerKey(eventId, rewards, commands, selection);

            if (!this.WasProcessed(ledgerKey))
            {
                this.externalCommands.ExecuteCustomCommands(
                    executableCommands,
                    eventId,
                    locationName,
                    selection.SelectedBranchIndex,
                    selection.SelectedBranchLabel);

                RewardInjectionSummary summary = this.rewardInjector.Inject(rewards, eventId);
                this.MarkProcessed(ledgerKey, eventId, rewards);
                this.LogInjectionSummary(eventId, summary, rewards, selection);
                this.notificationService.NotifySkipped(summary, selection);
            }
            else
            {
                this.Monitor.Log($"Skipping reward injection for event '{eventId}' because this reward hash was already processed.", LogLevel.Trace);
            }

            this.MarkEventSeen(eventId);

            // Native skip is the only supported close path. Never force Game1.CurrentEvent to null.
            currentEvent.skipEvent();
            session.Completed = true;
        }
        catch (Exception ex)
        {
            // Fail closed: if reward preservation breaks, leave the event running instead of risking loss.
            session.Completed = true;
            this.Monitor.Log($"Auto-skip aborted to avoid reward loss. Error: {ex}", LogLevel.Error);
        }
        finally
        {
            this.isProcessingSkip = false;
        }
    }

    private bool WasProcessed(string ledgerKey)
    {
        return Game1.player?.modData.ContainsKey(ledgerKey) == true;
    }

    private bool ShouldSkipFestivalEvent(ActiveSkipSession session, SEvent currentEvent, string[] commands, string eventId, out string reason)
    {
        reason = string.Empty;

        if (!this.config.ProtectFestivalEvents)
            return true;

        if (session.StartedOnFestivalDay || EventInspector.IsFestivalEvent(currentEvent, commands, eventId) || this.IsFestivalDay())
        {
            reason = "festival and holiday event protection is enabled";
            return false;
        }

        return true;
    }

    private bool IsFestivalDay()
    {
        try
        {
            string festivalAssetName = $"Data/Festivals/{Game1.currentSeason}{Game1.dayOfMonth}";
            return this.Helper.GameContent.DoesAssetExist<Dictionary<string, string>>(this.Helper.GameContent.ParseAssetName(festivalAssetName));
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Could not check festival date data; falling back to event-only festival detection. Error: {ex.Message}", LogLevel.Trace);
            return false;
        }
    }

    private bool ShouldSkipForConfiguredNpcs(SEvent currentEvent, string[] commands, out string reason)
    {
        reason = string.Empty;

        int npcFilterMode = NpcFilterModes.Clamp(this.config.NpcFilterMode);
        if (npcFilterMode == NpcFilterModes.Disabled)
            return true;

        IReadOnlyList<string> configuredNpcNames = this.config.GetNpcNamesToSkip();
        if (configuredNpcNames.Count == 0)
        {
            if (npcFilterMode == NpcFilterModes.OnlyListed)
            {
                reason = "NPC filter is set to only skip listed NPCs, but no NPC names are configured";
                return false;
            }

            return true;
        }

        IReadOnlyList<string> matchingNpcNames = EventNpcMatcher.GetMatchingNpcNames(currentEvent, commands, configuredNpcNames);
        bool hasConfiguredNpc = matchingNpcNames.Count > 0;

        if (npcFilterMode == NpcFilterModes.OnlyListed && !hasConfiguredNpc)
        {
            reason = $"event does not include configured NPCs ({string.Join(", ", configuredNpcNames)})";
            return false;
        }

        if (npcFilterMode == NpcFilterModes.ExcludeListed && hasConfiguredNpc)
        {
            reason = $"event includes excluded NPCs ({string.Join(", ", matchingNpcNames)})";
            return false;
        }

        return true;
    }

    private void MarkProcessed(string ledgerKey, string eventId, ParsedEventRewards rewards)
    {
        if (Game1.player is null)
            return;

        Game1.player.modData[ledgerKey] = $"{eventId}|{rewards.GetRewardHash()}";
    }

    private void MarkEventSeen(string eventId)
    {
        if (Game1.player is null || string.IsNullOrWhiteSpace(eventId) || eventId == EventInspector.UnknownEventId)
            return;

        if (!Game1.player.eventsSeen.Contains(eventId))
            Game1.player.eventsSeen.Add(eventId);
    }

    private string GetProcessedLedgerKey(string eventId, ParsedEventRewards rewards, string[] commands, HeuristicSelection selection)
    {
        string locationName = Game1.currentLocation?.NameOrUniqueName ?? "UnknownLocation";
        string rawKey = $"{locationName}|{eventId}|{rewards.GetRewardHash()}|{GetCommandHash(commands)}|branch:{selection.SelectedBranchIndex?.ToString() ?? "none"}";
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawKey));
        return $"{this.ModManifest.UniqueID}/Processed/{Convert.ToHexString(bytes)[..24]}";
    }

    private static string GetCommandHash(string[] commands)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', commands)));
        return Convert.ToHexString(bytes)[..16];
    }

    private void LogInjectionSummary(string eventId, RewardInjectionSummary summary, ParsedEventRewards rewards, HeuristicSelection selection)
    {
        if (!summary.HasAnyReward && rewards.IgnoredCommands.Count == 0)
            return;

        this.Monitor.Log(
            $"Processed event '{eventId}': branch={FormatBranch(selection)}, money={summary.MoneyAdded}, friendship={summary.FriendshipChanges.Count}, inventoryItems={summary.InventoryItems.Count}, mailedItems={summary.MailedItems.Count}, failedRewards={summary.FailedRewards.Count}, deferredCommands={rewards.IgnoredCommands.Count}.",
            LogLevel.Debug);
    }

    private static string FormatBranch(HeuristicSelection selection)
    {
        if (!selection.BranchingDetected)
            return "none";

        if (selection.SelectedBranchIndex is null)
            return $"unresolved ({selection.Note ?? "no branch selected"})";

        return $"{selection.SelectedBranchIndex.Value}:{selection.SelectedBranchLabel ?? "unnamed"} score={selection.SelectedScore}";
    }

    private bool ShouldLeaveUnresolvedQuestionForPlayer(
        IReadOnlyList<string> commands,
        string eventId,
        HeuristicSelection selection,
        out string reason)
    {
        reason = string.Empty;

        if (this.config.SkipUnresolvedQuestionEvents)
            return false;

        if (selection.BranchingDetected && selection.SelectedBranchIndex is null)
        {
            reason = selection.Note ?? "question command was not resolved";
            return true;
        }

        return EventSafetyInspector.RequiresManualInput(commands, eventId, selection, out reason);
    }

    private string Translate(string key)
    {
        return this.Helper.Translation.Get(key).ToString();
    }

    private static int ParseOptionValue(string value, int fallback)
    {
        return int.TryParse(value, out int parsed) ? parsed : fallback;
    }

    private sealed class ActiveSkipSession
    {
        public ActiveSkipSession(SEvent currentEvent, string initialLocationName, bool startedOnFestivalDay)
        {
            this.Event = currentEvent;
            this.InitialLocationName = initialLocationName;
            this.StartedOnFestivalDay = startedOnFestivalDay;
        }

        public SEvent Event { get; }

        public string InitialLocationName { get; }

        public bool StartedOnFestivalDay { get; }

        public int WaitedTicks { get; set; }

        public bool Completed { get; set; }
    }
}

internal static class EventInspector
{
    public const string UnknownEventId = "unknown";

    private static readonly BindingFlags FieldFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static string GetEventId(SEvent currentEvent)
    {
        object? value = currentEvent.GetType().GetField("id", FieldFlags)?.GetValue(currentEvent)
                        ?? currentEvent.GetType().GetField("eventID", FieldFlags)?.GetValue(currentEvent);

        string? id = value?.ToString();
        return string.IsNullOrWhiteSpace(id) ? UnknownEventId : id;
    }

    public static string[] GetEventCommands(SEvent currentEvent)
    {
        object? value = currentEvent.GetType().GetField("eventCommands", FieldFlags)?.GetValue(currentEvent);

        return value switch
        {
            string[] commands => commands,
            IEnumerable<string> commands => commands.ToArray(),
            _ => Array.Empty<string>()
        };
    }

    public static bool IsFestivalEvent(SEvent currentEvent, string[] commands, string eventId)
    {
        return currentEvent.isFestival
               || Game1.isFestival()
               || HasFestivalData(currentEvent)
               || IsFestivalAssetName(GetEventSourceAssetName(currentEvent))
               || IsFestivalId(eventId)
               || commands.Any(IsFestivalCommand);
    }

    private static bool HasFestivalData(SEvent currentEvent)
    {
        object? assetName = currentEvent.GetType().GetField("festivalDataAssetName", FieldFlags)?.GetValue(currentEvent);
        if (assetName is string rawAssetName && !string.IsNullOrWhiteSpace(rawAssetName))
            return true;

        object? festivalData = currentEvent.GetType().GetField("festivalData", FieldFlags)?.GetValue(currentEvent);
        return festivalData is not null;
    }

    private static bool IsFestivalAssetName(string assetName)
    {
        string normalized = NormalizeAssetName(assetName);
        return normalized.StartsWith("Data/Festivals/", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains("/Festivals/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFestivalId(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId))
            return false;

        string normalized = eventId.Trim();
        return IsSeasonDayId(normalized, "spring")
               || IsSeasonDayId(normalized, "summer")
               || IsSeasonDayId(normalized, "fall")
               || IsSeasonDayId(normalized, "winter");
    }

    private static bool IsSeasonDayId(string eventId, string season)
    {
        if (!eventId.StartsWith(season, StringComparison.OrdinalIgnoreCase))
            return false;

        return int.TryParse(eventId[season.Length..], out int day) && day is >= 1 and <= 28;
    }

    private static bool IsFestivalCommand(string command)
    {
        return command.Contains("festival", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetEventSourceAssetName(SEvent currentEvent)
    {
        object? value = currentEvent.GetType().GetField("fromAssetName", FieldFlags)?.GetValue(currentEvent);
        return value as string ?? string.Empty;
    }

    private static string NormalizeAssetName(string assetName)
    {
        return assetName.Replace('\\', '/').Trim();
    }
}
