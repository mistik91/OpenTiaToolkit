using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services.V21;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class CompileDeviceCommand(DeviceCompilation compiler) : ICommand
{
    public string Name => "compile-device";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Runs the Siemens device compiler for one station, including hardware, without saving or downloading", new[]
    {
        new CommandParameter("expected-project-path", CommandParameterType.String, "Absolute path of the open standalone project file", required: true),
        new CommandParameter("device-name", CommandParameterType.String, "Exact device name from list-devices", required: true),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Allow compilation to change the in-memory project", required: false, defaultValue: false)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        compiler.ExecuteAsync(args);
}
