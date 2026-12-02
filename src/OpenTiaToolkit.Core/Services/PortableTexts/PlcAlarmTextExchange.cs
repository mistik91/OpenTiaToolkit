using OpenTiaToolkit.Core.Commands;
using System.Threading.Tasks;
#if OPENTIA_NATIVE_V211
using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Alarm.TextLists;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed class PlcAlarmTextExchange
{
    private const string NativeRequirement = "Standalone PLC alarm text documents require the native V21.1 worker and TIA Portal V21.1.";

    internal static object NativeCapability()
    {
        bool available = TiaPortalAssemblyResolver.SupportsNativeV211;
        return new { available, unavailableReason = available ? null : NativeRequirement };
    }

    internal Task<CommandResult> ExecuteAsync(CommandArgs args, CommandExecutionContext execution, bool import)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
            return _session.RunExclusiveAsync(() => Task.FromResult(Run(args, execution, import)));
#endif
        return Task.FromResult(CommandResult.CreateFailure(NativeRequirement, NativeCapability()));
    }

#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;

    public PlcAlarmTextExchange(EngineeringSessionContext session) => _session = session;

    private CommandResult Run(CommandArgs args, CommandExecutionContext execution, bool import)
    {
        try
        {
            _session.ThrowIfProjectUnavailable();
            var portal = _session.Portal ?? throw new InvalidOperationException("Connect to the intended TIA Portal instance first.");
            var project = _session.Project ?? throw new InvalidOperationException("Open a TIA project first.");
            if (import && (project is not Project || _session.Session != null))
                throw new InvalidOperationException("Alarm text-list import requires a standalone TIA project.");

            using var access = portal.ExclusiveAccess("OpenTiaToolkit PLC alarm text document");
            var plcName = args.GetString("plc-name");
            var unitName = args.GetString("unit-name");
            var plc = VciService.RequireOne(VciService.ProjectSoftware(project).OfType<PlcSoftware>()
                .Where(candidate => candidate.Name == plcName), "PLC software", plcName);
            var unit = unitName.Length == 0 ? null : VciService.RequireOne(VciService.Units(plc)
                .Where(candidate => candidate.Name == unitName), "software unit", unitName);
            var group = unit == null ? plc.PlcAlarmTextlistGroup : unit.PlcAlarmTextlistGroup;
            return import ? Import(portal, access, project, group, plc.Name, unit?.Name, args, execution)
                : Export(project, group, plc.Name, unit?.Name, args, execution);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }

    private static CommandResult Export(ProjectBase project, PlcAlarmTextlistGroup group, string plcName, string? unitName,
        CommandArgs args, CommandExecutionContext execution)
    {
        string name = args.GetString("text-list-name");
        var list = VciService.RequireOne(group.PlcAlarmUserTextlists.Where(candidate => candidate.Name == name), "PLC user alarm text list", name);
        var destination = TextExchangeFiles.NewFile(args.GetString("output-path"), ".s7tl", args.RequireResolvedFileAccess);
        var requested = args.GetStringArray("cultures");
        if (requested.Length != requested.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            throw new ArgumentException("Supply each export culture once.");
        var languages = requested.Select(culture => project.LanguageSettings.ActiveLanguages
            .SingleOrDefault(language => language.Culture.Name == culture)
                ?? throw new ArgumentException($"Project culture '{culture}' is not active. Use its exact name from list-project-languages.")).ToArray();

        var stage = TextExchangeFiles.CreateStage(destination.Directory, args.RequireResolvedFileAccess);
        try
        {
            var document = ReadExport(list, stage, "export.s7tl", out var exported, languages);
            execution.CancellationToken.ThrowIfCancellationRequested();
            TextExchangeFiles.NewFile(destination.FullName, ".s7tl", args.RequireResolvedFileAccess);
            string sha256 = PlcWorkflowPrimitives.Hash(TextExchangeFiles.Read(exported));
            File.Move(exported.FullName, destination.FullName);
            return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
            {
                ProjectPath = project.Path.FullName,
                PlcName = plcName,
                UnitName = unitName,
                TextListName = document.Name,
                document.Id,
                document.Range,
                document.Cultures,
                EntryCount = document.Entries.Count,
                OutputPath = destination.FullName,
                Sha256 = sha256,
                Verified = true
            }), "Exported one verified PLC user alarm text document.");
        }
        finally { TextExchangeFiles.Cleanup(stage); }
    }

    private CommandResult Import(TiaPortal portal, ExclusiveAccess access, ProjectBase project, PlcAlarmTextlistGroup group,
        string plcName, string? unitName, CommandArgs args, CommandExecutionContext execution)
    {
        bool dryRun = args.GetBool("dry-run", true);
        string previewHash = args.GetString("preview-sha256");
        if (!dryRun && (!args.GetBool("confirm") || string.IsNullOrWhiteSpace(previewHash)))
            return CommandResult.CreateFailure("Apply requires confirm=true and preview-sha256 from a reviewed dry run.");

        string mode = args.GetString("mode", "create");
        if (mode is not ("create" or "update-translations"))
            throw new ArgumentException("Specify mode=create or mode=update-translations.");
        if (mode == "create" && args.Has("base-hash"))
            throw new ArgumentException("Use base-hash only with mode=update-translations.");
        var file = TextExchangeFiles.Input(args.GetString("input-path"), ".s7tl", args.RequireResolvedFileAccess);
        var bytes = TextExchangeFiles.Read(file);
        var input = PlcAlarmTextDocument.Parse(bytes);
        if (args.GetString("text-list-name") != input.Name)
            throw new ArgumentException($"Specify the exact text-list-name '{input.Name}' from the document.");

        var activeCultures = project.LanguageSettings.ActiveLanguages.Select(l => l.Culture.Name)
            .OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var missing = input.Cultures.Except(activeCultures, StringComparer.Ordinal).ToArray();
        if (missing.Length != 0)
            throw new InvalidOperationException($"Inactive project cultures in the alarm document: {string.Join(", ", missing)}.");

        var baseline = PlcAlarmTextListInventory.Read(group);
        var collisions = baseline.Where(item => item.Id == input.Id ||
            string.Equals(item.Name, input.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
        var stage = TextExchangeFiles.CreateStage();
        try
        {
            PlcAlarmTextDocument? before = null;
            IReadOnlyList<PlcAlarmTextChange> changes = Array.Empty<PlcAlarmTextChange>();
            if (mode == "create")
            {
                if (collisions.Length != 0)
                    return CommandResult.CreateFailure("The destination already contains the list name or ID.",
                        CommandArtifactSupport.SerializeJson(new { CanApply = false, Collisions = collisions }));
            }
            else
            {
                if (collisions.Length != 1 || collisions[0].System || collisions[0].Name != input.Name || collisions[0].Id != input.Id)
                    throw new InvalidOperationException("Update requires the exact existing user list name and ID without another collision.");
                before = ReadExport(Find(group, input.Name), stage, "baseline.s7tl", out _);
                string expectedBase = args.GetString("base-hash");
                if ((!dryRun || args.Has("base-hash")) && !PlcWorkflowPrimitives.FixedEquals(expectedBase, before.Fingerprint))
                    return CommandResult.CreateFailure("The base hash is stale or missing. Review the current destination again.");
                changes = before.ReviewTranslations(input);
            }

            var review = new
            {
                ProjectPath = project.Path.FullName,
                PlcName = plcName,
                UnitName = unitName,
                Mode = mode,
                TextListName = input.Name,
                input.Id,
                input.Range,
                input.Cultures,
                EntryCount = input.Entries.Count,
                InputSha256 = PlcWorkflowPrimitives.Hash(bytes),
                BaseHash = before?.Fingerprint,
                CanApply = true,
                Changes = changes
            };
            var sha = TextExchangeFiles.Hash(new
            {
                Review = review, Inventory = baseline, ActiveCultures = activeCultures,
                PortalId = portal.GetCurrentProcess().Id,
                ProjectHandle = RuntimeHelpers.GetHashCode(project),
                PortalHandle = RuntimeHelpers.GetHashCode(portal)
            });
            if (dryRun)
                return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new { DryRun = true, PreviewSha256 = sha, Review = review }),
                    "Reviewed the standalone alarm text-list import.");
            if (!PlcWorkflowPrimitives.FixedEquals(previewHash, sha))
                return CommandResult.CreateFailure("The alarm document preview is stale. Review a new dry run.");
            if (before != null && changes.Count == 0)
                return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new { Applied = false, Verified = true, Review = review }),
                    "The alarm text already matches the document.");

            var stagedFile = new FileInfo(Path.Combine(stage.FullName, "input.s7tl"));
            File.WriteAllBytes(stagedFile.FullName, bytes);
            var expected = before == null
                ? PlcAlarmTextListInventory.Sort(baseline.Append(new AlarmListIdentity(input.Name, input.Id, input.Range, false))) : baseline;
            try
            {
                using var transaction = access.Transaction(project, "Apply and verify PLC alarm text document");
                var options = before == null ? TextListDocumentImportOptions.ThrowOnConflict : TextListDocumentImportOptions.ReplaceByName;
                // V21.1 rejects the documented None culture option. All declared languages have already been checked.
                var result = group.PlcAlarmUserTextlists.ImportFromDocuments(stagedFile, options, TextListDocumentImportCultureOptions.SkipInactiveCultures);
                if (result.ImportedTextLists.Count != 1)
                    throw new InvalidOperationException("Siemens returned an unexpected set of imported alarm lists.");
                CheckObserved(group, input, expected, stage, "before-commit.s7tl");
                execution.CancellationToken.ThrowIfCancellationRequested();
                transaction.CommitOnDispose();
            }
            catch (Exception ex)
            {
                bool restored = false;
                try
                {
                    restored = PlcAlarmTextListInventory.Read(group).SequenceEqual(baseline) &&
                        (before == null || ReadExport(Find(group, input.Name), stage, "rollback.s7tl", out _).Fingerprint == before.Fingerprint);
                }
                catch { }
                var failure = _session.RecordReadFailure(ex);
                return CommandResult.CreateFailure($"Alarm text-list import failed. {EngineeringFailure.Describe(failure)}",
                    CommandArtifactSupport.SerializeJson(new { Applied = false, RollbackVerified = restored, Review = review }), failure);
            }

            try { CheckObserved(group, input, expected, stage, "after-commit.s7tl"); }
            catch (Exception ex)
            {
                var failure = _session.RecordReadFailure(ex);
                return CommandResult.CreateFailure("The import committed but fresh alarm text readback could not be verified.",
                    CommandArtifactSupport.SerializeJson(new { Applied = true, Verified = false, Review = review }), failure);
            }

            return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
            {
                Applied = true, Verified = true, BaseHash = input.Fingerprint, Review = review
            }), "Applied and verified the PLC alarm text document.");
        }
        finally { TextExchangeFiles.Cleanup(stage); }
    }

    private static void CheckObserved(PlcAlarmTextlistGroup group, PlcAlarmTextDocument input, AlarmListIdentity[] expected,
        DirectoryInfo stage, string fileName)
    {
        if (!PlcAlarmTextListInventory.Read(group).SequenceEqual(expected) ||
            ReadExport(Find(group, input.Name), stage, fileName, out _).Fingerprint != input.Fingerprint)
            throw new InvalidOperationException("Fresh Siemens readback differed from the reviewed alarm list or inventory.");
    }

    private static PlcAlarmUserTextlist Find(PlcAlarmTextlistGroup group, string name) =>
        VciService.RequireOne(group.PlcAlarmUserTextlists.Where(list => list.Name == name), "PLC user alarm text list", name);

    private static PlcAlarmTextDocument ReadExport(PlcAlarmUserTextlist list, DirectoryInfo directory, string fileName, out FileInfo file,
        Language[]? languages = null)
    {
        file = new FileInfo(Path.Combine(directory.FullName, fileName));
        var result = languages is { Length: > 0 } ? list.ExportAsDocument(file, languages) : list.ExportAsDocument(file);
        if (result.State != DocumentResultState.Success || !file.Exists)
            throw new InvalidOperationException($"Siemens alarm document export reported '{result.State}'.");
        var document = PlcAlarmTextDocument.Parse(TextExchangeFiles.Read(file));
        if (document.Name != list.Name || document.Id != list.ID || document.Range != list.ListRange.ToString())
            throw new InvalidOperationException("The exported alarm document did not match the selected list.");
        return document;
    }
#endif
}
