using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class InspectHardwareDeclarationCommand : ICommand
{
    public string Name => "inspect-hardware-declaration";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Inspects hardware declaration YAML, lock mappings, export coverage and optional GSDML slot defaults offline", new[]
    {
        new CommandParameter("source-path", CommandParameterType.Path, "Exact .yml or .hwl.yml file", required: true),
        new CommandParameter("gsdml-path", CommandParameterType.Path, "Optional local GSDML XML matching a declared filename for offline default and fixed slot analysis", required: false)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger)
        => Task.FromResult(HardwareDeclarationInspection.Read(args));
}
