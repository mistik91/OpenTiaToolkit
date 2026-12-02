using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using OpenTiaToolkit.Core.Commands;
#if OPENTIA_NATIVE_V211
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.ParameterSetTypes;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed partial class HmiParameterSets
{
    internal Task<CommandResult> PatchAsync(CommandArgs args, CommandExecutionContext execution)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
            return _session.RunExclusiveAsync(() => Task.FromResult(Patch(args, execution)));
#endif
        return Task.FromResult(CommandResult.CreateFailure(NativeRequirement, NativeCapability()));
    }

#if OPENTIA_NATIVE_V211
    private const string SimpleTagMode = "Simple Tag Mode";

    private CommandResult Patch(CommandArgs args, CommandExecutionContext execution)
    {
        try
        {
            bool dryRun = args.GetBool("dry-run", true);
            if (!dryRun && (!args.GetBool("confirm") || string.IsNullOrWhiteSpace(args.GetString("preview-sha256"))))
                return CommandResult.CreateFailure("Apply requires confirm=true and preview-sha256 from a reviewed dry run.");
            var patch = HmiParameterSetPatch.Parse(args.GetObject("patch"));
            string requestedHmi = args.GetString("hmi-name");
            string requestedPath = args.GetString("type-path").Replace('\\', '/').Trim('/');
            var path = requestedPath.Split('/');
            if (path.Any(segment => string.IsNullOrWhiteSpace(segment) || segment.Trim() != segment))
                return CommandResult.CreateFailure("Use the exact parameter set type path and an existing destination group.");

            _session.ThrowIfProjectUnavailable();
            var portal = _session.Portal ?? throw new InvalidOperationException("No TIA Portal is currently connected.");
            var project = _session.Project ?? throw new InvalidOperationException("No TIA project is currently open.");
            using var access = portal.ExclusiveAccess("OpenTiaToolkit Unified parameter set patch");
            var selected = UnifiedHmiEngineeringTarget.Resolve(project, requestedHmi);
            var (device, software) = (selected.Device, selected.Software);

            var composition = ResolveTypeComposition(software, path);
            string name = path[path.Length - 1];
            var current = composition.Find(name);
            HmiParameterSetType? ReadTarget()
            {
                var fresh = ResolveTypeComposition(software, path);
                return fresh.Find(name) ?? fresh.SingleOrDefault(candidate => candidate.Name == name);
            }
            if (patch.CreateType == (current != null) || (current != null && !string.Equals(current.Name, name, StringComparison.Ordinal)))
                return CommandResult.CreateFailure(patch.CreateType ? "The selected parameter set type already exists." : "The exact parameter set type was not found.");

            string? CaptureHash(HmiParameterSetType? type) => type == null ? null :
                Hash(SnapshotAt(project.Path.FullName, software.Name, device.Name, selected.Path, requestedPath, type));

            string? before = CaptureHash(current);
            if (before != null && !PlcWorkflowPrimitives.FixedEquals(args.GetString("base-hash"), before))
                return CommandResult.CreateFailure("The base hash is missing or stale. Read the selected parameter set type again.");

            var tagType = current?.TagType ?? patch.TagType ?? SimpleTagMode;
            bool simple = string.Equals(tagType, SimpleTagMode, StringComparison.OrdinalIgnoreCase);
            if (simple && (patch.DefaultTag != null || patch.EditTag != null))
                return CommandResult.CreateFailure("Bind the individual fields with defaultTag or editTag in simple tag mode.");
            if (patch.CreateType && !simple && (patch.Fields.Count != 0 || patch.Presets.Count != 0))
                return CommandResult.CreateFailure("Create the UDT-backed type first, then inspect Siemens' generated fields for a follow-up patch.");
            if (patch.CreateType && simple && patch.Fields.Count == 0)
                return CommandResult.CreateFailure("A new simple-tag type needs at least one field with a default tag.");

            var fields = current == null ? new Dictionary<string, HmiElementaryParameterSetElement>(StringComparer.Ordinal)
                : current.Members.OfType<HmiElementaryParameterSetElement>().ToDictionary(field => field.Name, StringComparer.Ordinal);
            if (current != null && (patch.DefaultTag != null || patch.EditTag != null) &&
                current.Members.Any(member => !(member is HmiElementaryParameterSetElement)))
                return CommandResult.CreateFailure("Type-level tag assignments on parameter set types with arrays or nested structures are read-only.");
            var tagEvidence = new List<object>();
            if (patch.DefaultTag != null) tagEvidence.Add(ResolveTag(software, patch.DefaultTag).Evidence);
            if (patch.EditTag != null) tagEvidence.Add(ResolveTag(software, patch.EditTag).Evidence);
            var valueRules = new Dictionary<string, (string DataType, string? Min, string? Max)>(StringComparer.Ordinal);
            var editedFields = patch.Fields.ToDictionary(field => field.Name, StringComparer.Ordinal);
            foreach (var fieldName in fields.Keys.Concat(editedFields.Keys).Distinct(StringComparer.Ordinal))
            {
                fields.TryGetValue(fieldName, out var existing);
                editedFields.TryGetValue(fieldName, out var edit);
                if (existing == null && (!patch.CreateType || fieldName.IndexOfAny(new[] { '.', '/', '\\' }) >= 0))
                    return CommandResult.CreateFailure($"The exact top-level elementary field '{fieldName}' was not found. Array and nested fields are read-only.");

                string dataType = existing?.DataType.ToString() ?? "";
                if (edit?.DefaultTag != null || edit?.EditTag != null || existing == null)
                {
                    if (edit?.DefaultTag != null || existing == null)
                    {
                        var binding = ResolveTag(software, edit?.DefaultTag);
                        if (binding.IsStructured)
                            return CommandResult.CreateFailure($"Field '{fieldName}' requires a scalar tag. Array and nested fields are read-only.");
                        tagEvidence.Add(binding.Evidence);
                        if (existing != null && !string.Equals(dataType, binding.DataType, StringComparison.OrdinalIgnoreCase))
                            return CommandResult.CreateFailure($"Default tag for '{fieldName}' would change the field data type.");
                        dataType = binding.DataType;
                    }
                    if (edit?.EditTag != null)
                    {
                        var binding = ResolveTag(software, edit.EditTag);
                        if (binding.IsStructured)
                            return CommandResult.CreateFailure($"Field '{fieldName}' requires a scalar edit tag. Array and nested fields are read-only.");
                        tagEvidence.Add(binding.Evidence);
                        if (!string.Equals(dataType, binding.DataType, StringComparison.OrdinalIgnoreCase))
                            return CommandResult.CreateFailure($"Edit tag for '{fieldName}' does not match the field data type.");
                    }
                }
                var min = edit?.MinValue ?? existing?.MinValue;
                var max = edit?.MaxValue ?? existing?.MaxValue;
                ValidateLimits(min, max, fieldName);
                if (edit?.MinValue != null) ValidateValue(edit.MinValue, dataType, null, null, fieldName);
                if (edit?.MaxValue != null) ValidateValue(edit.MaxValue, dataType, null, null, fieldName);
                if (edit?.InitialValue != null) ValidateValue(edit.InitialValue, dataType, min, max, fieldName);
                valueRules.Add(fieldName, (dataType, min, max));
            }

            foreach (var preset in patch.Presets)
            {
                var existing = current?.ParameterSets.Find(preset.Name);
                if (preset.Create == (existing != null) || (existing != null && existing.Name != preset.Name))
                    return CommandResult.CreateFailure($"Preset '{preset.Name}' does not match its requested create/update mode.");
                foreach (var entry in preset.Values)
                {
                    if (!valueRules.TryGetValue(entry.Key, out var rule) ||
                        (existing != null && existing.Parameters.Find(entry.Key)?.Name != entry.Key))
                        return CommandResult.CreateFailure($"Field '{entry.Key}' is not an exact top-level elementary parameter of preset '{preset.Name}'. Array and nested fields are read-only.");
                    ValidateValue(entry.Value, rule.DataType, rule.Min, rule.Max, entry.Key);
                }
            }

            var review = new
            {
                ProjectPath = project.Path.FullName,
                HmiName = software.Name,
                Device = device.Name,
                HmiPath = selected.Path,
                DeviceTypeIdentifier = selected.Item.TypeIdentifier,
                TypePath = requestedPath,
                BaseHash = before,
                TagType = tagType,
                Changes = patch,
                TagBindings = tagEvidence
            };
            string previewSha256 = Hash(CommandArtifactSupport.SerializeJson(new { review, ProjectHandle = RuntimeHelpers.GetHashCode(project) }));
            if (dryRun)
                return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new { DryRun = true, previewSha256, review }),
                    "Reviewed the parameter set patch. Siemens validates the configuration on apply.");
            if (!PlcWorkflowPrimitives.FixedEquals(args.GetString("preview-sha256"), previewSha256))
                return CommandResult.CreateFailure("The parameter set patch preview is stale. Review a new dry run.");

            var existingPresets = current?.ParameterSets.ToDictionary(set => set.Name, PresetState, StringComparer.Ordinal);
            string? observedHash;
            try
            {
                using (var transaction = access.Transaction(project, "Apply and verify Unified parameter set patch"))
                {
                    var target = current ?? composition.Create(name);
                    if (current == null) target.TagType = tagType;
                    if (patch.DefaultTag != null) target.DefaultTag = patch.DefaultTag;
                    if (patch.EditTag != null) target.EditTag = patch.EditTag;
                    foreach (var field in patch.Fields)
                    {
                        var member = current != null ? fields[field.Name] : CreateElementaryField(target, field.Name);
                        ApplyField(member, field, current != null);
                    }
                    foreach (var preset in patch.Presets)
                    {
                        var set = preset.Create ? target.ParameterSets.Create(preset.Name) : target.ParameterSets.Find(preset.Name);
                        if (set?.Name != preset.Name) throw new InvalidOperationException($"Preset '{preset.Name}' could not be resolved after applying the patch.");
                        foreach (var entry in preset.Values)
                        {
                            var parameter = set.Parameters.Find(entry.Key);
                            if (parameter?.Name != entry.Key)
                                throw new InvalidOperationException($"Siemens did not create parameter '{entry.Key}' in preset '{preset.Name}'.");
                            parameter.Value = entry.Value;
                        }
                    }
                    var observed = ReadTarget() ?? target;
                    if (observed?.Name != name)
                        throw new InvalidOperationException($"The parameter set type '{requestedPath}' was missing from the destination on readback.");
                    if (!string.Equals(observed.TagType, tagType, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"The parameter set type '{requestedPath}' reported tag type '{observed.TagType}' after requesting '{tagType}'.");
                    if ((patch.DefaultTag != null && observed.DefaultTag != patch.DefaultTag) ||
                        (patch.EditTag != null && observed.EditTag != patch.EditTag))
                        throw new InvalidOperationException("The readback type-level tag bindings differ from the request.");
                    foreach (var field in patch.Fields)
                    {
                        if (!(observed.Members.Find(field.Name) is HmiElementaryParameterSetElement member) || member.Name != field.Name)
                            throw new InvalidOperationException($"Field '{field.Name}' was missing from the parameter set type on readback.");
                        VerifyField(member, field);
                    }
                    VerifyPresets(observed, existingPresets, patch.Presets, valueRules);
                    observedHash = CaptureHash(observed);
                    execution.CancellationToken.ThrowIfCancellationRequested();
                    transaction.CommitOnDispose();
                }
            }
            catch (Exception ex)
            {
                bool restored = false;
                try { restored = CaptureHash(ReadTarget()) == before; }
                catch { /* A disconnected or unreadable project cannot establish rollback. */ }
                var failure = _session.RecordReadFailure(ex);
                return CommandResult.CreateFailure(
                    $"Parameter set patch failed. {EngineeringFailure.Describe(failure)}",
                    CommandArtifactSupport.SerializeJson(new { Applied = false, RollbackVerified = restored, review }), failure);
            }

            string? committedHash;
            try
            {
                committedHash = CaptureHash(ReadTarget());
            }
            catch (Exception ex)
            {
                var failure = _session.RecordReadFailure(ex);
                return CommandResult.CreateFailure("The parameter set patch committed but fresh readback failed. Inspect the target before retrying.",
                    CommandArtifactSupport.SerializeJson(new { Applied = true, Verified = false, review }), failure);
            }
            if (committedHash != observedHash)
                return CommandResult.CreateFailure("The parameter set patch committed but fresh readback differed. Inspect the target before retrying.",
                    CommandArtifactSupport.SerializeJson(new { Applied = true, Verified = false, BaseHash = committedHash, review }));
            return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
            {
                Applied = true,
                Verified = true,
                BaseHash = committedHash,
                review
            }), $"Applied and verified the parameter set patch for '{requestedPath}'.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }

    private static HmiParameterSetTypeComposition ResolveTypeComposition(HmiSoftware software, string[] path)
    {
        var groups = software.HmiParameterSetTypeGroups;
        var types = software.HmiParameterSetTypes;
        foreach (var segment in path.Take(path.Length - 1))
        {
            var group = groups.Find(segment);
            if (group?.Name != segment) throw new ArgumentException($"Parameter set type group '{segment}' was not found.");
            groups = group.Groups;
            types = group.HmiParameterSetTypes;
        }
        return types;
    }

    private (string DataType, bool IsStructured, object Evidence) ResolveTag(HmiSoftware software, string? path)
    {
        if (path == null || string.IsNullOrWhiteSpace(path) || !_hmi.TryGetTag(software, path, out var tag, out var normalized) || tag == null)
            throw new ArgumentException($"HMI tag '{path}' was not found on '{software.Name}'.");
        string dataType = tag.HmiDataType?.ToString() ?? tag.DataType?.ToString() ?? "";
        return (dataType, tag.Members.Count > 0 || dataType.StartsWith("Array [", StringComparison.OrdinalIgnoreCase) ||
            dataType.StartsWith("Array[", StringComparison.OrdinalIgnoreCase) || dataType.StartsWith("BlockArray of ", StringComparison.OrdinalIgnoreCase),
            new { Path = normalized, tag.Name, tag.Connection, tag.Address, DataType = dataType });
    }

    private static void ApplyField(HmiElementaryParameterSetElement member, HmiParameterSetFieldEdit edit, bool existing)
    {
        if (!existing && member.Name != edit.Name)
            throw new InvalidOperationException($"Siemens changed the field name '{edit.Name}'.");
        if (edit.DefaultTag != null) member.DefaultTag = edit.DefaultTag;
        if (edit.EditTag != null) member.EditTag = edit.EditTag;
        if (edit.MinValue != null) member.MinValue = edit.MinValue;
        if (edit.MaxValue != null) member.MaxValue = edit.MaxValue;
        if (edit.InitialValue != null) member.InitialValue = edit.InitialValue;
        if (edit.Unit != null) member.Unit = edit.Unit;
    }

    private static void VerifyField(HmiElementaryParameterSetElement member, HmiParameterSetFieldEdit edit)
    {
        string dataType = member.DataType.ToString();
        if ((edit.DefaultTag != null && member.DefaultTag != edit.DefaultTag) || (edit.EditTag != null && member.EditTag != edit.EditTag) ||
            (edit.MinValue != null && !ValueMatches(member.MinValue, edit.MinValue, dataType)) ||
            (edit.MaxValue != null && !ValueMatches(member.MaxValue, edit.MaxValue, dataType)) ||
            (edit.InitialValue != null && !ValueMatches(member.InitialValue, edit.InitialValue, dataType)) ||
            (edit.Unit != null && member.Unit != edit.Unit))
            throw new InvalidOperationException($"Field '{edit.Name}' did not match the reviewed patch on readback.");
    }

    private static HmiElementaryParameterSetElement CreateElementaryField(HmiParameterSetType target, string name)
    {
        target.Members.Create(name);
        return target.Members.Find(name) as HmiElementaryParameterSetElement
            ?? throw new InvalidOperationException($"Siemens did not expose a created elementary field named '{name}'.");
    }

    private static HmiPresetState PresetState(HmiParameterSet set) => new(set.InstanceID,
        set.Parameters.ToDictionary(parameter => parameter.Name, parameter => (parameter.ParameterSetElement, parameter.Value), StringComparer.Ordinal));

    private static void VerifyPresets(HmiParameterSetType observed, Dictionary<string, HmiPresetState>? baseline,
        IReadOnlyList<HmiParameterSetPresetEdit> edits,
        IReadOnlyDictionary<string, (string DataType, string? Min, string? Max)> valueRules)
    {
        int expectedCount = (baseline?.Count ?? 0) + edits.Count(edit => edit.Create);
        if (observed.ParameterSets.Count != expectedCount)
            throw new InvalidOperationException("Siemens returned an unexpected preset inventory.");
        foreach (var edit in edits.Where(edit => edit.Create))
        {
            var set = observed.ParameterSets.Find(edit.Name);
            if (set?.Name != edit.Name)
                throw new InvalidOperationException($"Preset '{edit.Name}' was missing on readback.");
            foreach (var entry in edit.Values)
            {
                var parameter = set.Parameters.Find(entry.Key);
                if (parameter?.Name != entry.Key || !ValueMatches(parameter.Value, entry.Value, valueRules[entry.Key].DataType))
                    throw new InvalidOperationException($"Preset '{edit.Name}' value for '{entry.Key}' did not match readback.");
            }
        }
        var editsByName = edits.ToDictionary(edit => edit.Name, StringComparer.Ordinal);
        if (baseline == null) return;
        foreach (var before in baseline)
        {
            var set = observed.ParameterSets.Find(before.Key);
            if (set?.Name != before.Key || set.InstanceID != before.Value.Id || set.Parameters.Count != before.Value.Values.Count)
                throw new InvalidOperationException($"Existing preset '{before.Key}' changed identity or structure.");
            editsByName.TryGetValue(before.Key, out var edit);
            foreach (var entry in before.Value.Values)
            {
                var parameter = set.Parameters.Find(entry.Key);
                bool valueMatches = edit != null && edit.Values.TryGetValue(entry.Key, out var value)
                    ? ValueMatches(parameter?.Value, value, valueRules[entry.Key].DataType) : parameter?.Value == entry.Value.Value;
                if (parameter?.Name != entry.Key || parameter.ParameterSetElement != entry.Value.Element || !valueMatches)
                    throw new InvalidOperationException($"Existing preset '{before.Key}' changed an unreviewed parameter or lost its binding.");
            }
        }
    }

    private static void ValidateLimits(string? min, string? max, string field)
    {
        if (TryNumber(min, out var lower) && TryNumber(max, out var upper) && lower > upper)
            throw new ArgumentException($"Minimum exceeds maximum for '{field}'.");
    }

    private static void ValidateValue(string value, string dataType, string? min, string? max, string field)
    {
        switch (dataType.ToUpperInvariant())
        {
            case "BOOL":
                if (!TryBoolean(value, out _))
                    throw new ArgumentException($"'{field}' requires a Bool value.");
                break;
            case "SINT": RequireInteger(value, sbyte.MinValue, sbyte.MaxValue, field); break;
            case "USINT":
            case "BYTE": RequireInteger(value, byte.MinValue, byte.MaxValue, field); break;
            case "INT": RequireInteger(value, short.MinValue, short.MaxValue, field); break;
            case "UINT":
            case "WORD": RequireInteger(value, ushort.MinValue, ushort.MaxValue, field); break;
            case "DINT": RequireInteger(value, int.MinValue, int.MaxValue, field); break;
            case "UDINT":
            case "DWORD": RequireInteger(value, uint.MinValue, uint.MaxValue, field); break;
            case "LINT": RequireInteger(value, long.MinValue, long.MaxValue, field); break;
            case "ULINT":
            case "LWORD": RequireInteger(value, ulong.MinValue, ulong.MaxValue, field); break;
            case "REAL":
            case "LREAL":
                if (!TryFloatingPoint(value, out double result) ||
                    (dataType.Equals("Real", StringComparison.OrdinalIgnoreCase) && Math.Abs(result) > float.MaxValue))
                    throw new ArgumentException($"'{field}' requires a finite {dataType} value.");
                break;
        }
        if (TryNumber(value, out var number) &&
            ((TryNumber(min, out var lower) && number < lower) || (TryNumber(max, out var upper) && number > upper)))
            throw new ArgumentException($"Value for '{field}' is outside its configured limits.");
    }

    private static void RequireInteger(string value, decimal min, decimal max, string field)
    {
        if (!decimal.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < min || number > max)
            throw new ArgumentException($"Value for '{field}' is outside its integer data type.");
    }

    private static bool TryNumber(string? value, out decimal number) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number);

    private sealed class HmiPresetState(uint id, Dictionary<string, (uint Element, string Value)> values)
    {
        public uint Id { get; } = id;
        public Dictionary<string, (uint Element, string Value)> Values { get; } = values;
    }
#endif

    internal static bool ValueMatches(string? observed, string requested, string dataType)
    {
        if (observed == requested) return true;
        switch (dataType.ToUpperInvariant())
        {
            case "BOOL":
                return TryBoolean(observed, out var actualBool) && TryBoolean(requested, out var expectedBool) && actualBool == expectedBool;
            case "REAL":
            case "LREAL":
                return TryFloatingPoint(observed, out var actualReal) && TryFloatingPoint(requested, out var expectedReal) && actualReal == expectedReal;
            case "SINT":
            case "USINT":
            case "BYTE":
            case "INT":
            case "UINT":
            case "WORD":
            case "DINT":
            case "UDINT":
            case "DWORD":
            case "LINT":
            case "ULINT":
            case "LWORD":
                return decimal.TryParse(observed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var actualInt) &&
                    decimal.TryParse(requested, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expectedInt) && actualInt == expectedInt;
            default:
                return false;
        }
    }

    private static bool TryBoolean(string? value, out bool result) =>
        bool.TryParse(value == "1" ? "true" : value == "0" ? "false" : value, out result);

    private static bool TryFloatingPoint(string? value, out double result) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) &&
        !double.IsNaN(result) && !double.IsInfinity(result) &&
        (result != 0 || !value!.TakeWhile(ch => ch != 'e' && ch != 'E').Any(ch => ch >= '1' && ch <= '9'));
}
