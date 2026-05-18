# Cutscene Skipper API

This API is exposed through SMAPI:

```csharp
var api = Helper.ModRegistry.GetApi<IAutonomousCutsceneSkipperApi>("Fen1kks.CutsceneSkipper");
```

External mods can either reference this mod DLL or copy the public API surface from
`Api/IAutonomousCutsceneSkipperApi.cs`.

## Fixed Command Weight

Use this when a custom event command always has the same heuristic value.

```csharp
api?.RegisterCommandWeight(
    ownerModId: ModManifest.UniqueID,
    commandName: "myCustomReward",
    score: 250);
```

## Dynamic Command Scorer

Use this when score depends on command arguments.

```csharp
api?.RegisterCommandScorer(
    ownerModId: ModManifest.UniqueID,
    commandName: "myFriendship",
    scorer: context =>
    {
        // Example command: myFriendship Leah 50
        if (context.Tokens.Count < 3 || !int.TryParse(context.Tokens[2], out int amount))
            return 0;

        return amount;
    });
```

## Custom Command Executor

Executors run only for commands in the selected route. Throwing aborts auto-skip and
leaves the event running.

```csharp
api?.RegisterCommandExecutor(
    ownerModId: ModManifest.UniqueID,
    commandName: "myFlag",
    executor: context =>
    {
        // Example command: myFlag SomePersistentFlag
        if (context.Tokens.Count >= 2)
            Game1.player.modData[$"{ModManifest.UniqueID}/{context.Tokens[1]}"] = "true";
    });
```

## Branch Selector

Return a valid branch index to override score-based selection, or `null` to let the
skipper decide normally.

```csharp
api?.RegisterBranchSelector(
    ownerModId: ModManifest.UniqueID,
    selector: context =>
    {
        if (context.EventId != "123456")
            return null;

        return context.Branches
            .OrderByDescending(branch => branch.Score)
            .First()
            .Index;
    });
```

## Context Notes

- `EventCommandContext.EventId` is the current event ID when available.
- `LocationName` is `Game1.currentLocation.NameOrUniqueName`.
- `Tokens[0]` is the command name.
- `BranchIndex` and `BranchLabel` are null for non-branch commands.
- `BranchOption.Score` includes vanilla scoring plus registered custom command scores.
