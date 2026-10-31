using System;
using System.Collections.Generic;
using System.Linq;

namespace GammaSandbox.Models;

// Immutable source at acquisition start (after cooling). Time is an integrated
// mean exposure, not computer wall time or a sampled radioactive waiting time.
public sealed record DecayComponent(string Id, double ActivityBq, double HalfLifeSeconds,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ActivitySupport? Support = null)
{
    public double Lambda => double.IsFinite(HalfLifeSeconds) && HalfLifeSeconds > 0
        ? Math.Log(2) / HalfLifeSeconds : 0;
}

public sealed class AcquisitionClock
{
    private readonly DecayComponent[] _components;
    public IReadOnlyList<DecayComponent> Components { get; }
    public double InitialRate { get; }
    public long MaximumHistories { get; }

    public AcquisitionClock(IEnumerable<DecayComponent> components)
    {
        _components = components.Where(c => c.ActivityBq > 0).ToArray();
        if (_components.Length == 0 || _components.Any(c => !double.IsFinite(c.ActivityBq)))
            throw new ArgumentException("The source must have positive, finite activity.");
        Components = Array.AsReadOnly(_components);
        InitialRate = _components.Sum(c => c.ActivityBq);
        if (!double.IsFinite(InitialRate)) throw new ArgumentException("Total source activity must be finite.");
        double inventory = _components.Sum(c => c.Lambda == 0 ? double.PositiveInfinity : c.ActivityBq / c.Lambda);
        // An exactly exhausted exponential source is approached only at infinite time.
        MaximumHistories = inventory >= long.MaxValue ? long.MaxValue : (long)Math.Max(0, Math.Floor(Math.BitDecrement(inventory)));
    }

    internal static double OneMinusExp(double x) => x < 1e-5
        ? x * (1 - x / 2 + x * x / 6 - x * x * x / 24 + x * x * x * x / 120)
        : 1 - Math.Exp(-x);

    public double RateAtTime(double time) => _components.Sum(c => c.ActivityBq * Math.Exp(-c.Lambda * time));
    public double ExpectedDuring(double start, double duration) => _components.Sum(c => c.Lambda == 0
        ? c.ActivityBq * duration
        : c.ActivityBq * Math.Exp(-c.Lambda * start) * OneMinusExp(c.Lambda * duration) / c.Lambda);

    public double TimeAtHistories(double histories)
    {
        if (histories == 0) return 0;
        if (!double.IsFinite(histories) || histories < 0 || histories > MaximumHistories)
            throw new ArgumentOutOfRangeException(nameof(histories), "Requested histories exceed the remaining source inventory.");
        if (_components.Length == 1)
        {
            var c = _components[0];
            if (c.Lambda == 0) return histories / c.ActivityBq;
            double x = histories * c.Lambda / c.ActivityBq;
            double log = x < 1e-5 ? x * (1 + x / 2 + x * x / 3 + x * x * x / 4) : -Math.Log(1 - x);
            return log / c.Lambda;
        }
        double lower = 0, upper = histories / InitialRate;
        while (ExpectedDuring(0, upper) < histories) upper *= 2;
        double time = (lower + upper) / 2;
        for (int i = 0; i < 100; i++)
        {
            double error = ExpectedDuring(0, time) - histories;
            if (Math.Abs(error) <= 2e-13 * Math.Max(1, histories)) return time;
            if (error < 0) lower = time; else upper = time;
            double candidate = time - error / RateAtTime(time);
            time = double.IsFinite(candidate) && candidate > lower && candidate < upper ? candidate : (lower + upper) / 2;
        }
        return time;
    }

    public double Duration(long startHistory, long histories) => TimeAtHistories(startHistory + (double)histories) - TimeAtHistories(startHistory);
    public double RateAtHistories(long histories) => RateAtTime(TimeAtHistories(histories));
    public long HistoriesForDuration(long startHistory, double duration) =>
        (long)Math.Clamp(Math.Round(ExpectedDuring(TimeAtHistories(startHistory), duration)), 0, Math.Min(1_000_000_000L, MaximumHistories - startHistory));
    public bool SameSource(AcquisitionClock other) => _components.SequenceEqual(other._components);
    public string DescribeAt(long histories)
    {
        double time = TimeAtHistories(histories), total = RateAtTime(time);
        return string.Join(" • ", _components.Select(c => {
            double rate = c.ActivityBq * Math.Exp(-c.Lambda * time);
            return $"{c.Id}: {rate / 1000:G5} kBq ({(total > 0 ? rate / total * 100 : 0):F2}% of decays)";
        }));
    }

    public static AcquisitionClock Create(SourceEmissionMode mode, NuclideDefinition? nuclide,
        double activityKBq, double coolingSeconds, double emissionRate, IReadOnlyList<SourceNuclideItem>? mixture,
        PhotonSourceSettings? photonSource = null)
    {
        if (mode == SourceEmissionMode.DiscreteLines && photonSource != null)
            return photonSource.CreateClock(emissionRate);
        if (mode != SourceEmissionMode.RadioactiveDecay)
            return new(new[] { new DecayComponent("Photons", emissionRate, double.PositiveInfinity) });
        if (mixture != null && mixture.Count > 0)
            return new(mixture.Where(n => n.IsEnabled).Select(n =>
                new DecayComponent(n.Nuclide.Id, n.CurrentActivityKBq * 1000, n.ActivityHalfLifeSeconds, n.Support)));
        double halfLife = nuclide?.HalfLifeSeconds ?? double.PositiveInfinity;
        return new(new[] { new DecayComponent(nuclide?.Id ?? "Source",
            NuclideDefinition.CalculateActivityAtTime(activityKBq * 1000, halfLife, coolingSeconds), halfLife) });
    }
}
