using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class ImportHardwareDeclarationCommand(HardwareDeclarationImport importer) : IContextualCommand
{
    public string Name => "import-hardware-declaration";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Previews or transactionally imports a verified hardware declaration into a native V21.1 project (empty by default) without saving", new[]
    {
        new CommandParameter("expected-project-path", CommandParameterType.String, "Absolute path of the open standalone project file", required: true),
        new CommandParameter("source-path", CommandParameterType.Path, "Absolute path of the .yml or .hwl.yml file", required: true),
        new CommandParameter("additive", CommandParameterType.Boolean, "Add hardware to a saved populated target. Creates an independent network unless existing-controller is specified", required: false, defaultValue: false),
        new CommandParameter("existing-station", CommandParameterType.String, "With additive=true and existing-controller, append IO modules to this exact exported ET 200MP device interface Ref", required: false),
        new CommandParameter("existing-controller", CommandParameterType.String, "With additive=true, extend the existing IO system at this exact exported controller interface Ref", required: false),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Preview by default. Set false only after review", required: false, defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Latest eligible previewHash from this project session, required for apply", required: false),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Explicitly commit the verified import in memory", required: false, defaultValue: false)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        importer.ExecuteAsync(args, context);
}
