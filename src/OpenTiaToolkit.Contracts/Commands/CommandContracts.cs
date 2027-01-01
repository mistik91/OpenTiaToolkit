using System;
using System.Collections.Generic;
using System.Text.Json;

namespace OpenTiaToolkit.Contracts.Commands;

public enum CommandParameterKind
{
    String,
    Integer,
    Boolean,
    StringArray,
    ObjectArray,
    Path,
    Object
}

public enum CommandRisk
{
    ReadOnly,
    Mutating,
    Destructive,
    Online
}

public sealed class CommandParameterContract
{
    public string Name { get; set; } = string.Empty;
    public CommandParameterKind Kind { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool Required { get; set; }
    public JsonElement? DefaultValue { get; set; }
}

public sealed class CommandDescriptor
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public CommandRisk Risk { get; set; }
    public bool SupportsPreview { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EnforcesResolvedFilePolicy { get; set; }
    public IReadOnlyList<CommandParameterContract> Parameters { get; set; } = Array.Empty<CommandParameterContract>();
}

public sealed class CommandInvocation
{
    // Host-only observer. Only the counts travel across the worker pipe.
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<Protocol.TagScanProgress, System.Threading.Tasks.Task>? ReportTagProgress { get; set; }

    public string ProtocolVersion { get; set; } = Protocol.ProtocolConstants.Version;
    public string CorrelationId { get; set; } = Guid.NewGuid().ToString("N");
    public string CommandName { get; set; } = string.Empty;
    public IReadOnlyDictionary<string, JsonElement> Arguments { get; set; } = new Dictionary<string, JsonElement>();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommandFilePolicy? FilePolicy { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CommandFilePolicy
{
    public IReadOnlyList<string> AllowedRoots { get; set; } = Array.Empty<string>();
    public long MaxInputFileBytes { get; set; }
    public bool AllowOverwrite { get; set; }

    public static bool IsHardwareImport(string command) =>
        string.Equals(command, "import-hardware-declaration", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "import-and-provision-plc", StringComparison.OrdinalIgnoreCase);

    public static bool RequiresWorkerEnforcement(string command) =>
        string.Equals(command, "export-vci-object", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "connect-vci-object", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "sync-vci-object", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "export-hmi-screen-winccml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "import-hmi-screen-winccml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "export-plc-alarm-text-list", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "import-plc-alarm-text-list", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "export-hardware-declaration", StringComparison.OrdinalIgnoreCase) ||
        IsHardwareImport(command) ||
        string.Equals(command, "inspect-hardware-declaration", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "compare-hardware-declaration", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "analyze-hardware-compatibility", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "export-library-texts", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "import-library-texts", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "validate-plc-tags", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "apply-blueprint", StringComparison.OrdinalIgnoreCase);
}
