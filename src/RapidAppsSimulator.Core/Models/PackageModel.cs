using System.Text.Json.Serialization;

namespace RapidAppsSimulator.Core.Models;

public sealed class PackageEnvelope
{
    [JsonPropertyName("package")]
    public PackageModel Package { get; set; } = new();
}

public sealed class PackageModel
{
    [JsonPropertyName("ball_count")]
    public int BallCount { get; set; }

    [JsonPropertyName("rows")]
    public int Rows { get; set; }

    [JsonPropertyName("columns")]
    public int Columns { get; set; }

    [JsonPropertyName("pitch_row")]
    public double? PitchRow { get; set; }

    [JsonPropertyName("pitch_col")]
    public double? PitchCol { get; set; }

    [JsonPropertyName("row_naming")]
    public string RowNaming { get; set; } = "letters";

    [JsonPropertyName("col_naming")]
    public string ColNaming { get; set; } = "numbers";

    [JsonPropertyName("origin")]
    public OriginModel Origin { get; set; } = new();

    [JsonPropertyName("body_size")]
    public BodySizeModel BodySize { get; set; } = new();

    [JsonPropertyName("ball_diameter")]
    public double? BallDiameter { get; set; }

    [JsonPropertyName("missing_balls")]
    public List<string> MissingBalls { get; set; } = new();
}

public sealed class OriginModel
{
    [JsonPropertyName("pin")]
    public string Pin { get; set; } = "";

    [JsonPropertyName("corner")]
    public string Corner { get; set; } = "";
}

public sealed class BodySizeModel
{
    [JsonPropertyName("width")]
    public double? Width { get; set; }

    [JsonPropertyName("height")]
    public double? Height { get; set; }
}
