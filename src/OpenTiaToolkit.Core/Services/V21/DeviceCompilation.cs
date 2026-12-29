using OpenTiaToolkit.Core.Commands;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Services.V21;

internal sealed class DeviceCompilation(EngineeringSessionContext session)
{
    internal Task<CommandResult> ExecuteAsync(CommandArgs args) =>
        session.RunExclusiveAsync(() => Task.FromResult(Run(args)));

    private CommandResult Run(CommandArgs args)
    {
        bool started = false;
        try
        {
            var name = args.GetString("device-name");
            var expected = args.GetString("expected-project-path");
            if (args.Has("dry-run")) return Reject("Device compilation has no dry run.");
            if (!args.GetBool("confirm") || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(expected))
                return Reject("Provide expected-project-path, device-name and confirm=true.");
            session.ThrowIfProjectUnavailable();
            if (session.Session != null || session.Project is not Project project || session.Portal == null)
                return Reject("Open a standalone project before compiling a device.");

            using var access = session.Portal.ExclusiveAccess("Compile device");
            var projectPath = project.Path.FullName;
            if (!HardwareDeclarationImport.MatchesProject(expected, projectPath))
                return Reject("The selected project does not match expected-project-path.");
            var matches = HardwareDeclarationExport.AllDevices(project)
                .Where(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1 || matches[0].Name != name)
                return Reject("Select a unique device by its exact name from list-devices.");
            var device = matches[0];
            if (HardwareDeclarationExport.IsDeviceProxy(device.TypeIdentifier))
                return Reject("Device proxies cannot be compiled.");
            var compiler = device.GetService<ICompilable>();
            if (compiler == null) return Reject("This device does not expose a Siemens device compiler.");
            var modifiedBefore = project.IsModified;
            started = true;
            var result = compiler.Compile();
            var diagnostics = V21CompilationDiagnosticProjector.Project(result.Messages,
                m => m.State.ToString(), m => m.Path, m => m.Description, m => m.Messages);
            bool success = result.ErrorCount == 0 && result.State is CompilerResultState.Success or
                CompilerResultState.Information or CompilerResultState.Warning;
            var data = new
            {
                projectPath,
                deviceName = name,
                compilePerformed = true,
                success,
                state = result.State.ToString(),
                errorCount = result.ErrorCount,
                warningCount = result.WarningCount,
                diagnostics,
                modifiedBefore,
                modifiedAfter = project.IsModified,
                saved = false
            };
            var message = $"Device compilation {result.State}. Errors: {result.ErrorCount}, warnings: {result.WarningCount}.";
            return success ? CommandResult.CreateSuccess(data, message) : CommandResult.CreateFailure(message, data);
        }
        catch (Exception ex)
        {
            var failure = session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure),
                new { compileStarted = started, recoveryRequired = started || failure is EngineeringSessionUnavailableException, saved = false }, failure);
        }
    }

    private static CommandResult Reject(string message) =>
        CommandResult.CreateValidationFailure(message, new { compilePerformed = false, saved = false });
}
