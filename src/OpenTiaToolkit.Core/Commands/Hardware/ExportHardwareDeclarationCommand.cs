using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class ExportHardwareDeclarationCommand(HardwareDeclarationExport export) : IContextualCommand
{
    public string Name => "export-hardware-declaration";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Exports native V21.1 hardware declaration YAML, lock file and log with device coverage", new[]
    {
        new CommandParameter("expected-project-path", CommandParameterType.String, "Exact path of the open standalone project", required: true),
        new CommandParameter("output-path", CommandParameterType.Path, "New directory under an existing parent outside the project", required: true)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        export.ExecuteAsync(args, context);
}
