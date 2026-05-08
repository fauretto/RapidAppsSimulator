using System.Text.Json;
using RapidAppsSimulator.Core.Models;

namespace RapidAppsSimulator.Core.Repositories;

public sealed class JsonRepository : IJsonRepository
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = null, // we use [JsonPropertyName] attributes
    };

    public string Serialize(PackageModel package)
    {
        var envelope = new PackageEnvelope { Package = package };
        return JsonSerializer.Serialize(envelope, Options);
    }

    public PackageModel Deserialize(string json)
    {
        var envelope = JsonSerializer.Deserialize<PackageEnvelope>(json, Options)
            ?? throw new InvalidDataException("JSON did not deserialize to a package envelope.");
        return envelope.Package;
    }

    public void WriteToFile(string path, PackageModel package)
        => File.WriteAllText(path, Serialize(package));

    public PackageModel ReadFromFile(string path)
        => Deserialize(File.ReadAllText(path));
}
