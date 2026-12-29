using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace OpenTiaToolkit.Core.Services;

// A file comparison only. Never resolve a YAML filename against the filesystem or use it to authorize import.
internal static class GsdmlSlotAnalysis
{
    internal sealed class Member(string device, string path, int slot, string file, string id, string kind)
    {
        internal string Device { get; } = device;
        internal string Path { get; } = path;
        internal int Slot { get; } = slot;
        internal string File { get; } = file;
        internal string Id { get; } = id;
        internal string Kind { get; } = kind;
    }

    private sealed class Occupant(string id, bool fixedSlot)
    {
        internal string Id { get; } = id;
        internal bool Fixed { get; } = fixedSlot;
    }

    private const int MaxSlots = 16384;
    private static readonly XNamespace Ns = "http://www.profibus.com/GSDML/2003/11/DeviceProfile";

    internal static object Analyze(string path, Action<string, bool>? check, List<Member> items)
    {
        var file = TextExchangeFiles.Input(path, ".xml", check);
        bool Matches(Member m) => string.Equals(m.File, file.Name, StringComparison.OrdinalIgnoreCase);
        var selected = items.GroupBy(m => m.Device).Where(g => g.Any(Matches)).ToArray();
        if (selected.Length == 0)
            throw new InvalidDataException("The selected GSDML filename does not match any declared device.");
        var bytes = TextExchangeFiles.Read(file);
        var profiles = ReadProfiles(bytes);
        var stations = new List<object>();
        var defaults = new Dictionary<string, Dictionary<int, Occupant>>(StringComparer.Ordinal);
        int ruleBudget = MaxSlots, reportBudget = MaxSlots;
        foreach (var station in selected)
        {
            if (station.Any(m => !Matches(m) || m.Kind is not ("DAP" or "M" or "SM")))
                throw new InvalidDataException($"Mixed GSDML files or unsupported module type on '{station.Key}'.");
            var heads = station.Where(m => m.Kind == "DAP").ToArray();
            if (heads.Length != 1 || !profiles.TryGetValue(heads[0].Id, out var profile))
                throw new InvalidDataException($"Missing or ambiguous GSDML device access point for '{station.Key}'.");
            if (!defaults.TryGetValue(heads[0].Id, out var occupied))
            {
                occupied = ReadDefaults(profile, ref ruleBudget);
                defaults.Add(heads[0].Id, occupied);
            }

            // Submodule (SM) positions are relative to their parent, not station slots.
            var requests = station.Where(m => m.Kind == "M").ToLookup(m => m.Slot);
            var positions = occupied.Keys.Union(requests.Select(g => g.Key)).ToArray();
            reportBudget -= positions.Length;
            if (reportBudget < 0) throw new InvalidDataException("GSDML slot analysis limit exceeded.");
            var slots = positions.OrderBy(n => n).Select(slot =>
            {
                occupied.TryGetValue(slot, out var occupant);
                var declared = requests[slot].ToArray();
                var finding = occupant == null ? "noCatalogDefault" :
                    declared.Length == 0 ? "catalogOnly" :
                    declared.All(m => m.Id == occupant.Id) ? "sameModule" : "differentModule";
                return new
                {
                    slot,
                    catalogAttribute = occupant == null ? null : occupant.Fixed ? "FixedInSlots" : "UsedInSlots",
                    catalogModule = occupant?.Id,
                    finding,
                    multipleDeclarations = declared.Length > 1,
                    declarations = declared.Select(m => new { path = m.Path, gsdId = m.Id }).ToArray()
                };
            }).ToArray();
            stations.Add(new { device = station.Key, dapId = heads[0].Id, slots });
        }
        return new
        {
            fileName = file.Name,
            sha256 = PlcWorkflowPrimitives.Hash(bytes),
            otherFiles = items.Where(m => !Matches(m)).Select(m => m.File).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            stations
        };
    }

    private static Dictionary<int, Occupant> ReadDefaults(XElement profile, ref int budget)
    {
        var occupied = new Dictionary<int, Occupant>();
        foreach (var module in profile.Elements(Ns + "UseableModules").Elements(Ns + "ModuleItemRef"))
        {
            var id = Required(module, "ModuleItemTarget");
            if (id.Length > 1024) throw new InvalidDataException("GSDML module ID too long.");
            foreach (var attribute in new[] { "UsedInSlots", "FixedInSlots" })
            {
                if (module.Attribute(attribute) == null) continue;
                foreach (var slot in Slots(Required(module, attribute)))
                {
                    if (--budget < 0) throw new InvalidDataException("GSDML slot analysis limit exceeded.");
                    if (occupied.TryGetValue(slot, out var prior) && prior.Id != id)
                        throw new InvalidDataException($"Conflicting GSDML defaults at slot {slot}.");
                    occupied[slot] = new Occupant(id, attribute == "FixedInSlots" || prior?.Fixed == true);
                }
            }
        }
        return occupied;
    }

    private static Dictionary<string, XElement> ReadProfiles(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = TextExchangeFiles.MaximumInputBytes
            });
            var root = XDocument.Load(reader).Root;
            if (root?.Name != Ns + "ISO15745Profile")
                throw new InvalidDataException("Expected a GSDML device profile.");
            var profiles = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var dap in root.Elements(Ns + "ProfileBody").Elements(Ns + "ApplicationProcess")
                .Elements(Ns + "DeviceAccessPointList").Elements(Ns + "DeviceAccessPointItem"))
            {
                var id = Required(dap, "ID");
                if (profiles.ContainsKey(id)) throw new InvalidDataException("Duplicate GSDML device access point ID.");
                profiles.Add(id, dap);
            }
            return profiles;
        }
        catch (XmlException)
        {
            throw new InvalidDataException("Invalid or unsafe GSDML XML.");
        }
    }

    private static string Required(XElement node, string key) =>
        (string?)node.Attribute(key) is string value && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidDataException($"Missing GSDML {key}.");

    private static IEnumerable<int> Slots(string list)
    {
        // Bound tokenization as well as range expansion, even for long lists of repeated slots.
        if (list.Length > MaxSlots * 16) throw new InvalidDataException("GSDML slot list too long.");
        foreach (var token in list.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var range = token.Split(new[] { ".." }, StringSplitOptions.None);
            if (range.Length > 2 ||
                !ushort.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first) ||
                !ushort.TryParse(range[range.Length - 1], NumberStyles.None, CultureInfo.InvariantCulture, out var last) ||
                last < first)
                throw new InvalidDataException("Invalid GSDML slot range.");
            for (int i = first; i <= last; i++) yield return i;
        }
    }
}
