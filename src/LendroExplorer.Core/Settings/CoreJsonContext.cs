using System.Text.Json.Serialization;
using LendroExplorer.Core.Setup;

namespace LendroExplorer.Core.Settings;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(InstallManifest))]
[JsonSerializable(typeof(FolderViewState))]
[JsonSerializable(typeof(Dictionary<string, FolderViewState>))]
[JsonSerializable(typeof(SessionState))]
public sealed partial class CoreJsonContext : JsonSerializerContext;
