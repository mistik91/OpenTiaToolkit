using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class ImportHardwareDeclarationCommand(HardwareDeclarationImport importer) : IContextualCommand
{
    public string Name => "import-hardware-declaration";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Previews a hardware declaration against an empty native V21.1 project without importing or saving", new[]
    {
        new CommandParameter("expected-project-path", CommandParameterType.String, "Absolute path of the open standalone project file", required: true),
        new CommandParameter("source-path", CommandParameterType.Path, "Absolute path of the .yml or .hwl.yml file", required: true),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Preview only. Applying is unavailable", required: false, defaultValue: true),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Reserved. Confirmation cannot enable apply", required: false, defaultValue: false)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        importer.ExecuteAsync(args, context);
}
