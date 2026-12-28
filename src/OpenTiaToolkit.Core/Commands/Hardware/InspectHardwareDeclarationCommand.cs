using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;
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
    {
        try
        {
            return Task.FromResult(new HardwareDeclarationInspection().Inspect(args.GetString("source-path"), args.RequireResolvedFileAccess));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or FormatException or System.Text.Json.JsonException or YamlDotNet.Core.YamlException)
        {
            string reason = ex is InvalidDataException or IOException or UnauthorizedAccessException ? ex.Message :
                "Invalid hardware declaration YAML or companion JSON. Check syntax, duplicate keys and field types.";
            return Task.FromResult(CommandResult.CreateFailure(reason,
                new { valid = false, nativeValidationPerformed = false, diagnostics = new[] { reason } }));
        }
    }
}
