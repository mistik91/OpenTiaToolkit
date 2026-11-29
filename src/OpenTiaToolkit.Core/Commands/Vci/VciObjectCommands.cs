using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Models;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Vci;

internal static class VciObjectCommandSupport
{
    internal static CommandSchema Schema(string description, params CommandParameter[] additionalParameters) =>
        new CommandSchema(description, new[]
        {
            new CommandParameter("workspace-name", CommandParameterType.String, "Exact VCI workspace name", true),
            new CommandParameter("object-kind", CommandParameterType.String, "unified-screen, unified-tag-table, unified-library-udt, named-value-type, or plc-user-alarm-text-list", true),
            new CommandParameter("hmi-name", CommandParameterType.String, "Exact Unified HMI software name for a Unified object"),
            new CommandParameter("screen-path", CommandParameterType.String, "Exact Unified screen path including any screen groups"),
            new CommandParameter("table-path", CommandParameterType.String, "Exact Unified tag table path including any table groups"),
            new CommandParameter("plc-name", CommandParameterType.String, "Exact PLC software name for a PLC object"),
            new CommandParameter("unit-name", CommandParameterType.String, "Exact software unit, required for Named Value Types and optional for alarm text lists"),
            new CommandParameter("document-path", CommandParameterType.String, "Exact Named Value Type document path with its .nvt extension and any PLC type groups"),
            new CommandParameter("text-list-name", CommandParameterType.String, "Exact PLC user alarm text list name"),
            new CommandParameter("library-type-path", CommandParameterType.String, "Exact Unified HMI UDT path relative to the project library Types folder, including any subfolders")
        }.Concat(additionalParameters).ToArray());

    internal static VciObjectTarget Target(CommandArgs args) => new VciObjectTarget
    {
        ObjectKind = VciCommandSupport.Required(args, "object-kind"),
        HmiName = VciCommandSupport.Optional(args, "hmi-name"),
        ScreenPath = VciCommandSupport.Optional(args, "screen-path"),
        TablePath = VciCommandSupport.Optional(args, "table-path"),
        PlcName = VciCommandSupport.Optional(args, "plc-name"),
        UnitName = VciCommandSupport.Optional(args, "unit-name"),
        DocumentPath = VciCommandSupport.Optional(args, "document-path"),
        TextListName = VciCommandSupport.Optional(args, "text-list-name"),
        LibraryTypePath = VciCommandSupport.Optional(args, "library-type-path")
    };
}

public sealed class GetVciObjectCapabilitiesCommand : IContextualCommand
{
    private readonly IVciService _service;
    public GetVciObjectCapabilitiesCommand(IVciService service) => _service = service;
    public string Name => "get-vci-object-capabilities";
    public string Description => "Checks formats and mapping for an exact VCI object in the active Portal release and workspace";
    public CommandSchema Schema => VciObjectCommandSupport.Schema(Description);
    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) => ExecuteAsync(args, logger, CommandExecutionContext.None);

    public async Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context)
    {
        try
        {
            context.StartCommand(Name, "Checking VCI object capabilities.");
            var result = await _service.GetObjectCapabilitiesAsync(VciCommandSupport.Required(args, "workspace-name"), VciObjectCommandSupport.Target(args));
            var message = result.UnavailableReason ?? $"Found {result.FileFormats.Count} VCI format(s).";
            context.CompleteCommand(Name, message);
            return CommandResult.CreateSuccess(result, message);
        }
        catch (Exception ex) { return VciCommandSupport.Failure("Checking VCI object capabilities", ex, logger); }
    }
}

public sealed class ExportVciObjectCommand : IContextualCommand
{
    private readonly IVciService _service;
    public ExportVciObjectCommand(IVciService service) => _service = service;
    public string Name => "export-vci-object";
    public string Description => "Exports and maps an exact VCI object into a dedicated package directory on supported Portal releases";
    public CommandSchema Schema => VciObjectCommandSupport.Schema(Description,
        new CommandParameter("relative-directory", CommandParameterType.String, "New or empty package subdirectory relative to the workspace root", true),
        new CommandParameter("file-name", CommandParameterType.String, "Optional file name for the package, including .nvt for a Named Value Type"),
        new CommandParameter("file-format", CommandParameterType.String, "Exact format returned by get-vci-object-capabilities", true),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorizes the export and creation of the VCI mapping", true));
    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) => ExecuteAsync(args, logger, CommandExecutionContext.None);

    public async Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context)
    {
        try
        {
            context.StartCommand(Name, "Exporting a VCI object package.");
            if (!args.GetBool("confirm"))
                return CommandResult.CreateFailure("Export and mapping creation require confirm=true.");
            var result = await _service.ExportObjectAsync(
                VciCommandSupport.Required(args, "workspace-name"), VciObjectCommandSupport.Target(args),
                VciCommandSupport.Required(args, "relative-directory"), VciCommandSupport.Optional(args, "file-name"),
                VciCommandSupport.Required(args, "file-format"), args.RequireResolvedFileAccess);
            var message = $"Exported and mapped '{result.Mapping.ObjectName}' with {result.Files.Count} package file(s).";
            context.CompleteCommand(Name, message);
            return CommandResult.CreateSuccess(result, message);
        }
        catch (Exception ex) { return VciCommandSupport.Failure("Exporting VCI object", ex, logger); }
    }
}

public sealed class ConnectVciObjectCommand : IContextualCommand
{
    private readonly IVciService _service;
    public ConnectVciObjectCommand(IVciService service) => _service = service;
    public string Name => "connect-vci-object";
    public string Description => "Maps an existing SimaticSD Unified screen or project-library HMI UDT package that matches the project";
    public CommandSchema Schema => VciObjectCommandSupport.Schema(Description,
        new CommandParameter("relative-directory", CommandParameterType.String, "Existing package directory relative to the VCI workspace root, or . for the root", true),
        new CommandParameter("file-name", CommandParameterType.String, "Package base name without .screen.hmi.yml or .def.hmi.yml", true),
        new CommandParameter("file-format", CommandParameterType.String, "Exact format returned by get-vci-object-capabilities (SimaticSD)", true),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorizes creation of the VCI mapping", true));
    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) => ExecuteAsync(args, logger, CommandExecutionContext.None);

    public async Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context)
    {
        try
        {
            context.StartCommand(Name, "Connecting an existing VCI object package.");
            if (!args.GetBool("confirm"))
                return CommandResult.CreateFailure("Connecting an existing package requires confirm=true.");
            var result = await _service.ConnectObjectAsync(
                VciCommandSupport.Required(args, "workspace-name"), VciObjectCommandSupport.Target(args),
                VciCommandSupport.Required(args, "relative-directory"), VciCommandSupport.Required(args, "file-name"),
                VciCommandSupport.Required(args, "file-format"), args.RequireResolvedFileAccess);
            var message = $"Connected '{result.Mapping.ObjectName}' with an Equal VCI mapping.";
            context.CompleteCommand(Name, message);
            return CommandResult.CreateSuccess(result, message);
        }
        catch (Exception ex) { return VciCommandSupport.Failure("Connecting VCI object", ex, logger); }
    }
}

public sealed class SyncVciObjectCommand : IContextualCommand
{
    private readonly IVciService _service;
    public SyncVciObjectCommand(IVciService service) => _service = service;
    public string Name => "sync-vci-object";
    public string Description => "Previews and verifies V21.1 VCI object imports and refreshes existing Unified screen packages";
    public CommandSchema Schema => VciObjectCommandSupport.Schema(Description,
        new CommandParameter("direction", CommandParameterType.String, "workspace-to-project, or project-to-workspace for an existing Unified screen package", true),
        new CommandParameter("mapping-path", CommandParameterType.String, "Exact workspace-relative .s7tl mapping file for an existing PLC user alarm text list"),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Preview changes and report a state-bound hash", defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Hash returned by the reviewed dry run"),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorize applying the reviewed changes", defaultValue: false));
    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) => ExecuteAsync(args, logger, CommandExecutionContext.None);

    public async Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context)
    {
        try
        {
            context.StartCommand(Name, "Checking VCI object synchronization.");
            var direction = VciCommandSupport.Direction(args);
            var dryRun = args.GetBool("dry-run", true);
            var previewHash = VciCommandSupport.Optional(args, "preview-sha256");
            if (!dryRun && (!args.GetBool("confirm") || previewHash == null))
                throw new ArgumentException("Apply requires confirm=true and preview-sha256 from a reviewed dry run.");
            var name = VciCommandSupport.Required(args, "workspace-name");
            var target = VciObjectCommandSupport.Target(args);
            var mappingPath = VciCommandSupport.Optional(args, "mapping-path");
            if (string.Equals(target.ObjectKind, "named-value-type", StringComparison.OrdinalIgnoreCase))
            {
                if (direction != VciSyncDirection.WorkspaceToProject)
                    throw new ArgumentException("Named Value Types support workspace-to-project sync.");
                if (mappingPath != null) throw new ArgumentException("mapping-path is only valid for a PLC user alarm text list.");
                var document = await _service.SyncNamedValueAsync(name, target, dryRun, previewHash, args.RequireResolvedFileAccess);
                var message = document.Applied ? "Synchronized and independently verified the Named Value Type."
                    : document.Verified ? "The source and project Named Value Type already match."
                    : $"Previewed {document.Changes.Count} Named Value Type change(s).";
                context.CompleteCommand(Name, message);
                return CommandResult.CreateSuccess(document, message);
            }
            var result = await _service.SyncPackageAsync(name, target, mappingPath, dryRun, previewHash, direction, args.RequireResolvedFileAccess);
            var summary = result.DraftVersion != null ? $"Created and verified library draft {result.DraftVersion}."
                : result.Applied ? "Synchronized and independently verified the VCI package."
                : result.Verified ? "The workspace package already matches the project."
                : $"Previewed {result.Changes.Count} changed VCI package file(s).";
            context.CompleteCommand(Name, summary);
            return CommandResult.CreateSuccess(result, summary);
        }
        catch (Exception ex) { return VciCommandSupport.Failure("Synchronizing VCI object", ex, logger); }
    }
}
