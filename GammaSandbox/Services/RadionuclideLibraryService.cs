using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using GammaSandbox.Models;

namespace GammaSandbox.Services
{
    public class RadionuclideLibraryService
    {
        private static readonly Lazy<RadionuclideLibraryService> _instance = new(() => new RadionuclideLibraryService());
        public static RadionuclideLibraryService Instance => _instance.Value;

        private readonly List<NuclideDefinition> _nuclides = new();
        private readonly object _lock = new();
        private bool _loaded = false;

        public IReadOnlyList<NuclideDefinition> Nuclides
        {
            get
            {
                EnsureLoaded();
                return _nuclides;
            }
        }

        public void EnsureLoaded()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                LoadLibrary();
                _loaded = true;
            }
        }

        public void LoadLibrary()
        {
            _nuclides.Clear();

            string[] candidatePaths =
            {
                Path.Combine(AppContext.BaseDirectory, "data", "radionuclides.json"),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "data", "radionuclides.json"),
                Path.Combine(Directory.GetCurrentDirectory(), "data", "radionuclides.json"),
                @"D:\dev-hub\avalonia\GammaSandbox\GammaSandbox\data\radionuclides.json"
            };

            string? foundPath = candidatePaths.FirstOrDefault(p => File.Exists(p));
            if (foundPath != null)
            {
                try
                {
                    string json = File.ReadAllText(foundPath);
                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        Converters = { new JsonStringEnumConverter() }
                    };
                    var list = JsonSerializer.Deserialize<List<NuclideDefinition>>(json, options);
                    if (list != null && list.Count > 0)
                    {
                        foreach (var n in list)
                        {
                            n.SynchronizeCollections();
                            _nuclides.Add(n);
                        }
                        return;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[RadionuclideLibraryService] Failed to parse {foundPath}: {ex.Message}");
                }
            }

            // Fallback in-memory defaults if file cannot be read
            foreach (var n in RadionuclideLibrary.FallbackNuclides)
            {
                n.SynchronizeCollections();
                _nuclides.Add(n);
            }
        }

        public NuclideDefinition GetById(string id)
        {
            EnsureLoaded();
            return FindById(id) ?? (_nuclides.Count > 0 ? _nuclides[0] : new NuclideDefinition());
        }

        public NuclideDefinition? FindById(string id)
        {
            EnsureLoaded();
            if (string.IsNullOrWhiteSpace(id)) return null;

            string cleanQuery = id.Replace("-", "").Replace("_", "").Trim();
            var found = _nuclides.FirstOrDefault(n =>
                string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n.Name, id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n.Id.Replace("-", "").Replace("_", ""), cleanQuery, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n.Name.Replace("-", "").Replace("_", ""), cleanQuery, StringComparison.OrdinalIgnoreCase));

            return found;
        }
    }
}
