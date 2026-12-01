using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Core.Commands.Portal;

internal sealed class ValidateProjectCommand(EngineeringValidationService validation) : ICommand
{
    public string Name => "validate-project";
    public string Description => "Runs the native V21.1 project integrity check in validation-only mode";
    public CommandSchema Schema => new(Description, new[]
    {
        new CommandParameter("expected-project-path", CommandParameterType.String, "Optional exact path of the selected project")
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        validation.ValidateProjectAsync(args.GetString("expected-project-path"));
}
