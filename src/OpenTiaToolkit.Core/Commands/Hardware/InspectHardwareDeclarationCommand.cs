using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class InspectHardwareDeclarationCommand : ICommand
{
    public string Name => "inspect-hardware-declaration";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Inspects hardware declaration YAML, optional lock mappings and export coverage offline", new[]
    {
        new CommandParameter("source-path", CommandParameterType.Path, "Exact .yml or .hwl.yml file", required: true)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger)
        => Task.FromResult(HardwareDeclarationInspection.Read(args));
}
