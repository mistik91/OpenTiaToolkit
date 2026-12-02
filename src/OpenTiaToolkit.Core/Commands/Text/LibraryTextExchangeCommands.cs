using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Text;

internal abstract class LibraryTextExchangeCommand(LibraryTextExchange exchange, bool import) : IContextualCommand
{
    public abstract string Name { get; }
    public string Description => Schema.Description;
    public abstract CommandSchema Schema { get; }

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        ExecuteAsync(args, logger, CommandExecutionContext.None);

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context) =>
        exchange.ExecuteAsync(args, context, import);

    protected static CommandParameter Scope() => new("library-scope", CommandParameterType.String, "Project or global library", defaultValue: "project");
    protected static CommandParameter Global() => new("global-library", CommandParameterType.String, "Name or path of the exact open user global library");
    protected static CommandParameter Kind() => new("object-kind", CommandParameterType.String, "Type or master-copy", required: true);
    protected static CommandParameter Path() => new("object-path", CommandParameterType.String, "Exact path relative to Types or Master copies", required: true);
}

internal sealed class ExportLibraryTextsCommand(LibraryTextExchange exchange) : LibraryTextExchangeCommand(exchange, false)
{
    public override string Name => "export-library-texts";
    public override CommandSchema Schema => new("Exports one native V21.1 library text workbook with its baseline manifest", new[]
    {
        Scope(), Global(), Kind(), Path(),
        new CommandParameter("output-path", CommandParameterType.Path, "New directory for LibraryTexts.xlsx and manifest.json", required: true),
        new CommandParameter("source-culture", CommandParameterType.String, "Exact active source culture", required: true),
        new CommandParameter("target-cultures", CommandParameterType.StringArray, "Exact active target cultures", required: true)
    });
}

internal sealed class ImportLibraryTextsCommand(LibraryTextExchange exchange) : LibraryTextExchangeCommand(exchange, true)
{
    public override string Name => "import-library-texts";
    public override CommandSchema Schema => new("Previews or applies target-language edits from one reviewed Siemens library workbook", new[]
    {
        Scope(), Global(), Kind(), Path(),
        new CommandParameter("manifest-path", CommandParameterType.Path, "Export manifest beside the original LibraryTexts.xlsx", required: true),
        new CommandParameter("input-path", CommandParameterType.Path, "Translated copy of the exact exported .xlsx workbook", required: true),
        new CommandParameter("dry-run", CommandParameterType.Boolean, "Review workbook changes without writing to TIA", defaultValue: true),
        new CommandParameter("preview-sha256", CommandParameterType.String, "Hash returned by the reviewed dry run"),
        new CommandParameter("confirm", CommandParameterType.Boolean, "Authorize the reviewed import", defaultValue: false)
    });
}
