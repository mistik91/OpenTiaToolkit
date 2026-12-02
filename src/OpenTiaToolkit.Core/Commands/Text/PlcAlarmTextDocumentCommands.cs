using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Text;

internal abstract class PlcAlarmTextDocumentCommand(PlcAlarmTextExchange exchange, bool import) : IContextualCommand
{
    public abstract string Name { get; }
    public string Description => Schema.Description;
    public abstract CommandSchema Schema { get; }

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        exchange.ExecuteAsync(args, context, import);

    protected static CommandParameter Plc() => new("plc-name", CommandParameterType.String, "Exact PLC software name", required: true);
    protected static CommandParameter Unit() => new("unit-name", CommandParameterType.String, "Exact software unit name. Omit for a PLC root list");
    protected static CommandParameter List() => new("text-list-name", CommandParameterType.String, "Exact PLC user alarm text-list name", required: true);
}

internal sealed class ExportPlcAlarmTextListCommand(PlcAlarmTextExchange exchange) : PlcAlarmTextDocumentCommand(exchange, false)
{
    public override string Name => "export-plc-alarm-text-list";

    public override CommandSchema Schema => new("Exports a standalone Siemens PLC user alarm text document with the native V21.1 API", new[]
    {
        Plc(), Unit(), List(),
        new CommandParameter("output-path", CommandParameterType.Path, "New .s7tl output file", required: true),
        new CommandParameter("cultures", CommandParameterType.StringArray, "Active cultures to export. Defaults to all cultures")
    });
}

internal sealed class ImportPlcAlarmTextListCommand(PlcAlarmTextExchange exchange) : PlcAlarmTextDocumentCommand(exchange, true)
{
    public override string Name => "import-plc-alarm-text-list";

    public override CommandSchema Schema => new("Previews or applies one standalone Siemens PLC user alarm text document", new[]
    {
        Plc(), Unit(), List(),
        new CommandParameter("input-path", CommandParameterType.Path, "Siemens .s7tl document declaring the exact list name", required: true),
        new CommandParameter("mode", CommandParameterType.String, "create or update-translations", defaultValue: "create"),
        new CommandParameter("base-hash", CommandParameterType.String, "Destination baseHash from the preview for a translation update"),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Review the document and target without writing to TIA", defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Hash returned by the reviewed dry run"),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorize the reviewed import", defaultValue: false)
    });
}
