using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Commands;
#if OPENTIA_NATIVE_V211
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified.HmiStructureTypes;
using Siemens.Engineering.HmiUnified.ParameterSetTypes;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed partial class HmiParameterSets
{
    private const string NativeRequirement = "Unified HMI parameter sets require the native V21.1 worker and TIA Portal V21.1.";

    internal static object NativeCapability()
    {
        bool available = TiaPortalAssemblyResolver.SupportsNativeV211;
        return new { available, unavailableReason = available ? null : NativeRequirement };
    }

    internal Task<CommandResult> ReadAsync(string hmiName, string? typePath)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
            return _session.RunExclusiveAsync(() => Task.FromResult(Read(hmiName, typePath)));
#endif
        return Task.FromResult(CommandResult.CreateFailure(NativeRequirement, NativeCapability()));
    }

#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;
    private readonly V21UnifiedHmiAdapter _hmi;

    public HmiParameterSets(EngineeringSessionContext session, ILogger<HmiParameterSets> logger)
    {
        _session = session;
        _hmi = new V21UnifiedHmiAdapter(logger);
    }

    private CommandResult Read(string hmiName, string? typePath)
    {
        try
        {
            _session.ThrowIfProjectUnavailable();
            var project = _session.Project ?? throw new InvalidOperationException("No TIA project is currently open.");
            var target = UnifiedHmiEngineeringTarget.Resolve(project, hmiName);
            var (device, software) = (target.Device, target.Software);

            var types = Enumerate(software.HmiParameterSetTypes, software.HmiParameterSetTypeGroups, "");
            if (typePath == null)
            {
                var inventory = types.Select(item => new { item.Path, item.Type.Name, item.Type.ID, item.Type.TagType })
                    .OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase).ToArray();
                return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
                {
                    ProjectPath = project.Path.FullName,
                    HmiName = software.Name,
                    Device = device.Name,
                    HmiPath = target.Path,
                    DeviceTypeIdentifier = target.Item.TypeIdentifier,
                    Types = inventory
                }), $"Found {inventory.Length} Unified parameter set type(s).");
            }

            var normalized = typePath.Replace('\\', '/').Trim('/');
            var match = types.SingleOrDefault(item => string.Equals(item.Path, normalized, StringComparison.OrdinalIgnoreCase));
            if (match.Type == null)
                return CommandResult.CreateFailure($"Unified parameter set type '{typePath}' was not found on '{software.Name}'.");

            var snapshot = SnapshotAt(project.Path.FullName, software.Name, device.Name, target.Path, match.Path, match.Type);
            var hash = Hash(snapshot);
            return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
            {
                Snapshot = snapshot,
                BaseHash = hash,
                DeviceTypeIdentifier = target.Item.TypeIdentifier
            }),
                $"Read Unified parameter set type '{match.Path}'.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }

    private static IEnumerable<(string Path, HmiParameterSetType Type)> Enumerate(
        HmiParameterSetTypeComposition types, HmiParameterSetTypeGroupComposition groups, string prefix)
    {
        foreach (var type in types)
            yield return (prefix + type.Name, type);
        foreach (var group in groups)
            foreach (var item in Enumerate(group.HmiParameterSetTypes, group.Groups, prefix + group.Name + "/"))
                yield return item;
    }

    private static System.Text.Json.JsonElement SnapshotAt(string projectPath, string hmiName, string device, string hmiPath, string typePath,
        HmiParameterSetType type) => CommandArtifactSupport.SerializeJson(new
    {
        ProjectPath = projectPath,
        HmiName = hmiName,
        Device = device,
        HmiPath = hmiPath,
        TypePath = typePath,
        Type = Snapshot(type)
    });

    private static string Hash(System.Text.Json.JsonElement data) =>
        PlcWorkflowPrimitives.Hash(Encoding.UTF8.GetBytes(data.GetRawText()));

    internal static object Snapshot(HmiParameterSetType type) => new
    {
        type.Name,
        type.ID,
        DisplayName = Localized(type.DisplayName),
        type.Description,
        type.TagType,
        type.DefaultTag,
        type.EditTag,
        type.JobID,
        type.ParameterSetField,
        type.ParameterSetID,
        type.ParameterSetValue,
        type.StoragePath,
        type.AuditClass,
        Fields = type.Members.Select(Field).ToArray(),
        ParameterSets = type.ParameterSets.Select(set => new
        {
            set.Name,
            DisplayName = Localized(set.DisplayName),
            set.InstanceID,
            set.Version,
            Values = set.Parameters.Select(parameter => new { parameter.Name, parameter.ParameterSetElement, parameter.Value }).ToArray()
        }).ToArray()
    };

    private static object Field(HmiTypeMember member) => member switch
    {
        HmiElementaryParameterSetElement element => new
        {
            Kind = "elementary",
            element.Name,
            DataType = element.DataType.ToString(),
            element.DefaultTag,
            element.EditTag,
            element.InitialValue,
            element.MinValue,
            element.MaxValue,
            element.MinValueTag,
            element.MaxValueTag,
            element.Unit,
            element.DecimalPlaces,
            element.MandatoryEntry,
            element.ResourceList,
            element.Description
        },
        HmiArrayParameterSetElement array => new
        {
            Kind = "array",
            array.Name,
            DataType = array.DataType.ToString(),
            array.Length,
            array.DefaultTag,
            array.EditTag,
            Fields = array.Members.Select(Field).ToArray()
        },
        HmiStructureParameterSetElement structure => new
        {
            Kind = "structure",
            structure.Name,
            DataType = structure.DataType.ToString(),
            Fields = structure.Members.Select(Field).ToArray()
        },
        _ => new { Kind = member.GetType().Name, member.Name, DataType = member.DataType.ToString() }
    };

    private static object? Localized(MultilingualText? text) => text?.Items
        .Select(item => new { Language = item.Language.Culture.Name, item.Text })
        .OrderBy(item => item.Language, StringComparer.Ordinal).ToArray();
#endif
}
