using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Commands;
#if OPENTIA_NATIVE_V211
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.Library;
using Siemens.Engineering.Library.MasterCopies;
#endif

namespace OpenTiaToolkit.Core.Services;

internal enum HmiMasterCopyOperation { Capture, Instantiate, CopyLibrary }

internal sealed partial class HmiMasterCopies
{
    private const string NativeRequirement = "Unified HMI master-copy operations require the native V21.1 worker and TIA Portal V21.1.";
    internal const string WinCcAssembly = "Siemens.Engineering.WinCC.dll";

    private static string? CapabilityFailure()
    {
        if (!TiaPortalAssemblyResolver.SupportsNativeV211) return NativeRequirement;
        var apiDirectory = TiaPortalAssemblyResolver.GetPublicApiDirectory();
        return apiDirectory != null && File.Exists(Path.Combine(apiDirectory, WinCcAssembly))
            ? null : $"Unified HMI master-copy operations require {WinCcAssembly} in the selected V21.1 PublicAPI.";
    }

    internal static object NativeCapability()
    {
        var unavailableReason = CapabilityFailure();
        return new { available = unavailableReason == null, unavailableReason };
    }

    internal Task<CommandResult> RunAsync(HmiMasterCopyOperation operation, CommandArgs args, CommandExecutionContext execution)
    {
        var unavailableReason = CapabilityFailure();
#if OPENTIA_NATIVE_V211
        if (unavailableReason == null)
            return _session.RunExclusiveAsync(() => Task.FromResult(Run(operation, args, execution)));
#endif
        var reason = unavailableReason ?? NativeRequirement;
        return Task.FromResult(CommandResult.CreateFailure(reason, new { available = false, unavailableReason = reason }));
    }

#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;
    private readonly V21UnifiedHmiAdapter _hmi;

    public HmiMasterCopies(EngineeringSessionContext session, ILogger<HmiMasterCopies> logger)
    {
        _session = session;
        _hmi = new V21UnifiedHmiAdapter(logger);
    }

    private CommandResult Run(HmiMasterCopyOperation operation, CommandArgs args, CommandExecutionContext execution)
    {
        try
        {
            bool dryRun = args.GetBool("dry-run", true);
            if (!dryRun && (!args.GetBool("confirm") || string.IsNullOrWhiteSpace(args.GetString("preview-sha256"))))
                return CommandResult.CreateFailure("Apply requires confirm=true and preview-sha256 from a reviewed dry run.");
            _session.ThrowIfProjectUnavailable();
            var portal = _session.Portal ?? throw new InvalidOperationException("No TIA Portal is currently connected.");
            var project = _session.Project ?? throw new InvalidOperationException("No TIA project is currently open.");
            using var access = portal.ExclusiveAccess("OpenTiaToolkit Unified master copy");

            var plan = operation switch
            {
                HmiMasterCopyOperation.Capture => PlanCapture(portal, project, args),
                HmiMasterCopyOperation.Instantiate => PlanInstantiate(portal, project, args),
                HmiMasterCopyOperation.CopyLibrary => PlanLibraryCopy(portal, project, args),
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
            string[] baseline = plan.Inventory();
            bool collision = plan.Collision || baseline.Any(name => string.Equals(name, plan.Name, StringComparison.OrdinalIgnoreCase));
            var review = new
            {
                Operation = operation.ToString(),
                ProjectPath = project.Path.FullName,
                plan.Source,
                plan.Target,
                CanApply = !collision,
                Collision = collision ? plan.Name : null,
                plan.Dependencies
            };
            var preview = CommandArtifactSupport.SerializeJson(new { review, baseline, ProjectHandle = RuntimeHelpers.GetHashCode(project) });
            string previewSha256 = PlcWorkflowPrimitives.Hash(Encoding.UTF8.GetBytes(preview.GetRawText()));
            if (dryRun)
                return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new { DryRun = true, previewSha256, review }),
                    collision ? "The selected target already contains that name." : "Reviewed the Unified master-copy operation.");
            if (collision) return CommandResult.CreateFailure("The target already contains the reviewed object name.", review);
            if (!PlcWorkflowPrimitives.FixedEquals(args.GetString("preview-sha256"), previewSha256))
                return CommandResult.CreateFailure("The master-copy preview is stale. Review a new dry run.");

            object observed;
            try
            {
                using (var transaction = access.Transaction(plan.Persistence, "Apply and verify Unified master copy"))
                {
                    observed = plan.Apply();
                    if (!Ordered(plan.Inventory()).SequenceEqual(Ordered(baseline.Append(plan.Name)), StringComparer.Ordinal))
                        throw new InvalidOperationException("The selected target inventory does not match the reviewed change.");
                    execution.CancellationToken.ThrowIfCancellationRequested();
                    transaction.CommitOnDispose();
                }
            }
            catch (Exception ex)
            {
                bool restored = false;
                try { restored = Ordered(plan.Inventory()).SequenceEqual(Ordered(baseline), StringComparer.Ordinal); }
                catch { /* A disconnected or unreadable project cannot establish rollback. */ }
                var failure = _session.RecordReadFailure(ex);
                return CommandResult.CreateFailure(
                    $"Unified master-copy operation failed. {EngineeringFailure.Describe(failure)}",
                    CommandArtifactSupport.SerializeJson(new { Applied = false, RollbackVerified = restored, review }), failure);
            }
            return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new { Applied = true, Verified = true, review, observed }),
                $"Applied and verified the Unified master-copy operation for '{plan.Name}'.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }

    private CopyPlan PlanCapture(TiaPortal portal, ProjectBase project, CommandArgs args)
    {
        string kind = args.GetString("object-kind");
        var (software, device, hmiPath) = ResolveSoftware(project, args.GetString("hmi-name"), kind);
        var sourcePath = Segments(args.GetString("source-path"));
        string sourceName = sourcePath.Last();
        var slot = ResolveAssetSlot(project, software, kind, sourcePath.Take(sourcePath.Length - 1).ToArray());
        var source = Exact(slot.Find(sourceName), sourceName, kind);
        var sourceSnapshot = InspectAsset(source, software);
        var library = ResolveLibrary(portal, project, args.GetString("library-scope", "project"), args.GetString("global-library"), true);
        var folder = MasterFolder(library, args.GetString("folder-path"));
        string name = Name(args.GetString("master-copy-name", sourceName));
        return new CopyPlan(name, library.Persistence!,
            new { Device = device, HmiName = software?.Name, HmiPath = hmiPath, Kind = kind, Path = string.Join("/", sourcePath), Details = sourceSnapshot },
            new { library.Identity, FolderPath = args.GetString("folder-path"), MasterCopyName = name },
            Array.Empty<string>(), () => MasterNames(folder), () =>
            {
                var copy = folder.MasterCopies.Create((IMasterCopySource)source);
                copy.Name = name;
                return VerifyMaster(folder, name, new[] { (sourceName, slot.ContentType) });
            });
    }

    private CopyPlan PlanInstantiate(TiaPortal portal, ProjectBase project, CommandArgs args)
    {
        string kind = args.GetString("object-kind");
        var (software, device, hmiPath) = ResolveSoftware(project, args.GetString("hmi-name"), kind);
        var targetParent = OptionalSegments(args.GetString("target-parent-path"));
        var slot = ResolveAssetSlot(project, software, kind, targetParent);
        IEnumerable<IEngineeringObject> ReadTarget() => ResolveAssetSlot(project, software, kind, targetParent).Read();
        var library = ResolveLibrary(portal, project, args.GetString("library-scope", "project"), args.GetString("global-library"), false);
        var (copy, copyPath) = FindMaster(library, args.GetString("master-copy-path"));
        var contents = MasterContents(copy);
        if (contents.Length != 1 || !MatchesContentType(contents[0].Type, slot.ContentType))
            throw new ArgumentException($"The master copy must contain exactly one supported '{kind}' object.");
        string name = contents[0].Name;
        string targetPath = string.Join("/", targetParent.Append(name));
        var assertions = software == null ? NoTagAssertions(args) : ReadTagAssertions(args, software);
        bool collision = kind == "screen" && _hmi.ListScreenPaths(software!).Any(path =>
            string.Equals(path.Split('/').Last(), name, StringComparison.OrdinalIgnoreCase));
        collision |= kind == "tag" && software!.Tags.Find(name) != null;
        bool contentKindVerified = contents[0].Type == slot.ContentType;
        var dependencies = new[] { "Master-copy metadata describes its top-level objects. References embedded in the contents are checked where Openness exposes them after creation." };
        return new CopyPlan(name, project,
            new { library.Identity, Path = copyPath, Details = DescribeMaster(copy), ContentKindVerified = contentKindVerified },
            new { Device = device, HmiName = software?.Name, HmiPath = hmiPath, Kind = kind, Path = targetPath, ExpectedTagBindings = assertions },
            dependencies, () => Ordered(ReadTarget().Select(item => TiaReflectionHelper.GetName(item) ?? "")), () =>
            {
                var created = slot.Create(copy);
                if (TiaReflectionHelper.GetName(created) != name)
                    throw new InvalidOperationException($"Siemens returned object name '{TiaReflectionHelper.GetName(created)}' instead of '{name}'.");
                var target = ResolveAssetSlot(project, software, kind, targetParent).Find(name);
                if (target == null || TiaReflectionHelper.GetName(target) != name || target.GetType() != slot.ContentType)
                    throw new InvalidOperationException($"The '{kind}' object '{name}' was missing from its reviewed destination on readback.");
                var observedBindings = new HashSet<string>(StringComparer.Ordinal);
                var details = InspectAsset(target, software, observedBindings);
                if (!assertions.All(assertion => observedBindings.Contains(assertion.Path)))
                    throw new InvalidOperationException("The copied object was missing an expected HMI tag reference.");
                return details;
            }, collision);
    }

    private static CopyPlan PlanLibraryCopy(TiaPortal portal, ProjectBase project, CommandArgs args)
    {
        var source = ResolveLibrary(portal, project, args.GetString("source-library-scope", "project"), args.GetString("source-global-library"), false);
        var (copy, copyPath) = FindMaster(source, args.GetString("master-copy-path"));
        var contents = MasterContents(copy);
        if (contents.Length == 0) throw new ArgumentException("The source master copy has no readable content descriptions.");
        var target = ResolveLibrary(portal, project, args.GetString("target-library-scope", "project"), args.GetString("target-global-library"), true);
        var folderPath = args.GetString("target-folder-path");
        var folder = MasterFolder(target, folderPath);
        string name = Name(args.GetString("target-master-copy-name", copy.Name));
        return new CopyPlan(name, target.Persistence!,
            new { source.Identity, Path = copyPath, Details = DescribeMaster(copy) },
            new { target.Identity, FolderPath = folderPath, MasterCopyName = name },
            Array.Empty<string>(), () => MasterNames(folder), () =>
            {
                var created = folder.MasterCopies.CreateFrom(copy);
                created.Name = name;
                return VerifyMaster(folder, name, contents);
            });
    }

    private static (HmiSoftware? Software, string? Device, string? Path) ResolveSoftware(ProjectBase project, string hmiName, string kind)
    {
        if (kind == "project-graphic")
        {
            if (!string.IsNullOrWhiteSpace(hmiName))
                throw new ArgumentException("Project graphics use the project scope. Omit hmi-name.");
            return (null, null, null);
        }
        var target = UnifiedHmiEngineeringTarget.Resolve(project, hmiName);
        return (target.Software, target.Device.Name, target.Path);
    }

    private static MasterLibrary ResolveLibrary(TiaPortal portal, ProjectBase project, string scope, string global, bool write)
    {
        if (string.Equals(scope, "project", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(global)) throw new ArgumentException("A global library selection requires library-scope=global.");
            return new MasterLibrary(project.ProjectLibrary.MasterCopyFolder, project, "project");
        }
        if (!string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(global))
            throw new ArgumentException("Supply library-scope=project or select an exact open global library by name or path.");
        var library = portal.GlobalLibraries.SingleOrDefault(candidate => string.Equals(candidate.Name, global, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(candidate.Path?.FullName, global, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Global library '{global}' was not found among the open libraries.");
        var persistence = library as UserGlobalLibrary;
        if (write && (persistence == null || library.IsReadOnly))
            throw new InvalidOperationException("The destination must be a writable user global library.");
        return new MasterLibrary(library.MasterCopyFolder, persistence, library.Path?.FullName ?? library.Name);
    }

    private static MasterCopyFolder MasterFolder(MasterLibrary library, string path) =>
        (MasterCopyFolder)LibraryService.NavigateFolder(library.Root, string.Join("/", OptionalSegments(path)), "Master copy folder");

    private static (MasterCopy Copy, string Path) FindMaster(MasterLibrary library, string path)
    {
        var segments = Segments(path);
        string name = segments.Last();
        var folder = MasterFolder(library, string.Join("/", segments.Take(segments.Length - 1)));
        return (Exact(folder.MasterCopies.Find(name), name, "master copy"), string.Join("/", segments));
    }

    private static object VerifyMaster(MasterCopyFolder folder, string name, (string Name, Type Type)[] expected)
    {
        var observed = Exact(folder.MasterCopies.Find(name), name, "master copy");
        var actual = MasterContents(observed);
        if (actual.Length != expected.Length || actual.Zip(expected, (left, right) =>
                left.Name == right.Name && MatchesContentType(left.Type, right.Type)).Any(equal => !equal))
            throw new InvalidOperationException("Readback of the library master copy returned different content names or types.");
        return DescribeMaster(observed);
    }

    private static bool OpaqueContentType(Type? type) => type == null ||
        type.FullName == "Siemens.Engineering.Internal.EngineeringDummy";

    private static bool MatchesContentType(Type? reported, Type expected) =>
        reported == expected || OpaqueContentType(reported) || LegacyContentType(expected)?.Equals(reported) == true;

    private static Type? LegacyContentType(Type type) => type.Name switch
    {
        "HmiTag" => typeof(Siemens.Engineering.Hmi.Tag.Tag),
        "HmiTagTable" => typeof(Siemens.Engineering.Hmi.Tag.TagTable),
        "HmiTagTableGroup" => typeof(Siemens.Engineering.Hmi.Tag.TagUserFolder),
        "HmiTextList" or "HmiSystemTextList" => typeof(Siemens.Engineering.Hmi.TextGraphicList.TextList),
        "HmiGraphicList" => typeof(Siemens.Engineering.Hmi.TextGraphicList.GraphicList),
        _ => null
    };

    private static (string Name, Type Type)[] MasterContents(MasterCopy copy) =>
        copy.ContentDescriptions.Select(content => (content.ContentName, content.ContentType))
            .OrderBy(item => item.ContentName, StringComparer.Ordinal).ThenBy(item => item.ContentType?.FullName, StringComparer.Ordinal).ToArray();

    private static object DescribeMaster(MasterCopy copy) => new
    {
        copy.Name,
        copy.CreationDate,
        Contents = MasterContents(copy).Select(content => new { content.Name, ObjectType = content.Type?.FullName,
            ContentKindVerified = !OpaqueContentType(content.Type) }).ToArray()
    };

    private static string[] MasterNames(MasterCopyFolder folder) => Ordered(folder.MasterCopies.Select(copy => copy.Name));

    private static string[] Ordered(IEnumerable<string> names) => names.OrderBy(name => name, StringComparer.Ordinal).ToArray();

    private static string Name(string name) =>
        string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.IndexOfAny(new[] { '/', '\\' }) >= 0
            ? throw new ArgumentException("Supply a single exact name without path separators.")
            : name;

    private static string[] Segments(string path) => path.Split('/', '\\').Select(Name).ToArray();

    private static string[] OptionalSegments(string path) => string.IsNullOrEmpty(path) ? Array.Empty<string>() : Segments(path);

    private sealed class MasterLibrary(MasterCopySystemFolder root, ITransactionSupport? persistence, string identity)
    {
        public MasterCopySystemFolder Root { get; } = root;
        public ITransactionSupport? Persistence { get; } = persistence;
        public string Identity { get; } = identity;
    }

    private sealed class CopyPlan(string name, ITransactionSupport persistence, object source, object target,
        string[] dependencies, Func<string[]> inventory, Func<object> apply, bool collision = false)
    {
        public string Name { get; } = name;
        public ITransactionSupport Persistence { get; } = persistence;
        public object Source { get; } = source;
        public object Target { get; } = target;
        public string[] Dependencies { get; } = dependencies;
        public bool Collision { get; } = collision;
        public string[] Inventory() => inventory();
        public object Apply() => apply();
    }
#endif
}
