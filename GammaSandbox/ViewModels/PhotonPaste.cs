using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

// A paste is staged outside the working copy. The review and the apply action use
// the same parsed values, including zero-weight rows and unrounded energies.
internal sealed class PhotonPaste
{
    private readonly List<DiscreteLineItem> _lines = new();
    private readonly List<SpectrumBinItem> _bins = new();
    private readonly List<string> _errors = new();
    private readonly List<string> _rows = new();

    public bool Binned { get; }
    public IReadOnlyList<DiscreteLineItem> Lines => _lines;
    public IReadOnlyList<SpectrumBinItem> Bins => _bins;
    public IReadOnlyList<string> Errors => _errors;
    public IReadOnlyList<string> Rows => _rows;
    public double AxisMaximum { get; }

    public PhotonPaste(string? text, bool binned, double currentMaximum)
    {
        Binned = binned;
        using var reader = new StringReader(text ?? "");
        int number = 0;
        while (reader.ReadLine() is { } raw)
        {
            number++;
            string row = raw.Trim();
            if (row.Length == 0 || row.StartsWith('#') || row.StartsWith("//", StringComparison.Ordinal)) continue;
            bool separated = row.Contains(',') || row.Contains(';');
            var fields = separated
                ? row.Split([',', ';'], StringSplitOptions.TrimEntries)
                : row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string? reason = binned ? ParseBin(fields, number) : ParseLine(fields, number, separated);
            if (reason != null) _errors.Add($"Line {number} · {reason}");
        }
        double total = binned ? _bins.Sum(b => b.Weight) : _lines.Sum(l => l.Intensity);
        if (_rows.Count == 0 && _errors.Count == 0) _errors.Add("Enter at least one data row.");
        if (_rows.Count > 0 && (!double.IsFinite(total) || total <= 0))
            _errors.Add("The total weight must be positive and finite.");

        AxisMaximum = currentMaximum;
        if (_rows.Count == 0) return;
        double upper = binned ? _bins.Max(b => b.EMaxKeV) * 1.15 : _lines.Max(l => l.EnergyKeV) * 1.25;
        double step = binned ? 100 : 500;
        if (upper > currentMaximum) AxisMaximum = Math.Ceiling(upper / step) * step;
        if (!double.IsFinite(AxisMaximum)) _errors.Add("The resulting MCA maximum must be finite.");
    }

    private static bool Number(string field, out double value) =>
        double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private string? ParseBin(string[] fields, int number)
    {
        if (fields.Length != 3) return "Expected lower energy, upper energy and weight.";
        if (!Number(fields[0], out double lo) || !Number(fields[1], out double hi) ||
            lo < 0 || hi <= lo || !double.IsFinite(lo + hi))
            return "Use finite bounds in keV with 0 ≤ lower < upper.";
        if (!Number(fields[2], out double weight) || weight < 0 || !double.IsFinite(lo + hi + weight))
            return "Use a finite, nonnegative bin weight.";
        _bins.Add(new(lo, hi, weight));
        _rows.Add($"{number}   {lo}–{hi} keV   ·   weight {weight}");
        return null;
    }

    private string? ParseLine(string[] fields, int number, bool separated)
    {
        if (!Number(fields[0], out double energy) || energy <= 0) return "Enter a positive finite energy in keV.";
        if (!double.IsFinite(energy * 1.25)) return "Energy is too large for a finite MCA maximum.";
        double intensity = 1;
        if (fields.Length > 1 && (!Number(fields[1], out intensity) || intensity < 0))
            return "Use a finite, nonnegative intensity.";
        // Legacy lists can include a group number. It never changes photon multiplicity.
        int first = fields.Length > 2 && int.TryParse(fields[2], out _) ? 3 : 2;
        string label = fields.Length > first ? string.Join(separated ? "," : " ", fields.Skip(first)) : $"{energy:G} keV";
        _lines.Add(new(energy, intensity, label));
        _rows.Add($"{number}   {energy} keV   ·   {intensity}   ·   {label}");
        return null;
    }
}
