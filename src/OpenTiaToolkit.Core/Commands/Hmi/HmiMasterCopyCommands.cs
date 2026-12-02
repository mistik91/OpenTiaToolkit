using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Core.Commands.Hmi;

internal abstract class HmiMasterCopyCommand(HmiMasterCopies copies, HmiMasterCopyOperation operation) : IContextualCommand
{
    public abstract string Name { get; }
    public abstract string Description { get; }
    protected abstract CommandParameter[] Parameters { get; }

    public CommandSchema Schema => new(Description, Parameters.Concat(new[]
    {
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Review the source and destination without writing to TIA", defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Hash returned by the reviewed dry run"),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorize the reviewed copy", defaultValue: false)
    }).ToArray());

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        copies.RunAsync(operation, args, context);

    protected static CommandParameter HmiName() =>
        new("hmi-name", CommandParameterType.String, "Exact Unified HMI software name or device path from list-hmis. Omit for a project graphic");

    protected static CommandParameter ObjectKind() =>
        new("object-kind", CommandParameterType.String,
            "One of screen, screen-group, tag, tag-table, tag-table-group, parameter-set-type, parameter-set-type-group, script-module, script-function, scheduled-task, text-list, graphic-list, system-text-list, project-graphic",
            required: true);

    protected static CommandParameter LibraryScope() =>
        new("library-scope", CommandParameterType.String, "Select the project or global library", defaultValue: "project");

    protected static CommandParameter GlobalLibrary() =>
        new("global-library", CommandParameterType.String, "Name or path of the exact open global library");
}

internal sealed class CreateHmiMasterCopyCommand(HmiMasterCopies copies)
    : HmiMasterCopyCommand(copies, HmiMasterCopyOperation.Capture)
{
    public override string Name => "create-hmi-master-copy";
    public override string Description => "Captures one Unified HMI object into a TIA project or writable user global library";
    protected override CommandParameter[] Parameters => new[]
    {
        HmiName(), ObjectKind(),
        new CommandParameter("source-path", CommandParameterType.String, "Exact path through existing groups or the parent table or script module", required: true),
        LibraryScope(), GlobalLibrary(),
        new CommandParameter("folder-path", CommandParameterType.String, "Existing destination folder path under Master copies"),
        new CommandParameter("master-copy-name", CommandParameterType.String, "Name of the new library entry. Defaults to the name of its source object")
    };
}

internal sealed class CopyHmiFromMasterCopyCommand(HmiMasterCopies copies)
    : HmiMasterCopyCommand(copies, HmiMasterCopyOperation.Instantiate)
{
    public override string Name => "copy-hmi-from-master-copy";
    public override string Description => "Instantiates a supported Unified HMI master copy in an exact engineering collection";
    protected override CommandParameter[] Parameters => new[]
    {
        LibraryScope(), GlobalLibrary(),
        new CommandParameter("master-copy-path", CommandParameterType.String, "Exact entry path from list-master-copies", required: true),
        HmiName(), ObjectKind(),
        new CommandParameter("target-parent-path", CommandParameterType.String, "Existing group path, tag table or script module for the copied object"),
        new CommandParameter("expected-tag-bindings", CommandParameterType.ObjectArray, "Expected referenced tags as objects with path, connection and address")
    };
}

internal sealed class CopyLibraryMasterCopyCommand(HmiMasterCopies copies)
    : HmiMasterCopyCommand(copies, HmiMasterCopyOperation.CopyLibrary)
{
    public override string Name => "copy-library-master-copy";
    public override string Description => "Copies and verifies a master-copy entry between TIA project and open user global libraries";
    protected override CommandParameter[] Parameters => new[]
    {
        new CommandParameter("source-library-scope", CommandParameterType.String, "Select the project or global source library", defaultValue: "project"),
        new CommandParameter("source-global-library", CommandParameterType.String, "Exact name or path of the open global source library"),
        new CommandParameter("master-copy-path", CommandParameterType.String, "Exact source entry path from list-master-copies", required: true),
        new CommandParameter("target-library-scope", CommandParameterType.String, "Select the project or global destination library", defaultValue: "project"),
        new CommandParameter("target-global-library", CommandParameterType.String, "Exact name or path of the open writable global destination library"),
        new CommandParameter("target-folder-path", CommandParameterType.String, "Existing destination folder path under Master copies"),
        new CommandParameter("target-master-copy-name", CommandParameterType.String, "New library entry name. Defaults to the source entry name")
    };
}
