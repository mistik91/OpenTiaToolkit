using OpenTiaToolkit.Core.Commands;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

internal static class HardwareCompatibility
{
    internal static CommandResult Run(CommandArgs args)
    {
        var reader = new HardwareDeclarationInspection();
        var result = reader.ReadSource(args);
        if (!result.Success) return result;
        var source = (JsonElement)result.Data!;
        var doc = reader.Input.Document;
        var provenance = source.GetProperty("provenance");
        HashSet<string> Names(string key) => provenance.TryGetProperty(key, out var names)
            ? new HashSet<string>(names.EnumerateArray().Select(x => x.GetString()!), StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        var drives = Names("startdriveDevices");
        var failsafe = Names("knownFailsafeDevices");
        var skipped = provenance.TryGetProperty("skippedDevices", out var omitted)
            ? omitted.EnumerateArray().Select(x => x.GetString()!).ToArray() : Array.Empty<string>();
        var blockers = new HashSet<string>(reader.Input.Check(source, standaloneReport: true), StringComparer.Ordinal);

        var routes = new Dictionary<string, int>(StringComparer.Ordinal);
        var devices = new List<object>();
        void Add(string name, YamlMappingNode? device)
        {
            var reasons = new List<string>();
            var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool drive = drives.Contains(name);
            bool knownRejected = false;
            bool misplacedHead = false;
            bool mpSt = false;
            string? spInputSlot = null;
            string? referenceHead = null;
            bool provisioningCpu = false;
            var safety = new HardwareDeclarationSafety { HasKnownDevices = failsafe.Contains(name) };
            if (device == null) reasons.Add("omittedFromDeclaration");
            else
            {
                Screen(device, HardwareDeclarationSafety.Scope.Device, safety);
                foreach (var (module, topLevel) in Modules(device, "Modules"))
                {
                    if (!module.Children.TryGetValue("TypeIdentifier", out var node) || node is not YamlMappingNode type) continue;
                    if (Field(type, "FileName") is string file) profiles.Add(file);
                    var article = Field(type, "OrderNumber");
                    if (article == null) continue;
                    drive |= article.TrimStart().StartsWith("6SL", StringComparison.OrdinalIgnoreCase);
                    string? version = Field(type, "Version");
                    // The proxy-free mixed project lost this F-CPU during HF1 export.
                    if (article.Replace(" ", "").Equals("6ES7514-2SN03-0AB0", StringComparison.OrdinalIgnoreCase))
                    {
                        safety.HasKnownDevices = true;
                        blockers.Add("The CPU 1514SP F-2 PN requires independent safety review.");
                    }
                    var part = article.Replace(" ", "").ToUpperInvariant();
                    knownRejected |= RejectedOnHotfix1(part, version);
                    if (topLevel)
                    {
                        var slot = Field(module, "Slot");
                        // Match the exact failed ET 200MP ST probes, independent of module order.
                        if (part == "6ES7155-5AA01-0AB0" && version == "V4.1")
                        {
                            misplacedHead |= slot == "0";
                            mpSt |= slot == "1";
                        }
                        if (part == "6ES7131-6BF01-0BA0" && version == "V0.0" && slot is "2" or "6")
                            spInputSlot = slot;
                        referenceHead ??= ReferenceHead(part, version, slot);
                        provisioningCpu |= slot == "1" && article == PlcCredentialPair.Article && version == PlcCredentialPair.Version;
                    }
                }
            }

            if (safety.HasFailsafe) reasons.Add("failsafe");
            if (safety.HasUnsupportedProtection) reasons.Add("protected");
            if (drive) reasons.Add(drives.Contains(name) ? "startdrive" : "possibleSinamics");
            if (profiles.Count != 0) reasons.Add("gsdml");
            if (knownRejected)
            {
                reasons.Add("rejectedOnV211Hotfix1");
                blockers.Add("The native V21.1 Hotfix 1 importer rejected a tested article and firmware combination.");
            }
            bool mixedLayout = mpSt && spInputSlot != null;
            if (misplacedHead || mixedLayout)
            {
                reasons.Add("rejectedLayoutOnV211Hotfix1");
                blockers.Add(misplacedHead
                    ? $"Layout matches a V21.1 Hotfix 1 rejection. ET 200MP ST head in slot 0 on '{name}'."
                    : $"Layout matches a V21.1 Hotfix 1 rejection. ET 200SP input in ET 200MP ST slot {spInputSlot} on '{name}'.");
            }
            var route = safety.BlocksImport ? "preserveAndReview" :
                drive ? "driveReview" :
                device == null || knownRejected || misplacedHead || mixedLayout ? "manualReview" :
                profiles.Count != 0 ? "gsdLayoutReview" :
                referenceHead != null ? "nativePreviewReview" : "catalogReview";
            routes.TryGetValue(route, out int count);
            routes[route] = count + 1;
            devices.Add(new
            {
                name,
                id = device == null ? null : Required(device, "Name"),
                declared = device != null,
                route,
                reasons,
                gsdFiles = profiles.OrderBy(s => s, StringComparer.Ordinal).ToArray(),
                referenceHead,
                matchesProvisioningCpu = provisioningCpu
            });
        }

        foreach (var device in Rows(doc.Root, "Devices"))
            Add(doc.ProjectName(Required(device, "Name")), device);
        foreach (var name in skipped.OrderBy(n => n, StringComparer.Ordinal)) Add(name, null);

        var next = blockers.Count != 0 ? "inspectionOnly" :
            provenance.GetProperty("deviceCoverage").GetString() == "complete" ? "reviewNativePreview" : "reviewSourceCoverage";
        return CommandResult.CreateSuccess(CommandArtifactSupport.SerializeJson(new
        {
            nativeValidationPerformed = false,
            catalogChecked = false,
            sourceSha256 = doc.YamlHash,
            inventory = source.GetProperty("inventory"),
            provenance,
            inspectionSafety = source.GetProperty("safety"),
            nextStep = next,
            blockers = blockers.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            routes,
            devices
        }), $"Screened {doc.DeviceIds.Length} declared and {skipped.Length} skipped devices offline. Next step: {next}. No import approval.");
    }

    private static void Screen(YamlNode node, HardwareDeclarationSafety.Scope scope, HardwareDeclarationSafety safety)
    {
        if (node is YamlSequenceNode rows)
            foreach (var row in rows.Children) Screen(row, scope, safety);
        if (node is YamlMappingNode map)
            foreach (var pair in map.Children)
                Screen(pair.Value, safety.Check(scope, (YamlScalarNode)pair.Key, pair.Value), safety);
    }

    private static IEnumerable<(YamlMappingNode Module, bool TopLevel)> Modules(YamlMappingNode parent, string key)
    {
        foreach (var module in Rows(parent, key))
        {
            yield return (module, key == "Modules");
            foreach (var child in Modules(module, "Submodules")) yield return child;
        }
    }

    // A reference head identifies a previous fixture, not every possible station layout.
    private static string? ReferenceHead(string article, string? version, string? slot) => (article, version, slot) switch
    {
        ("6ES7511-1AK02-0AB0", "V2.9", "1") => "CPU 1511-1 PN",
        ("6ES7515-2AM02-0AB0", "V2.9", "1") => "CPU 1515-2 PN",
        ("6ES7155-5AA01-0AB0", "V4.1", "1") or ("6ES7155-5AA00-0AC0", "V4.4", "1") => "ET 200MP",
        ("6ES7155-6AU02-0BN0", "V6.4", "0") or ("6ES7155-6AU01-0BN0", "V4.2", "0") => "ET 200SP",
        _ => null
    };

    // Only the exact negative probes in HARDWARE_AUTOMATION.md. No inference for other firmware.
    private static bool RejectedOnHotfix1(string article, string? version) =>
        (article, version) is
            ("6ES7157-1AB00-0AB0" or "6ES7157-1MA00-0AB0", "V1.0") or
            ("6ES7141-6BF00-0AB0", "V7.0") or ("6ES7141-6BH00-0BB0", "V6.0") or
            ("6ES7141-7BH00-0BB0", "V2.0") or ("6ES7151-3AA23-0AB0", "V7.0");
}
