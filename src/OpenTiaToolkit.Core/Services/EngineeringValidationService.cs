using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using OpenTiaToolkit.Core.Commands;
#if OPENTIA_NATIVE_V211
using System.IO;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed class EngineeringValidationService
{
    private const string NativeRequirement = "This validation check requires the native V21.1 worker and TIA Portal V21.1.";

    internal static object NativeCapability()
    {
        bool available = TiaPortalAssemblyResolver.SupportsNativeV211;
        return new { available, unavailableReason = available ? null : NativeRequirement };
    }

    internal static string ProjectVerdict(string state, int issueCount, bool validationOnly) =>
        !validationOnly ? "incomplete" : state switch
        {
            "Success" when issueCount == 0 => "clean",
            "FailedWithAutoRepairable" or "FailedWithManualRepairable" when issueCount > 0 => "issues-found",
            _ => "incomplete"
        };

    internal static string TagVerdict(int selectedTags, int checkedTags, int warnings, int errors) =>
        checkedTags != selectedTags ? "incomplete" : errors != 0 ? "issues-found" : warnings != 0 ? "warnings"
            : selectedTags == 0 ? "empty" : "clean";

    internal Task<CommandResult> ValidateProjectAsync(string expectedPath)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
            return RunAsync(expectedPath, ValidateProject);
#endif
        return Task.FromResult(CommandResult.CreateFailure(NativeRequirement, NativeCapability()));
    }

    internal Task<CommandResult> ValidateTagsAsync(CommandArgs args)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
            return RunAsync(args.GetString("expected-project-path"), project => ValidateTags(project, args));
#endif
        return Task.FromResult(CommandResult.CreateFailure(NativeRequirement, NativeCapability()));
    }

#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;

    public EngineeringValidationService(EngineeringSessionContext session) => _session = session;

    private Task<CommandResult> RunAsync(string expectedPath, Func<ProjectBase, CommandResult> check) =>
        _session.RunExclusiveAsync(() =>
        {
            try
            {
                _session.ThrowIfProjectUnavailable();
                var project = _session.Project ?? throw new InvalidOperationException("No project is currently open.");
                if (!string.IsNullOrWhiteSpace(expectedPath) &&
                    !string.Equals(Path.GetFullPath(expectedPath), project.Path.FullName, StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult(CommandResult.CreateFailure("The selected project does not match expected-project-path.",
                        new { projectPath = project.Path.FullName }));
                return Task.FromResult(check(project));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var failure = _session.RecordReadFailure(ex);
                return Task.FromResult(CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure));
            }
        });

    private CommandResult ValidateProject(ProjectBase project)
    {
        if (_session.Session != null || project is not Project)
            return CommandResult.CreateFailure("Project integrity validation is available for standalone projects. Siemens does not support this call in Multiuser Local Sessions.",
                new { available = false, projectPath = project.Path.FullName });
        var service = project.GetService<ValidateAndRepairService>();
        if (service == null)
            return CommandResult.CreateFailure("Siemens project integrity service is unavailable for the selected project.",
                new { available = false, projectPath = project.Path.FullName });

        var identity = Identity(project);
        bool modifiedBefore = project.IsModified;
        var result = service.ValidateAndRepair(ValidateAndRepairMode.Validate, ProjectSaveMode.None);
        bool modifiedAfter = project.IsModified;
        bool validationOnly = result.RepairState == RepairResultState.NotPerformed && result.RepairedIssueCount == 0 &&
            modifiedAfter == modifiedBefore && SameName(project.Path.FullName, identity.Path);
        var verdict = ProjectVerdict(result.ValidationState.ToString(), result.ValidationIssueCount, validationOnly);

        var data = CommandArtifactSupport.SerializeJson(new
        {
            project = identity,
            verdict,
            validationState = result.ValidationState.ToString(),
            validationIssueCount = result.ValidationIssueCount,
            repairState = result.RepairState.ToString(),
            repairedIssueCount = result.RepairedIssueCount,
            modifiedBefore,
            modifiedAfter
        });
        return verdict == "incomplete"
            ? CommandResult.CreateFailure("Project validation returned an unexpected result or changed the observed project state.", data)
            : CommandResult.CreateSuccess(data, $"Project validation reported {result.ValidationState} ({result.ValidationIssueCount} issue(s)).");
    }

    private CommandResult ValidateTags(ProjectBase project, CommandArgs args)
    {
        var selector = args.GetString("plc-name");
        if (string.IsNullOrWhiteSpace(selector))
            return CommandResult.CreateFailure("The plc-name selector is required.");
        var path = args.GetString("output-path");
        var output = path.Length == 0 ? null : Path.GetFullPath(path);
        if (output != null)
        {
            if (!string.Equals(Path.GetExtension(output), ".json", StringComparison.OrdinalIgnoreCase))
                return CommandResult.CreateFailure("The output-path must be a JSON report file.");
            args.RequireResolvedFileAccess?.Invoke(output, true);
        }
        var plcs = ProjectDeviceEnumerator.EnumerateDevices(project)
            .SelectMany(device => PlcTargets(device.DeviceItems, device.Name)).ToArray();
        var matches = plcs.Where(plc => SameName(plc.Path, selector)).ToArray();
        if (matches.Length == 0)
            matches = plcs.Where(plc => SameName(plc.Name, selector)).ToArray();
        if (matches.Length != 1)
            return CommandResult.CreateFailure(matches.Length == 0 ? $"PLC '{selector}' was not found."
                : $"PLC '{selector}' is ambiguous. Use its full path from list-plcs.",
                new { candidates = matches.Select(plc => plc.Path).ToArray() });
        var target = matches.Single();
        var tableSelector = args.GetString("table-path").Replace('\\', '/');
        var tagSelector = args.GetString("tag-name");
        var tables = TagTables(target.Software.TagTableGroup, "").Where(table =>
            tableSelector.Length == 0 || SameName(table.Path, tableSelector)).ToArray();
        if (tableSelector.Length != 0 && tables.Length != 1)
            return CommandResult.CreateFailure($"The exact tag table '{tableSelector}' was not found or is ambiguous.");

        var tags = tables.SelectMany(table => table.Table.Tags.Select(tag => (table.Path, Tag: tag, Name: tag.Name)))
            .Where(item => tagSelector.Length == 0 || SameName(item.Name, tagSelector))
            .OrderBy(item => item.Path, StringComparer.Ordinal).ThenBy(item => item.Name, StringComparer.Ordinal).ToArray();
        if (tagSelector.Length != 0 && tags.Length != 1)
            return CommandResult.CreateFailure(tags.Length == 0 ? $"Tag '{tagSelector}' was not found."
                : $"Tag '{tagSelector}' is ambiguous. Provide its table-path.",
                new { candidates = tags.Select(item => item.Path).ToArray() });

        var identity = Identity(project);
        var rows = new List<TagValidationRow>();
        Exception? scanFailure = null;
        foreach (var item in tags)
        {
            try
            {
                var dataTypeName = item.Tag.DataTypeName;
                var logicalAddress = item.Tag.LogicalAddress;
                var dataType = Check(item.Tag.IsDataTypeValid);
                var address = Check(item.Tag.IsLogicalAddressValid);
                rows.Add(new TagValidationRow(item.Path, item.Name, dataTypeName, logicalAddress, dataType, address));
                if (!dataType.Complete || !address.Complete) break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                scanFailure = _session.RecordReadFailure(ex);
                break;
            }
        }

        var checks = rows.SelectMany(row => new[] { row.DataTypeCheck, row.LogicalAddressCheck }).ToArray();
        var warnings = checks.Count(check => check.State == "Warning");
        var errors = checks.Count(check => check.State == "Error");
        var incomplete = checks.Count(check => !check.Complete);
        var checkedTags = rows.Count(row => row.DataTypeCheck.Complete && row.LogicalAddressCheck.Complete);
        var verdict = TagVerdict(tags.Length, checkedTags, warnings, errors);
        var summary = new
        {
            project = identity,
            plcName = target.Name,
            plcPath = target.Path,
            tablePath = tableSelector,
            tagName = tagSelector,
            verdict,
            selectedTableCount = tables.Length,
            selectedTagCount = tags.Length,
            checkedTagCount = checkedTags,
            warningCount = warnings,
            errorCount = errors,
            incompleteCheckCount = incomplete,
            coverage = "Global PLC tag tables and their declared tags.",
            scanFailure = scanFailure == null ? null : EngineeringFailure.Describe(scanFailure)
        };
        var findings = rows.Where(row => tagSelector.Length != 0 || row.DataTypeCheck.State != "Success" ||
            row.LogicalAddressCheck.State != "Success").ToArray();
        var message = $"PLC tag validation reported {verdict} ({warnings} warning(s), {errors} error(s)).";
        var data = CreateTagReport(summary, findings, message, output, args.RequireResolvedFileAccess);
        return verdict == "incomplete"
            ? CommandResult.CreateFailure(message, data, scanFailure)
            : CommandResult.CreateSuccess(data, message);
    }

    private static TagValidationCheck Check(Func<PlcTagValidationInfo> validate)
    {
        try
        {
            var result = validate();
            return new TagValidationCheck(result.State.ToString(), result.Message,
                result.State is PlcTagValidationState.Success or PlcTagValidationState.Warning or PlcTagValidationState.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !EngineeringFailure.IsSessionLoss(ex))
        {
            return new TagValidationCheck("Unavailable", EngineeringFailure.Describe(ex), false);
        }
    }

    private static ProjectValidationIdentity Identity(ProjectBase project) => new(project.Name, project.Path.FullName,
        TiaPortalAssemblyResolver.GetPortalRelease()?.ToString(2), typeof(TiaPortal).Assembly.GetName().Version.ToString());

    private static bool SameName(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(string Name, string Path, PlcSoftware Software)> PlcTargets(DeviceItemComposition items, string prefix)
    {
        foreach (var item in items)
        {
            var path = prefix + "/" + item.Name;
            if (item.GetService<SoftwareContainer>()?.Software is PlcSoftware software)
                yield return (item.Name, path, software);
            foreach (var child in PlcTargets(item.DeviceItems, path))
                yield return child;
        }
    }

    private static IEnumerable<(string Path, PlcTagTable Table)> TagTables(PlcTagTableGroup group, string prefix)
    {
        foreach (var table in group.TagTables)
            yield return (prefix + table.Name, table);
        foreach (var child in group.Groups)
            foreach (var table in TagTables(child, prefix + child.Name + "/"))
                yield return table;
    }

#endif

    internal static JsonElement CreateTagReport(object summary, IReadOnlyList<TagValidationRow> findings,
        string message, string? output, Action<string, bool>? requireFileAccess)
    {
        var report = CommandArtifactSupport.SerializeJson(new { summary, findings });
        if (output == null && !CommandArtifactSupport.ExceedsInlineThreshold(report, message))
            return report;

        if (output != null)
            requireFileAccess?.Invoke(output, true);
        var reportPath = output ?? CommandArtifactSupport.CreateDefaultArtifactPath("validate-plc-tags", ".json");
        var artifact = CommandArtifactSupport.CreateJsonArtifact(report, reportPath, "plc-tag-validation", findings.Count, output != null);
        return CommandArtifactSupport.SerializeJson(new { summary, artifact });
    }

    internal sealed class ProjectValidationIdentity(string name, string path, string? portalRelease, string apiVersion)
    {
        public string Name { get; } = name;
        public string Path { get; } = path;
        public string? PortalRelease { get; } = portalRelease;
        public string ApiVersion { get; } = apiVersion;
    }

    internal sealed class TagValidationRow(string tablePath, string tagName, string dataType, string logicalAddress,
        TagValidationCheck dataTypeCheck, TagValidationCheck logicalAddressCheck)
    {
        public string TablePath { get; } = tablePath;
        public string TagName { get; } = tagName;
        public string DataType { get; } = dataType;
        public string LogicalAddress { get; } = logicalAddress;
        public TagValidationCheck DataTypeCheck { get; } = dataTypeCheck;
        public TagValidationCheck LogicalAddressCheck { get; } = logicalAddressCheck;
    }

    internal sealed class TagValidationCheck(string state, string? message, bool complete)
    {
        public string State { get; } = state;
        public string? Message { get; } = message;
        public bool Complete { get; } = complete;
    }
}
