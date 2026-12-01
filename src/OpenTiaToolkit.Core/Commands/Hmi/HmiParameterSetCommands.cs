using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Core.Commands.Hmi;

internal sealed class ListHmiParameterSetTypesCommand(HmiParameterSets parameterSets) : ICommand
{
    public string Name => "list-hmi-parameter-set-types";
    public string Description => "Lists Unified HMI parameter set types in the native V21.1 engineering project";
    public CommandSchema Schema => new(Description, new[]
    {
        new CommandParameter("hmi-name", CommandParameterType.String, "Exact Unified HMI software name or device path from list-hmis", required: true)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        parameterSets.ReadAsync(args.GetString("hmi-name"), null);
}

internal sealed class ApplyHmiParameterSetPatchCommand(HmiParameterSets parameterSets) : IContextualCommand
{
    public string Name => "apply-hmi-parameter-set-patch";
    public string Description => "Previews or applies a reviewed patch to one Unified HMI parameter set type and its engineering presets";
    public CommandSchema Schema => new(Description, new[]
    {
        new CommandParameter("hmi-name", CommandParameterType.String, "Exact Unified HMI software name or device path from list-hmis", required: true),
        new CommandParameter("type-path", CommandParameterType.String, "Exact existing type path or new name in an existing group", required: true),
        new CommandParameter("patch", CommandParameterType.Object, "Version 1 patch object with mode, fields and presets", required: true),
        new CommandParameter("base-hash", CommandParameterType.String, "Inspection hash returned by get-hmi-parameter-set-type for updates"),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Review changes without writing to TIA", defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Hash returned by the reviewed dry run"),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorize the reviewed patch", defaultValue: false)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        parameterSets.PatchAsync(args, context);
}

internal sealed class GetHmiParameterSetTypeCommand(HmiParameterSets parameterSets) : ICommand
{
    public string Name => "get-hmi-parameter-set-type";
    public string Description => "Reads one Unified HMI parameter set type, its fields and engineering preset values";
    public CommandSchema Schema => new(Description, new[]
    {
        new CommandParameter("hmi-name", CommandParameterType.String, "Exact Unified HMI software name or device path from list-hmis", required: true),
        new CommandParameter("type-path", CommandParameterType.String, "Exact parameter set type path from list-hmi-parameter-set-types", required: true)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        parameterSets.ReadAsync(args.GetString("hmi-name"), args.GetString("type-path"));
}
