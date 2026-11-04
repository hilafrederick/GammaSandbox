using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

/// <summary>A browser entry, including the current edited definition without inventing a transport preset.</summary>
public sealed record DetectorPresetChoice(string Name, string BadgeText, DetectorPreset? Preset, bool IsCurrentCustom = false);
