using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hmi;

internal sealed class ExportHmiScreenWinCcMlCommand(HmiScreenWinCcMlExchange exchange) : IContextualCommand
{
    public string Name => "export-hmi-screen-winccml";
    public string Description => "Exports one Unified screen and its WinCCML companions using the native V21.1 API";
    public CommandSchema Schema => new(Description, new[]
    {
        new CommandParameter("hmi-name", CommandParameterType.String, "Exact Unified HMI software name", required: true),
        new CommandParameter("screen-path", CommandParameterType.String, "Screen name or path through its groups", required: true),
        new CommandParameter("output-path", CommandParameterType.Path, "New destination directory for the complete package", required: true)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public async Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context)
    {
        try
        {
            return await exchange.ExportAsync(args.GetString("hmi-name"), args.GetString("screen-path"), args.GetString("output-path"),
                args.RequireResolvedFileAccess, context).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CommandResult.CreateFailure(EngineeringFailure.Describe(ex), ex);
        }
    }
}

internal sealed class ImportHmiScreenWinCcMlCommand(HmiScreenWinCcMlExchange exchange) : IContextualCommand
{
    public string Name => "import-hmi-screen-winccml";
    public string Description => "Previews or creates and verifies one new Unified screen from a native WinCCML package";
    public CommandSchema Schema => new(Description, new[]
    {
        new CommandParameter("hmi-name", CommandParameterType.String, "Exact Unified HMI software name", required: true),
        new CommandParameter("input-path", CommandParameterType.Path, "Primary .screen.hmi.yml file beside its companions", required: true),
        new CommandParameter("target-screen-path", CommandParameterType.String, "Existing group path and the exact screen name declared in the YAML", required: true),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Review the package and target without writing to TIA", defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Hash returned by the reviewed dry run"),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorize creation after reviewing the dry run", defaultValue: false)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public async Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context)
    {
        bool dryRun = args.GetBool("dry-run", true);
        if (!dryRun && (!args.GetBool("confirm") || string.IsNullOrWhiteSpace(args.GetString("preview-sha256"))))
            return CommandResult.CreateFailure("Apply requires confirm=true and preview-sha256 from a reviewed dry run.");
        try
        {
            return await exchange.ImportAsync(args.GetString("hmi-name"), args.GetString("target-screen-path"), args.GetString("input-path"),
                dryRun, args.GetString("preview-sha256"), args.RequireResolvedFileAccess, context).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CommandResult.CreateFailure(EngineeringFailure.Describe(ex), ex);
        }
    }
}
