using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class ImportAndProvisionPlcCommand(HardwareDeclarationImport importer) : IContextualCommand
{
    public string Name => "import-and-provision-plc";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Imports into a clean empty V21.1 project and sets full-access and confidential configuration passwords on one new PLC in the same transaction. Preview first. No save or download.", new[]
    {
        new CommandParameter("expected-project-path", CommandParameterType.String, "Absolute path of the open standalone project file", required: true),
        new CommandParameter("source-path", CommandParameterType.Path, "Absolute path of the .yml or .hwl.yml file", required: true),
        new CommandParameter("device-name", CommandParameterType.String, "Exact name of the new CPU 1511-1 PN V2.9 station", required: true),
        new CommandParameter("credential-id", CommandParameterType.String, "Public GUID of the Windows generic credential pair for this new PLC. Never pass passwords.", required: true),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Preview by default. Set false only after review", required: false, defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Latest eligible previewHash from this project session, required for apply", required: false),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Explicitly authorize import and both credential writes in memory", required: false, defaultValue: false)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        importer.ExecuteAsync(args, context, provision: true);
}
