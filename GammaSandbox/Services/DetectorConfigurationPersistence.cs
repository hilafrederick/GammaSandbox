using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using GammaSandbox.Models;

namespace GammaSandbox.Services;

/// <summary>Versioned detector settings; old full SimulationConfig JSON keeps its numeric meaning.</summary>
public static class DetectorConfigurationPersistence
{
    public static string Save(SimulationConfig configuration)
    {
        DetectorValidation.Validate(configuration);
        return JsonSerializer.Serialize(new { Version=1, Configuration=configuration.DetectorSnapshot() },new JsonSerializerOptions { WriteIndented=true });
    }
    public static SimulationConfig Load(string json)
    {
        var root=JsonNode.Parse(json)?.AsObject() ?? throw new ArgumentException("Empty detector configuration.");
        if(root["Version"] != null && root["Version"]!.GetValue<int>() != 1) throw new ArgumentException("Unsupported detector configuration version.");
        var config=(root["Configuration"] ?? root).Deserialize<SimulationConfig>() ?? throw new ArgumentException("Invalid detector configuration.");
        DetectorValidation.Validate(config);
        return config;
    }
}
