using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PackJunimo.Models;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Objects;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.Quests;
using SObject = StardewValley.Object;

namespace PackJunimo.Services;

internal sealed class SpiritRingService
{
    private static readonly Vector2 MineLevelFallbackTile = new(11, 9);
    private static readonly Color RingLightColor = new(120, 255, 190);
    private const float EquippedRingLightRadius = 3f;

    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly ModConfig config;

    private SpiritRingSaveData saveData = new();

    public SpiritRingService(IModHelper helper, IMonitor monitor, ModConfig config)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.config = config;
    }

    public void Register()
    {
        this.helper.Events.Content.AssetRequested += this.OnAssetRequested;
        this.helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        this.helper.Events.GameLoop.Saving += this.OnSaving;
        this.helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        this.helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        this.helper.Events.Player.Warped += this.OnWarped;
        this.helper.Events.Input.ButtonPressed += this.OnButtonPressed;
        this.helper.Events.World.ObjectListChanged += this.OnObjectListChanged;

        this.helper.ConsoleCommands.Add(
            "packjunimo_ring",
            "Adds a Spirit Ring to your inventory. Usage: packjunimo_ring",
            this.OnDebugRingCommand);
    }

    private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(PackJunimoConstants.SpiritRingTextureAsset))
        {
            e.LoadFromModFile<Texture2D>(PackJunimoConstants.SpiritRingTexturePath, AssetLoadPriority.Exclusive);
            return;
        }

        if (e.NameWithoutLocale.IsEquivalentTo("Data/Mail"))
        {
            e.Edit(asset =>
            {
                IDictionary<string, string> data = asset.AsDictionary<string, string>().Data;
                data[PackJunimoConstants.WizardFallbackMailId] = this.helper.Translation.Get("mail.wizard-fallback");
            });
            return;
        }

        if (!e.NameWithoutLocale.IsEquivalentTo("Data/Objects"))
            return;

        e.Edit(asset =>
        {
            IDictionary<string, ObjectData> data = asset.AsDictionary<string, ObjectData>().Data;

            data[PackJunimoConstants.SpiritRingItemId] = new ObjectData
            {
                Name = "Spirit Ring",
                DisplayName = this.helper.Translation.Get("item.spirit-ring.name"),
                Description = this.helper.Translation.Get("item.spirit-ring.description"),
                Type = "Ring",
                Category = -96,
                Price = 0,
                Texture = PackJunimoConstants.SpiritRingTextureAsset,
                SpriteIndex = 0,
                Edibility = -300,
                CanBeGivenAsGift = false,
                CanBeTrashed = false,
                ExcludeFromFishingCollection = true,
                ExcludeFromShippingCollection = true,
                ExcludeFromRandomSale = true,
                ContextTags = new List<string>
                {
                    "pack_junimo_item",
                    "spirit_ring"
                },
                CustomFields = new Dictionary<string, string>
                {
                    [PackJunimoConstants.SpiritRingItemKindKey] = "SpiritRing"
                }
            };
        });
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        this.saveData = this.helper.Data.ReadSaveData<SpiritRingSaveData>(PackJunimoConstants.SaveDataKey) ?? new SpiritRingSaveData();
        this.EnsureMineRingGuid();

        if (this.PlayerAlreadyHasSpiritRing())
        {
            this.saveData.MineRingCollected = true;
            this.saveData.WizardFallbackCompleted = true;
            this.WriteSaveData();
        }

        this.TryQueueWizardFallbackMail();
        this.TryPlaceMineRingChest(Game1.currentLocation);
    }

    private void OnSaving(object? sender, SavingEventArgs e)
    {
        this.WriteSaveData();
        this.CleanupAllLightSources();
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        this.saveData = new SpiritRingSaveData();
        this.CleanupAllLightSources();
    }

    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        if (!e.IsLocalPlayer)
            return;

        this.CleanupAllLightSources();
        this.TryPlaceMineRingChest(e.NewLocation);
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;

        this.UpdateEquippedRingLight();
        this.TryAddWizardFallbackQuest();

        if (e.IsMultipleOf(60) && this.PlayerAlreadyHasSpiritRing())
        {
            this.saveData.MineRingCollected = true;
            this.saveData.WizardFallbackCompleted = true;
            this.WriteSaveData();
        }
    }

    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!Context.IsWorldReady || !Context.IsPlayerFree || !e.Button.IsActionButton())
            return;

        if (!this.ShouldCompleteWizardFallback())
            return;

        NPC? wizard = Game1.currentLocation.characters.FirstOrDefault(npc => npc.Name == "Wizard");
        if (wizard is null)
            return;

        if (Vector2.Distance(Game1.player.Tile, wizard.Tile) > 2f)
            return;

        this.helper.Input.Suppress(e.Button);
        this.CompleteWizardFallback(wizard);
    }

    private void OnObjectListChanged(object? sender, ObjectListChangedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;

        foreach (KeyValuePair<Vector2, SObject> pair in e.Removed)
        {
            if (this.IsSpiritRingMineChest(pair.Value))
            {
                this.saveData.MineRingCollected = true;
                this.WriteSaveData();
            }
        }
    }

    private void OnDebugRingCommand(string command, string[] args)
    {
        if (!Context.IsWorldReady)
        {
            this.monitor.Log("Load a save before using this command.", LogLevel.Warn);
            return;
        }

        if (!this.config.EnableDebugCommands)
        {
            this.monitor.Log("Debug commands are disabled in config.json.", LogLevel.Warn);
            return;
        }

        Ring ring = this.CreateRing(Guid.NewGuid().ToString("N"));

        if (!Game1.player.addItemToInventoryBool(ring))
            Game1.createItemDebris(ring, Game1.player.Position, Game1.player.FacingDirection, Game1.currentLocation);

        this.monitor.Log($"Added Spirit Ring with GUID {ring.modData[PackJunimoConstants.SpiritRingGuidKey]}.", LogLevel.Info);
    }

    private Ring CreateRing(string guid)
    {
        var ring = ItemRegistry.Create<Ring>(PackJunimoConstants.SpiritRingQualifiedItemId, 1, 0, allowNull: false);
        ring.Stack = 1;
        ring.modData[PackJunimoConstants.SpiritRingGuidKey] = guid;
        ring.modData[PackJunimoConstants.SpiritRingItemKindKey] = "SpiritRing";
        return ring;
    }

    private void TryPlaceMineRingChest(GameLocation? location)
    {
        if (location is not MineShaft mine || mine.mineLevel != 120 || this.saveData.MineRingCollected || this.saveData.WizardFallbackQueued)
            return;

        this.EnsureMineRingGuid();

        if (location.Objects.Pairs.Any(pair => this.IsSpiritRingMineChest(pair.Value)))
            return;

        Vector2 targetTile = this.GetMineRingChestTile(location);
        if (location.Objects.ContainsKey(targetTile))
        {
            Vector2? fallbackTile = this.FindNearbyOpenTile(location, targetTile);
            if (fallbackTile is null)
            {
                this.monitor.Log($"Could not place the Spirit Ring chest on mine level 120 because tile {targetTile} and nearby fallback tiles are occupied.", LogLevel.Warn);
                return;
            }

            targetTile = fallbackTile.Value;
        }

        Chest chest = this.CreateMineRingChest(targetTile);
        location.Objects.Add(targetTile, chest);
    }

    private Chest CreateMineRingChest(Vector2 tile)
    {
        var chest = new Chest(false, tile, "130");
        chest.modData[PackJunimoConstants.MineChestKey] = "true";
        chest.Items.Add(this.CreateRing(this.saveData.MineRingGuid!));
        return chest;
    }

    private Vector2 GetMineRingChestTile(GameLocation location)
    {
        foreach (KeyValuePair<Vector2, SObject> pair in location.Objects.Pairs)
        {
            if (pair.Value is Chest && !this.IsSpiritRingMineChest(pair.Value))
                return pair.Key + new Vector2(2, 0);
        }

        return MineLevelFallbackTile;
    }

    private Vector2? FindNearbyOpenTile(GameLocation location, Vector2 origin)
    {
        for (int radius = 1; radius <= 3; radius++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                for (int y = -radius; y <= radius; y++)
                {
                    Vector2 candidate = origin + new Vector2(x, y);
                    if (!location.Objects.ContainsKey(candidate) && location.isTileLocationOpen(candidate))
                        return candidate;
                }
            }
        }

        return null;
    }

    private void EnsureMineRingGuid()
    {
        if (!string.IsNullOrWhiteSpace(this.saveData.MineRingGuid))
            return;

        this.saveData.MineRingGuid = Guid.NewGuid().ToString("N");
        this.WriteSaveData();
    }

    private void TryQueueWizardFallbackMail()
    {
        if (this.saveData.MineRingCollected || this.saveData.WizardFallbackCompleted || this.PlayerAlreadyHasSpiritRing())
            return;

        if (Game1.player.deepestMineLevel < 120 && !Game1.player.hasSkullKey)
            return;

        this.saveData.WizardFallbackQueued = true;

        if (!Game1.player.mailReceived.Contains(PackJunimoConstants.WizardFallbackMailId)
            && !Game1.player.mailbox.Contains(PackJunimoConstants.WizardFallbackMailId))
        {
            Game1.player.mailbox.Add(PackJunimoConstants.WizardFallbackMailId);
        }

        this.WriteSaveData();
    }

    private void TryAddWizardFallbackQuest()
    {
        if (!this.saveData.WizardFallbackQueued
            || this.saveData.WizardFallbackCompleted
            || this.saveData.WizardFallbackQuestAdded
            || !Game1.player.mailReceived.Contains(PackJunimoConstants.WizardFallbackMailId)
            || this.PlayerHasQuest(PackJunimoConstants.WizardFallbackQuestId))
        {
            return;
        }

        Game1.player.questLog.Add(this.CreateWizardFallbackQuest());
        this.saveData.WizardFallbackQuestAdded = true;
        this.WriteSaveData();

        Game1.addHUDMessage(new HUDMessage(this.helper.Translation.Get("hud.wizard-quest-added"), HUDMessage.newQuest_type));
    }

    private Quest CreateWizardFallbackQuest()
    {
        var quest = new Quest
        {
            _questTitle = this.helper.Translation.Get("quest.wizard-fallback.title"),
            _questDescription = this.helper.Translation.Get("quest.wizard-fallback.description"),
            _currentObjective = this.helper.Translation.Get("quest.wizard-fallback.objective")
        };

        quest.id.Value = PackJunimoConstants.WizardFallbackQuestId;
        quest.questType.Value = Quest.type_basic;
        quest.accepted.Value = true;
        quest.showNew.Value = true;
        quest.canBeCancelled.Value = false;

        return quest;
    }

    private bool ShouldCompleteWizardFallback()
    {
        return this.saveData.WizardFallbackQueued
            && !this.saveData.WizardFallbackCompleted
            && Game1.player.mailReceived.Contains(PackJunimoConstants.WizardFallbackMailId)
            && !this.PlayerAlreadyHasSpiritRing();
    }

    private void CompleteWizardFallback(NPC wizard)
    {
        this.EnsureMineRingGuid();

        Ring ring = this.CreateRing(this.saveData.MineRingGuid!);
        if (!Game1.player.addItemToInventoryBool(ring))
            Game1.createItemDebris(ring, Game1.player.Position, Game1.player.FacingDirection, Game1.currentLocation);

        this.saveData.MineRingCollected = true;
        this.saveData.WizardFallbackCompleted = true;
        this.WriteSaveData();

        if (this.PlayerHasQuest(PackJunimoConstants.WizardFallbackQuestId))
            Game1.player.completeQuest(PackJunimoConstants.WizardFallbackQuestId);

        Game1.DrawDialogue(new Dialogue(
            wizard,
            "Fen1kks.PackJunimo.WizardFallbackComplete",
            this.helper.Translation.Get("dialogue.wizard-fallback.complete")));
    }

    private bool PlayerHasQuest(string questId)
    {
        return Game1.player.questLog.Any(quest => quest.id.Value == questId && !quest.completed.Value);
    }

    private bool PlayerAlreadyHasSpiritRing()
    {
        return this.ContainsSpiritRing(Game1.player.Items)
            || this.PlayerIsWearingSpiritRing()
            || this.WorldContainsSpiritRing();
    }

    private bool PlayerIsWearingSpiritRing()
    {
        return this.GetEquippedRingsForDetection().Any(this.IsSpiritRing);
    }

    private IEnumerable<Item> GetEquippedRingsForDetection()
    {
        foreach (Item item in this.ExpandRingForDetection(Game1.player.leftRing.Value))
            yield return item;

        foreach (Item item in this.ExpandRingForDetection(Game1.player.rightRing.Value))
            yield return item;

        foreach (Item item in Game1.player.GetEquippedItems())
        {
            foreach (Item expandedItem in this.ExpandRingForDetection(item))
                yield return expandedItem;
        }

    }

    private IEnumerable<Item> ExpandRingForDetection(Item? item, int depth = 0)
    {
        if (item is null || depth > 4)
            yield break;

        yield return item;

        if (item is not CombinedRing combinedRing)
            yield break;

        foreach (Ring innerRing in combinedRing.combinedRings)
        {
            foreach (Item expandedItem in this.ExpandRingForDetection(innerRing, depth + 1))
                yield return expandedItem;
        }
    }

    private bool WorldContainsSpiritRing()
    {
        foreach (GameLocation location in Game1.locations)
        {
            foreach (KeyValuePair<Vector2, SObject> pair in location.Objects.Pairs)
            {
                if (pair.Value is Chest chest && this.ContainsSpiritRing(chest.Items))
                    return true;
            }
        }

        return false;
    }

    private bool ContainsSpiritRing(IEnumerable<Item?> items)
    {
        foreach (Item? item in items)
        {
            if (this.IsSpiritRing(item))
                return true;

            if (item is Chest chest && this.ContainsSpiritRing(chest.Items))
                return true;
        }

        return false;
    }

    private bool IsSpiritRing(Item? item)
    {
        if (item is null)
            return false;

        if (item.modData.ContainsKey(PackJunimoConstants.SpiritRingGuidKey))
            return true;

        if (item.modData.TryGetValue(PackJunimoConstants.SpiritRingItemKindKey, out string itemKind)
            && itemKind == "SpiritRing")
        {
            return true;
        }

        return item.QualifiedItemId == PackJunimoConstants.SpiritRingQualifiedItemId
            || item.ItemId == PackJunimoConstants.SpiritRingItemId
            || ItemRegistry.HasItemId(item, PackJunimoConstants.SpiritRingItemId);
    }

    private bool IsSpiritRingMineChest(Item? item)
    {
        return item is Chest chest && chest.modData.ContainsKey(PackJunimoConstants.MineChestKey);
    }

    private void UpdateEquippedRingLight()
    {
        string lightId = PackJunimoConstants.EquippedLightIdPrefix + Game1.player.UniqueMultiplayerID;

        if (!this.config.EnableEquippedRingLight || !this.PlayerIsWearingSpiritRing())
        {
            this.RemoveLightSource(lightId);
            return;
        }

        this.SetLightSource(lightId, Game1.player.Position + new Vector2(32f, 32f), EquippedRingLightRadius);
    }

    private void SetLightSource(string id, Vector2 position, float radius)
    {
        LightSource light = this.CreateLight(id, position, radius);
        Game1.currentLightSources[id] = light;

        if (Game1.currentLocation is not null)
            Game1.currentLocation.sharedLights[id] = light;
    }

    private void RemoveLightSource(string id)
    {
        Game1.currentLightSources.Remove(id);

        foreach (GameLocation location in Game1.locations)
        {
            if (location.hasLightSource(id))
                location.removeLightSource(id);
        }
    }

    private LightSource CreateLight(string id, Vector2 position, float radius)
    {
        return new LightSource(
            id,
            LightSource.lantern,
            position,
            radius,
            RingLightColor,
            LightSource.LightContext.None,
            Game1.player.UniqueMultiplayerID,
            null!);
    }

    private void CleanupAllLightSources()
    {
        foreach (string id in Game1.currentLightSources.Keys.Where(id => id.StartsWith(PackJunimoConstants.LightIdPrefix, StringComparison.Ordinal)).ToArray())
            Game1.currentLightSources.Remove(id);

        foreach (GameLocation location in Game1.locations)
        {
            foreach (string id in location.sharedLights.Keys.Where(id => id.StartsWith(PackJunimoConstants.LightIdPrefix, StringComparison.Ordinal)).ToArray())
                location.removeLightSource(id);
        }
    }

    private void WriteSaveData()
    {
        this.helper.Data.WriteSaveData(PackJunimoConstants.SaveDataKey, this.saveData);
    }
}
