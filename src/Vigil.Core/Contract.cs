using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vigil.Core;

public sealed record Signal(string Id, string Type, string Access, string? Unit,
    double[]? Range, bool MeasurementStatus)
{
    public bool Matches(object? value) => Type switch
    {
        "Int32" => value is int,
        "UInt32" => value is uint,
        "UInt64" => value is ulong,
        "Float" => value is float f && float.IsFinite(f),
        "Double" => value is double d && double.IsFinite(d),
        "Boolean" => value is bool,
        _ => false
    };
}

public sealed record Contract(
    string NamespaceUri, string Endpoint, string Object, int SamplingMs,
    Signal[] Nodes, Dictionary<string, int> Commands,
    string[] States, string[] Faults, string[] Quality, string[] Results)
{
    public const string Release = "3776efdefaa52c546abb54237c65f2b7d3b9aaad";
    public const string Sha256 = "65F798A132E52EA120194DF4ACF5E43E361330CCAADE0665D54DF1F26040C646";
    public const string LoopbackEndpoint = "opc.tcp://127.0.0.1:4840";

    public static Contract Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != Sha256)
            throw new InvalidDataException("Interlock contract checksum mismatch.");

        return JsonSerializer.Deserialize(bytes, ContractJson.Default.Contract)
            ?? throw new InvalidDataException("Invalid Interlock contract.");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Contract))]
internal partial class ContractJson : JsonSerializerContext;
