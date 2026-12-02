using OpenTiaToolkit.Core.Commands;
using System.Threading.Tasks;
#if OPENTIA_NATIVE_V211
using Siemens.Engineering;
using Siemens.Engineering.Library;
using Siemens.Engineering.Library.MasterCopies;
using Siemens.Engineering.Library.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed class LibraryTextExchange
{
    private const string NativeRequirement = "Library text exchange requires the native V21.1 worker and TIA Portal V21.1.";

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
    private const string WorkbookName = "LibraryTexts.xlsx";
    private const string ManifestName = "manifest.json";
    private static readonly JsonSerializerOptions ManifestOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };
    private readonly EngineeringSessionContext _session;

    public LibraryTextExchange(EngineeringSessionContext session) => _session = session;

    private CommandResult Run(CommandArgs args, CommandExecutionContext execution, bool import)
    {
        try
        {
            var portal = _session.Portal ?? throw new InvalidOperationException("Connect to the intended TIA Portal instance first.");
            using var access = portal.ExclusiveAccess("OpenTiaToolkit library translation workbook");
            var target = SelectTarget(portal, args, import);
            return import ? Import(portal, access, target, args, execution) : Export(target, args, execution);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }

    private static CommandResult Export(LibraryTarget target, CommandArgs args, CommandExecutionContext execution)
    {
        var destination = TextExchangeFiles.NewDirectory(args.GetString("output-path"), args.RequireResolvedFileAccess);
        string source = args.GetString("source-culture");
        var cultures = args.GetStringArray("target-cultures");
        var stage = TextExchangeFiles.CreateStage(destination.Parent, args.RequireResolvedFileAccess);
        try
        {
            var workbookFile = new FileInfo(Path.Combine(stage.FullName, WorkbookName));
            var workbook = ExportWorkbook(target, workbookFile, source, cultures, out var bytes);
            if (workbook.UserRowCount == 0)
                throw new InvalidOperationException("The selected library object exported no user text rows.");
            var manifest = new LibraryTextManifest
            {
                SchemaVersion = 1,
                Target = target.Identity,
                SourceCulture = source,
                TargetCultures = cultures,
                WorkbookSha256 = PlcWorkflowPrimitives.Hash(bytes),
                WorkbookFingerprint = workbook.Fingerprint
            };
            string manifestPath = Path.Combine(stage.FullName, ManifestName);
            File.WriteAllBytes(manifestPath, JsonSerializer.SerializeToUtf8Bytes(manifest, ManifestOptions));
            execution.CancellationToken.ThrowIfCancellationRequested();
            TextExchangeFiles.NewDirectory(destination.FullName, args.RequireResolvedFileAccess);
            string finalWorkbook = Path.Combine(destination.FullName, WorkbookName);
            string finalManifest = Path.Combine(destination.FullName, ManifestName);
            args.RequireResolvedFileAccess?.Invoke(finalWorkbook, true);
            args.RequireResolvedFileAccess?.Invoke(finalManifest, true);
            Directory.Move(stage.FullName, destination.FullName);
            return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
            {
                OutputPath = finalWorkbook,
                ManifestPath = finalManifest,
                manifest.Target,
                manifest.SourceCulture,
                manifest.TargetCultures,
                manifest.WorkbookSha256,
                workbook.UserRowCount,
                Verified = true
            }), "Exported the verified Siemens library workbook and its baseline manifest.");
        }
        finally { TextExchangeFiles.Cleanup(stage); }
    }

    private CommandResult Import(TiaPortal portal, ExclusiveAccess access, LibraryTarget target,
        CommandArgs args, CommandExecutionContext execution)
    {
        bool dryRun = args.GetBool("dry-run", true);
        string priorPreview = args.GetString("preview-sha256");
        if (!dryRun && (!args.GetBool("confirm") || string.IsNullOrWhiteSpace(priorPreview)))
            return CommandResult.CreateFailure("Apply requires confirm=true and preview-sha256 from a reviewed dry run.");

        var manifestFile = TextExchangeFiles.Input(args.GetString("manifest-path"), ".json", args.RequireResolvedFileAccess);
        var manifest = JsonSerializer.Deserialize<LibraryTextManifest>(TextExchangeFiles.Read(manifestFile), ManifestOptions)
            ?? throw new InvalidDataException("A library text export manifest is required.");
        if (manifest.SchemaVersion != 1 || manifest.Target == null || string.IsNullOrWhiteSpace(manifest.SourceCulture) ||
            manifest.TargetCultures == null || manifest.TargetCultures.Length == 0 ||
            TextExchangeFiles.Hash(manifest.Target) != TextExchangeFiles.Hash(target.Identity))
            throw new InvalidDataException("The export manifest does not match the selected library object or its released version.");

        var baselineFile = TextExchangeFiles.Input(Path.Combine(manifestFile.DirectoryName!, WorkbookName), ".xlsx", args.RequireResolvedFileAccess);
        var baselineBytes = TextExchangeFiles.Read(baselineFile);
        if (!PlcWorkflowPrimitives.FixedEquals(manifest.WorkbookSha256, PlcWorkflowPrimitives.Hash(baselineBytes)))
            throw new InvalidDataException("Keep the original LibraryTexts.xlsx beside its manifest and edit a copy.");
        var editedFile = TextExchangeFiles.Input(args.GetString("input-path"), ".xlsx", args.RequireResolvedFileAccess);
        var editedBytes = TextExchangeFiles.Read(editedFile);
        var baseline = LibraryTextWorkbook.Read(baselineBytes, manifest.SourceCulture, manifest.TargetCultures);
        if (!PlcWorkflowPrimitives.FixedEquals(manifest.WorkbookFingerprint, baseline.Fingerprint))
            throw new InvalidDataException("The original workbook differs from its manifest.");
        var edited = LibraryTextWorkbook.Read(editedBytes, manifest.SourceCulture, manifest.TargetCultures);
        var changes = baseline.ReviewTranslations(edited);

        var stage = TextExchangeFiles.CreateStage();
        try
        {
            LibraryTextWorkbook Observe(string name)
            {
                var current = SelectTarget(portal, args, import: true);
                if (TextExchangeFiles.Hash(current.Identity) != TextExchangeFiles.Hash(target.Identity))
                    throw new InvalidOperationException("The library object or type version changed during import.");
                return ExportWorkbook(current, new FileInfo(Path.Combine(stage.FullName, name)), manifest.SourceCulture, manifest.TargetCultures, out _);
            }

            var current = Observe("destination.xlsx");
            if (current.Fingerprint != baseline.Fingerprint && current.Fingerprint != edited.Fingerprint)
                return CommandResult.CreateFailure("Library workbook baseline is stale. Export the intended library object again and reconcile the translations.");

            bool alreadyMatches = current.Fingerprint == edited.Fingerprint;
            var review = new
            {
                Target = target.Identity,
                manifest.SourceCulture,
                manifest.TargetCultures,
                manifest.WorkbookSha256,
                InputSha256 = PlcWorkflowPrimitives.Hash(editedBytes),
                CurrentFingerprint = current.Fingerprint,
                CanApply = true,
                AlreadyMatches = alreadyMatches,
                Changes = alreadyMatches ? Array.Empty<LibraryTextChange>() : changes
            };
            string previewSha = TextExchangeFiles.Hash(new
            {
                Review = review, PortalId = portal.GetCurrentProcess().Id,
                PortalHandle = RuntimeHelpers.GetHashCode(portal),
                // Siemens can return a new managed wrapper when an open library is enumerated.
                TargetHandle = target.TransactionOwner.GetHashCode()
            });
            if (dryRun)
                return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new { DryRun = true, PreviewSha256 = previewSha, Review = review }),
                    "Reviewed the exact library translation changes.");
            if (!PlcWorkflowPrimitives.FixedEquals(priorPreview, previewSha))
                return CommandResult.CreateFailure("The library text preview is stale. Review a new dry run.");
            if (alreadyMatches)
                return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new { Applied = false, Verified = true, Review = review }),
                    "The library text already matches the reviewed workbook.");

            var stagedInput = new FileInfo(Path.Combine(stage.FullName, "approved.xlsx"));
            File.WriteAllBytes(stagedInput.FullName, editedBytes);
            string? nativeState = null;
            object[]? messages = null;
            try
            {
                using var transaction = access.Transaction(target.TransactionOwner, "Apply and verify library translations");
                var result = target.Import(stagedInput);
                nativeState = result.State.ToString();
                messages = Messages(result.Messages);
                if (result.State != LibraryTextResultState.Success)
                    throw new InvalidOperationException($"Siemens library import reported '{nativeState}'.");
                if (Observe("before-commit.xlsx").Fingerprint != edited.Fingerprint)
                    throw new InvalidOperationException("The exact library object did not read back the reviewed translation changes.");
                execution.CancellationToken.ThrowIfCancellationRequested();
                transaction.CommitOnDispose();
            }
            catch (Exception ex)
            {
                bool restored = false;
                try { restored = Observe("rollback.xlsx").Fingerprint == current.Fingerprint; }
                catch { }
                var failure = _session.RecordReadFailure(ex);
                return CommandResult.CreateFailure($"Library text import failed. {EngineeringFailure.Describe(failure)}",
                    CommandArtifactSupport.SerializeJson(new { Applied = false, RollbackVerified = restored, NativeState = nativeState, Messages = messages, Review = review }), failure);
            }

            try
            {
                if (Observe("after-commit.xlsx").Fingerprint != edited.Fingerprint)
                    throw new InvalidOperationException("The committed Siemens workbook readback differed from the reviewed changes.");
            }
            catch (Exception ex)
            {
                var failure = _session.RecordReadFailure(ex);
                return CommandResult.CreateFailure("The library import committed but fresh readback could not be verified.",
                    CommandArtifactSupport.SerializeJson(new { Applied = true, Verified = false, NativeState = nativeState, Messages = messages, Review = review }), failure);
            }
            return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
            {
                Applied = true, Verified = true, NativeState = nativeState, Messages = messages, Review = review
            }), "Applied and verified the library translations.");
        }
        finally { TextExchangeFiles.Cleanup(stage); }
    }

    private LibraryTarget SelectTarget(TiaPortal portal, CommandArgs args, bool import)
    {
        string scope = args.GetString("library-scope", "project");
        string globalSelector = args.GetString("global-library");
        string kind = args.GetString("object-kind");
        string objectPath = args.GetString("object-path").Replace('\\', '/');
        var parts = objectPath.Split('/');
        if (parts.Any(part => string.IsNullOrWhiteSpace(part) || part != part.Trim()))
            throw new ArgumentException("Supply an exact object-path relative to Types or Master copies.");
        if (kind is not ("type" or "master-copy"))
            throw new ArgumentException("Specify object-kind=type or object-kind=master-copy.");
        if (scope == "project")
        {
            if (globalSelector.Length != 0) throw new ArgumentException("A global library selection requires library-scope=global.");
            _session.ThrowIfProjectUnavailable();
            var project = _session.Project ?? throw new InvalidOperationException("Open a TIA project first.");
            if (import && (project is not Project || _session.Session != null))
                throw new InvalidOperationException("Project library text import requires a standalone TIA project.");
            var library = project.ProjectLibrary;
            var asset = ResolveAsset(library.TypeFolder, library.MasterCopyFolder, parts, kind);
            return MakeTarget(scope, project.Path.FullName, kind, objectPath, asset, project.LanguageSettings, project,
                (file, source, cultures) => library.ExportLibraryTexts(file, source, cultures, new[] { asset }),
                file => library.ImportLibraryTexts(file, updateSourceLanguage: false), import);
        }
        if (scope != "global" || string.IsNullOrWhiteSpace(globalSelector))
            throw new ArgumentException("Select library-scope=project or supply the name or path of an exact open user global library.");
        var selected = VciService.RequireOne(portal.GlobalLibraries.Where(library =>
            library.Name == globalSelector || string.Equals(library.Path?.FullName, globalSelector, StringComparison.OrdinalIgnoreCase)),
            "open global library", globalSelector);
        if (selected is not UserGlobalLibrary global || global.Path == null)
            throw new InvalidOperationException("Library text exchange requires a user global library.");
        if (import && (global.IsReadOnly || global.IsWriteProtected))
            throw new InvalidOperationException("Open the exact user global library in writable mode before importing texts.");
        var globalAsset = ResolveAsset(global.TypeFolder, global.MasterCopyFolder, parts, kind);
        return MakeTarget(scope, global.Path.FullName, kind, objectPath, globalAsset, global.LanguageSettings, global,
            (file, source, cultures) => global.ExportLibraryTexts(file, source, cultures, new[] { globalAsset }),
            file => global.ImportLibraryTexts(file, updateSourceLanguage: false), import);
    }

    private static IEngineeringObject ResolveAsset(LibraryTypeFolder types, MasterCopyFolder copies, string[] parts, string kind)
    {
        if (kind == "type")
        {
            foreach (var part in parts.Take(parts.Length - 1))
                types = VciService.RequireOne(types.Folders.Where(folder => folder.Name == part), "library type folder", part);
            return VciService.RequireOne(types.Types.Where(type => type.Name == parts.Last()), "library type", parts.Last());
        }

        foreach (var part in parts.Take(parts.Length - 1))
            copies = VciService.RequireOne(copies.Folders.Where(folder => folder.Name == part), "master copy folder", part);
        return VciService.RequireOne(copies.MasterCopies.Where(copy => copy.Name == parts.Last()), "master copy", parts.Last());
    }

    private static LibraryTarget MakeTarget(string scope, string path, string kind, string objectPath, IEngineeringObject asset,
        LanguageSettings settings, ITransactionSupport owner, Action<FileInfo, Language, Language[]> export,
        Func<FileInfo, LibraryTextResult> import, bool writing)
    {
        var identity = new LibraryTextIdentity { LibraryScope = scope, LibraryPath = path, ObjectKind = kind, ObjectPath = objectPath };
        if (asset is LibraryType type)
        {
            var versions = type.Versions.ToArray();
            var selected = VciService.RequireOne(versions.Where(version => version.IsDefault && version.State == LibraryTypeVersionState.Committed),
                "released default version", objectPath);
            if (writing && versions.Any(version => version.State != LibraryTypeVersionState.Committed))
                throw new InvalidOperationException("Resolve the selected library type's in-work version before importing text.");
            identity.TypeGuid = type.Guid.ToString();
            identity.TypeVersion = selected.VersionNumber.ToString();
            identity.VersionGuid = selected.Guid.ToString();
            identity.VersionInventory = versions.Select(version => $"{version.Guid:N}/{version.VersionNumber}/{version.State}/{version.IsDefault}")
                .OrderBy(item => item, StringComparer.Ordinal).ToArray();
        }
        else if (asset is MasterCopy copy)
        {
            identity.MasterCopyCreated = copy.CreationDate.ToString("O");
        }
        return new LibraryTarget(identity, settings, owner, export, import);
    }

    private static LibraryTextWorkbook ExportWorkbook(LibraryTarget target, FileInfo file, string sourceCulture, string[] targets, out byte[] bytes)
    {
        if (targets.Length == 0 || targets.Contains(sourceCulture, StringComparer.OrdinalIgnoreCase) ||
            targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Length)
            throw new ArgumentException("Supply distinct target cultures, different from the source culture.");
        var active = target.Settings.ActiveLanguages.ToDictionary(language => language.Culture.Name, StringComparer.Ordinal);
        Language RequireCulture(string culture) => active.TryGetValue(culture, out var language)
            ? language : throw new InvalidOperationException($"Culture '{culture}' is not active in the selected library scope. Active cultures: {string.Join(", ", active.Keys)}.");
        target.Export(file, RequireCulture(sourceCulture), targets.Select(RequireCulture).ToArray());
        if (!file.Exists)
            throw new InvalidOperationException("Siemens did not produce a library text workbook for the selected object.");
        bytes = TextExchangeFiles.Read(file);
        return LibraryTextWorkbook.Read(bytes, sourceCulture, targets);
    }

    private static object[] Messages(LibraryTextResultMessageComposition messages) =>
        messages.Select(message => new { Type = message.Type.ToString(), message.Message, Messages = Messages(message.Messages) }).Cast<object>().ToArray();

    private sealed class LibraryTarget(LibraryTextIdentity identity, LanguageSettings settings, ITransactionSupport transactionOwner,
        Action<FileInfo, Language, Language[]> export, Func<FileInfo, LibraryTextResult> import)
    {
        public LibraryTextIdentity Identity { get; } = identity;
        public LanguageSettings Settings { get; } = settings;
        public ITransactionSupport TransactionOwner { get; } = transactionOwner;
        public Action<FileInfo, Language, Language[]> Export { get; } = export;
        public Func<FileInfo, LibraryTextResult> Import { get; } = import;
    }

    internal sealed class LibraryTextManifest
    {
        public int SchemaVersion { get; set; }
        public LibraryTextIdentity? Target { get; set; }
        public string SourceCulture { get; set; } = "";
        public string[] TargetCultures { get; set; } = Array.Empty<string>();
        public string WorkbookSha256 { get; set; } = "";
        public string WorkbookFingerprint { get; set; } = "";
    }

    internal sealed class LibraryTextIdentity
    {
        public string LibraryScope { get; set; } = "";
        public string LibraryPath { get; set; } = "";
        public string ObjectKind { get; set; } = "";
        public string ObjectPath { get; set; } = "";
        public string? TypeGuid { get; set; }
        public string? TypeVersion { get; set; }
        public string? VersionGuid { get; set; }
        public string[]? VersionInventory { get; set; }
        public string? MasterCopyCreated { get; set; }
    }
#endif
}
