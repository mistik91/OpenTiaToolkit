using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Core.Commands.Plc;

internal sealed class ValidatePlcTagsCommand(EngineeringValidationService validation) : ICommand
{
    public string Name => "validate-plc-tags";
    public string Description => "Checks existing PLC tag data types and logical addresses using the native V21.1 API";
    public CommandSchema Schema => new(Description, new[]
    {
        new CommandParameter("plc-name", CommandParameterType.String, "Exact name or full path returned by list-plcs", required: true),
        new CommandParameter("table-path", CommandParameterType.String, "Optional exact table path such as Line1/Inputs"),
        new CommandParameter("tag-name", CommandParameterType.String, "Optional exact tag name"),
        new CommandParameter("expected-project-path", CommandParameterType.String, "Optional exact path of the selected project"),
        new CommandParameter("output-path", CommandParameterType.Path, "Optional output JSON file for the validation report")
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        validation.ValidateTagsAsync(args);
}
