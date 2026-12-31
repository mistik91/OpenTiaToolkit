using System;
using System.Collections.Generic;
using System.Linq;
using YamlDotNet.RepresentationModel;

namespace OpenTiaToolkit.Core.Services;

// A structural screen only. Keep the report independent of parameter values and user-supplied key text.
internal sealed class HardwareDeclarationSafety
{
    internal enum Scope { Root, Device, Module, Submodule, ModuleParameters, SubmoduleParameters, Access, Other }

    private readonly List<object> _findings = new();
    private int _failsafe, _modules, _defaults, _unsupported;
    internal bool HasKnownDevices { get; set; }
    internal bool HasFailsafe => HasKnownDevices || _failsafe + _modules != 0;

    // Exact catalog entries for CPU 1511F-1 PN and the F-DI/F-DQ articles from the ET 200SP export.
    // Unknown articles cannot be classified as standard hardware by exclusion.
    internal static bool IsKnownArticle(string? article) => article != null &&
        string.Concat(article.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant() is
        "6ES7136-6BA01-0CA0" or "6ES7136-6DC00-0CA0" or
        "6ES7511-1FK00-0AB0" or "6ES7511-1FK01-0AB0" or "6ES7511-1FK02-0AB0" or "6ES7511-1FL03-0AB0" or
        "6AG1511-1FK01-2AB0" or "6AG1511-1FK02-2AB0" or "6AG1511-1FL03-2AB0";

    internal static bool IsKnownType(string? type) =>
        type?.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase) == true &&
        IsKnownArticle(type.Substring("OrderNumber:".Length).Split('/')[0]);

    internal bool HasUnsupportedProtection => _unsupported != 0;
    internal bool BlocksImport => HasFailsafe || HasUnsupportedProtection;

    internal object Report() => new
    {
        containsFailsafeParameters = _failsafe != 0,
        containsProtectionSettings = _defaults + _unsupported != 0,
        failsafeParameterCount = _failsafe,
        knownFailsafeModuleCount = _modules,
        defaultProtectionCount = _defaults,
        unsupportedProtectionCount = _unsupported,
        blocksImport = BlocksImport,
        findings = _findings,
        findingsTruncated = _failsafe + _modules + _unsupported > _findings.Count
    };

    internal Scope Check(Scope parent, YamlScalarNode key, YamlNode node)
    {
        string name = key.Value!;
        string? value = (node as YamlScalarNode)?.Value;
        void Record(string kind)
        {
            if (_findings.Count < 32)
                _findings.Add(new { kind, line = key.Start.Line });
        }

        if (name == "OrderNumber" && IsKnownArticle(value))
        {
            _modules++;
            Record("knownFailsafeModule");
        }

        var normalized = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (normalized.Contains("FAILSAFE") || normalized.Contains("SAFETY") || normalized.Contains("PROFISAFE") ||
            normalized.StartsWith("FDESTINATIONADDRESS", StringComparison.Ordinal) ||
            normalized.StartsWith("FSOURCEADDRESS", StringComparison.Ordinal) ||
            normalized.StartsWith("FMONITORINGTIME", StringComparison.Ordinal) ||
            normalized is "FADDRESS" or "FDESTADD" or "FDESTADDRESS" or "FSOURADD" or "FSOURCEADD" or "FWDTIME" or
                "FIPARCRC" or "FPARCRC" or "FSIL" or "FCRCLENGTH" or "FBLOCKID" or "FPARVERSION" ||
            name.TrimStart().StartsWith("F_", StringComparison.OrdinalIgnoreCase) ||
            name.TrimStart().StartsWith("F-", StringComparison.OrdinalIgnoreCase))
        {
            _failsafe++;
            Record("failsafeParameter");
        }

        if (normalized.Contains("PROTECT") || normalized.Contains("SECRET") || normalized.Contains("PASSWORD") ||
            normalized.Contains("ACCESSCONTROL") || normalized.Contains("AUTHENTICATION") ||
            normalized.Contains("AUTHORIZATION") || normalized.Contains("PASSPHRASE") || normalized.Contains("ACCESSRIGHTS") ||
            normalized.Contains("ACCESSLEVEL") || normalized.Contains("CREDENTIAL") || normalized.Contains("CERTIFICATE") ||
            normalized.Contains("SECURITY") || normalized.Contains("PRIVATEKEY") || normalized.Contains("DISPLAYWRITEACCESS"))
        {
            // AccessLevel is checked as part of the complete AccessProtection mapping.
            if (parent == Scope.Access && name == "AccessLevel") return Scope.Other;
            bool observedDefault = (parent, name) switch
            {
                (Scope.Module, "AccessProtection") => node is YamlMappingNode access && access.Children.Count == 1 &&
                    access.Children.TryGetValue("AccessLevel", out var level) && level is YamlScalarNode { Value: "NoAccess" },
                (Scope.ModuleParameters, "MasterSecretConfiguration") => value == "WithoutPassword",
                (Scope.ModuleParameters, "ProtectionIntervalForSummarizeOfSecurityEvents") => value == "20",
                (Scope.ModuleParameters, "ProtectionLevel") => value == "4",
                (Scope.ModuleParameters, "ProtectionSummarizeSecurityEventsOnHighLoad") => value == "True",
                (Scope.ModuleParameters, "ProtectionUnitForSummarizeOfSecurityEvents") => value == "2",
                (Scope.SubmoduleParameters, "DisplayProtection") => value == "False",
                (Scope.SubmoduleParameters, "DisplayWriteAccess") => value == "True",
                _ => false
            };
            if (observedDefault) _defaults++;
            else
            {
                _unsupported++;
                Record("unsupportedProtection");
            }
        }

        return (parent, name, node) switch
        {
            (Scope.Root, "Devices", YamlSequenceNode) => Scope.Device,
            (Scope.Device, "Modules", YamlSequenceNode) => Scope.Module,
            (Scope.Module, "Submodules", YamlSequenceNode) => Scope.Submodule,
            (Scope.Module, "AccessProtection", YamlMappingNode) => Scope.Access,
            (Scope.Module, "Parameters", YamlMappingNode) => Scope.ModuleParameters,
            (Scope.Submodule, "Parameters", YamlMappingNode) => Scope.SubmoduleParameters,
            _ => Scope.Other
        };
    }
}
