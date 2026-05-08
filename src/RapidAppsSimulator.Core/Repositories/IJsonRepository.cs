using RapidAppsSimulator.Core.Models;

namespace RapidAppsSimulator.Core.Repositories;

public interface IJsonRepository
{
    string Serialize(PackageModel package);
    PackageModel Deserialize(string json);
    void WriteToFile(string path, PackageModel package);
    PackageModel ReadFromFile(string path);
}
