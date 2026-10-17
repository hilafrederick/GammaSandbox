using System;

namespace GammaSandbox.Models
{
    /// <summary>
    /// Represents a selectable CPU worker thread configuration option with load percentage,
    /// recommended status, and warning badges for full CPU core saturation.
    /// </summary>
    public sealed class CpuThreadOption : IEquatable<CpuThreadOption>, IEquatable<int>
    {
        public int Threads { get; init; }
        public int MaxProcessors { get; init; }
        public int Percent { get; init; }
        public bool IsRecommended { get; init; }
        public bool IsMaxLoad { get; init; }
        public string ShortTitle => Threads.ToString();
        public string Title => $"{Threads} {(Threads == 1 ? "thread" : "threads")}";
        public string BadgeText { get; init; } = string.Empty;
        public string BadgeBackground { get; init; } = "#F1F5F9";
        public string BadgeBorder { get; init; } = "#CBD5E1";
        public string BadgeForeground { get; init; } = "#475569";
        public string ToolTipText { get; init; } = string.Empty;

        public static implicit operator int(CpuThreadOption opt) => opt.Threads;

        public override string ToString() => $"{Threads} ({BadgeText})";

        public bool Equals(CpuThreadOption? other) => other != null && Threads == other.Threads;

        public bool Equals(int other) => Threads == other;

        public override bool Equals(object? obj)
        {
            if (obj is CpuThreadOption other) return Threads == other.Threads;
            if (obj is int intVal) return Threads == intVal;
            return false;
        }

        public override int GetHashCode() => Threads.GetHashCode();
    }
}
