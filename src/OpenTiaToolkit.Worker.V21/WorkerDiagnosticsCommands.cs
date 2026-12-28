using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using OpenTiaToolkit.Contracts.Protocol;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Commands;
using OpenTiaToolkit.Application.Execution;
using OpenTiaToolkit.Core;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Worker.V21;

internal abstract class WorkerDiagnosticCommand : ICommand
{
    protected static readonly string[] RequiredSiemensAssemblies =
    {
        "Siemens.Engineering.Base.dll", "Siemens.Engineering.Step7.dll",
        "Siemens.Engineering.WinCCUnified.dll", "Siemens.Engineering.Startdrive.dll",
        "Siemens.Engineering.Safety.dll", "Siemens.Engineering.SafetyValidation.dll",
#if OPENTIA_NATIVE_V211
        HmiMasterCopies.WinCcAssembly,
#endif
    };
    protected WorkerDiagnosticCommand(string name, string description)
    {
        Name = name;
        Description = description;
        Schema = new CommandSchema(description);
    }

    public string Name { get; }
    public string Description { get; }
    public CommandSchema Schema { get; }
    public abstract Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger);

    protected static IReadOnlyDictionary<string, string> SiemensHashes()
    {
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? api = TiaPortalAssemblyResolver.GetPublicApiDirectory();
        if (api == null) return hashes;
        foreach (string name in RequiredSiemensAssemblies)
        {
            string path = Path.Combine(api, name);
            if (!File.Exists(path)) continue;
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
                hashes[name] = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        return hashes;
    }

    protected static object CompatibilityStatus(IReadOnlyDictionary<string, string> actual)
    {
        string profilePath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "compatibility", TiaPortalAssemblyResolver.ProfileName + ".json");
        if (!File.Exists(profilePath)) return new { matched = false, profilePath, error = "Compatibility profile is missing." };
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(profilePath)))
        {
            var mismatches = new List<string>();
            foreach (JsonElement assembly in document.RootElement.GetProperty("assemblies").EnumerateArray())
            {
                string name = assembly.GetProperty("name").GetString()!;
                string expected = assembly.GetProperty("sha256").GetString()!;
                if (!actual.TryGetValue(name, out string found) || !string.Equals(expected, found, StringComparison.OrdinalIgnoreCase))
                    mismatches.Add(name);
            }
            return new { matched = mismatches.Count == 0, profilePath, mismatches };
        }
    }
}

internal sealed class VersionCommand : WorkerDiagnosticCommand
{
    public VersionCommand() : base("version", "Reports toolkit, IPC, worker, runtime, and target TIA versions.") { }

    public override Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger)
    {
        Assembly assembly = typeof(Program).Assembly;
        return Task.FromResult(CommandResult.CreateSuccess(new
        {
            toolkitVersion = assembly.GetName().Version?.ToString(),
            informationalVersion = FileVersionInfo.GetVersionInfo(assembly.Location).ProductVersion,
            protocolVersion = ProtocolConstants.Version,
            worker = TiaPortalAssemblyResolver.ApiRelease,
            runtime = Environment.Version.ToString(),
            targetFramework = ".NET Framework 4.8",
            tiaPortalTarget = TiaPortalAssemblyResolver.ApiRelease
        }));
    }
}

internal sealed class DoctorCommand : WorkerDiagnosticCommand
{
    private readonly ApiSelfDescriptionService _api;
    public DoctorCommand(ApiSelfDescriptionService api) : base("doctor", "Checks the isolated worker runtime, Siemens V21 API, paths, and process architecture.") { _api = api; }

    public override Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger)
    {
        const string startdriveAssembly = "Siemens.Engineering.Startdrive.dll";
        string? portalRoot = TiaPortalAssemblyResolver.GetTiaPortalRoot();
        string? apiDirectory = TiaPortalAssemblyResolver.GetPublicApiDirectory();
        string? portalExe = portalRoot == null ? null : Path.Combine(portalRoot, "Bin", "Siemens.Automation.Portal.exe");
        string? baseDll = apiDirectory == null ? null : Path.Combine(apiDirectory, "Siemens.Engineering.Base.dll");
        string? startdriveDll = apiDirectory == null ? null : Path.Combine(apiDirectory, startdriveAssembly);
        IReadOnlyDictionary<string, string> hashes = SiemensHashes();
        object compatibility = CompatibilityStatus(hashes);
        var apiMigration = _api.Diff(ApiSelfDescriptionService.DefaultBaselinePath());
        var mismatches = compatibility.GetType().GetProperty("mismatches")?.GetValue(compatibility) as IReadOnlyCollection<string>
            ?? Array.Empty<string>();
        var assessment = WorkerDiagnosticAssessment.Evaluate(Environment.Is64BitProcess,
            RequiredSiemensAssemblies.Where(name => !hashes.ContainsKey(name)).ToArray(),
            compatibility.GetType().GetProperty("error") == null, mismatches, apiMigration.Compatible);
        object data = new
        {
            healthy = assessment.Healthy,
            failures = assessment.Failures,
            warnings = assessment.Warnings,
            process64Bit = Environment.Is64BitProcess,
            processId = Process.GetCurrentProcess().Id,
            workerPath = Assembly.GetExecutingAssembly().Location,
            portalRoot,
            portalRelease = TiaPortalAssemblyResolver.GetPortalRelease()?.ToString(2),
            portalFileVersion = File.Exists(portalExe) ? FileVersionInfo.GetVersionInfo(portalExe!).FileVersion : null,
            opennessApiDirectory = apiDirectory,
            opennessApiRelease = TiaPortalAssemblyResolver.ApiRelease,
            opennessAssemblyVersion = File.Exists(baseDll) ? AssemblyName.GetAssemblyName(baseDll!).Version?.ToString() : null,
            startdrive = new
            {
                available = hashes.ContainsKey(startdriveAssembly),
                fileVersion = File.Exists(startdriveDll) ? FileVersionInfo.GetVersionInfo(startdriveDll!).FileVersion : null
            },
            siemensAssemblies = hashes,
            compatibility,
            apiMigration,
            auditJournal = Environment.GetEnvironmentVariable("OPEN_TIA_AUDIT_JOURNAL"),
            failureInjectionEnabled = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPEN_TIA_WORKER_FAILURE_INJECTION"))
        };
        return Task.FromResult(assessment.Healthy
            ? CommandResult.CreateSuccess(data, assessment.Warnings.Count == 0
                ? $"The isolated {TiaPortalAssemblyResolver.ApiRelease} worker passed diagnostics."
                : $"The isolated {TiaPortalAssemblyResolver.ApiRelease} worker passed diagnostics with binary baseline warnings; validate affected workflows.")
            : CommandResult.CreateFailure(string.Join(" ", assessment.Failures), data));
    }
}

internal sealed class CapabilitiesCommand : WorkerDiagnosticCommand
{
    private readonly IServiceProvider _services;
    public CapabilitiesCommand(IServiceProvider services) : base("capabilities", "Reports the worker capability profile and exact Siemens assembly hashes.") { _services = services; }

    public override Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger)
    {
        var executor = _services.GetRequiredService<WorkerCommandExecutor>();
        IReadOnlyDictionary<string, string> hashes = SiemensHashes();
        bool nativeScreens = TiaPortalAssemblyResolver.SupportsNativeScreenExchange;
        return Task.FromResult(CommandResult.CreateSuccess(new
        {
            protocolVersion = ProtocolConstants.Version,
            worker = TiaPortalAssemblyResolver.ApiRelease,
            validation = new
            {
                project = EngineeringValidationService.NativeCapability(),
                plcTags = EngineeringValidationService.NativeCapability()
            },
            hmiParameterSets = HmiParameterSets.NativeCapability(),
            hmiMasterCopies = HmiMasterCopies.NativeCapability(),
            plcAlarmTextDocuments = PlcAlarmTextExchange.NativeCapability(),
            hardwareDeclarationExport = HardwareDeclarationExport.NativeCapability(),
            hardwareDeclarationImport = HardwareDeclarationImport.NativeCapability(),
            libraryTextExchange = LibraryTextExchange.NativeCapability(),
            winccmlScreenExchange = new
            {
                canExport = nativeScreens,
                canImport = nativeScreens,
                unavailableReason = nativeScreens ? null : "Standalone WinCCML screen exchange requires the native V21.1 worker and TIA Portal V21.1."
            },
            supportedCommandCount = executor.GetCatalog().Length,
            features = new[] { "isolated-worker", "single-request-queue", "typed-outcomes", "mutation-policy", "audit-journal", "pagination", "failure-injection", "versioned-worker-package", "compatibility-contract", "api-self-description", "migration-diff", "state-bound-blueprints", "official-v21-insights" },
            siemensAssemblyHashes = hashes,
            compatibility = CompatibilityStatus(hashes)
        }));
    }
}
