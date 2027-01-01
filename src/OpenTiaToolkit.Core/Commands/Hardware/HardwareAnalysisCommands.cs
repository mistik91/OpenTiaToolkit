using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Services;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hardware;

internal sealed class CompareHardwareDeclarationCommand : ICommand
{
    public string Name => "compare-hardware-declaration";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Compare two hardware declarations offline, including IO, networks, lock names and export coverage. No live verification.", new[]
    {
        new CommandParameter("source-path", CommandParameterType.Path, "Baseline .yml or .hwl.yml file", required: true),
        new CommandParameter("comparison-path", CommandParameterType.Path, "Candidate .yml or .hwl.yml file", required: true)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        Task.FromResult(HardwareDeclarationComparison.Run(args));
}

internal sealed class AnalyzeHardwareCompatibilityCommand : ICommand
{
    public string Name => "analyze-hardware-compatibility";
    public string Description => Schema.Description;
    public CommandSchema Schema => new("Screen a hardware declaration offline for import blockers and suggested workflows for declared and skipped devices. No catalog lookup or approval.", new[]
    {
        new CommandParameter("source-path", CommandParameterType.Path, "Exact .yml or .hwl.yml file with any original companions", required: true)
    });

    public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger) =>
        Task.FromResult(HardwareCompatibility.Run(args));
}
