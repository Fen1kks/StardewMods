namespace PackJunimo.Models;

internal sealed class SpiritRingSaveData
{
    public bool MineRingCollected { get; set; }

    public string? MineRingGuid { get; set; }

    public bool WizardFallbackQueued { get; set; }

    public bool WizardFallbackQuestAdded { get; set; }

    public bool WizardFallbackCompleted { get; set; }
}
