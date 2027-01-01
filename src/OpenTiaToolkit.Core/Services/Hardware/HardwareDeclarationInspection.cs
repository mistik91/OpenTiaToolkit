using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenTiaToolkit.Core.Commands;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

internal sealed class HardwareDeclarationInspection
{
    private readonly List<string> _warnings = new();
    private readonly HashSet<string> _interfaces = new(StringComparer.Ordinal);
    private readonly HashSet<string> _controllers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _owners = new(StringComparer.Ordinal);
    private readonly HashSet<(string Device, int Slot, string File, string Id)> _gsdModules = new();
    private readonly List<(string Device, string Path, string Direction, int Address)> _io = new();
    private readonly List<GsdmlSlotAnalysis.Member> _gsdItems = new();
    private int _modules, _submodules;

    internal static CommandResult Read(CommandArgs args) => new HardwareDeclarationInspection().ReadSource(args,
        args.Has("gsdml-path") ? args.GetString("gsdml-path") : null);

    internal HardwareDeclarationInput Input { get; private set; } = null!;

    internal CommandResult ReadSource(CommandArgs args, string? gsdmlPath = null, string pathKey = "source-path")
    {
        try
        {
            return Inspect(args.GetString(pathKey), args.RequireResolvedFileAccess, gsdmlPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or FormatException or System.Text.Json.JsonException or YamlDotNet.Core.YamlException)
        {
            string reason = ex is InvalidDataException or IOException or UnauthorizedAccessException ? ex.Message :
                "Invalid hardware declaration YAML or companion JSON. Check syntax, duplicate keys and field types.";
            return CommandResult.CreateValidationFailure(reason,
                new { valid = false, nativeValidationPerformed = false, diagnostics = new[] { reason } });
        }
    }

    internal CommandResult Inspect(string path, Action<string, bool>? check, string? gsdmlPath = null)
    {
        var file = TextExchangeFiles.Input(path, ".yml", check);
        var source = TextExchangeFiles.Read(file);
        byte[]? Companion(string extension)
        {
            var name = Path.ChangeExtension(file.FullName, extension);
            check?.Invoke(name, false);
            try { File.GetAttributes(name); }
            catch (FileNotFoundException) { return null; }
            return TextExchangeFiles.Read(TextExchangeFiles.Input(name, ".json", check));
        }

        var companion = Companion(".tia.lock.json");
        var metadata = Companion(".opentia.json");
        var doc = new HardwareDeclarationDocument(source, companion);
        string yamlHash = doc.YamlHash;
        string? lockHash = doc.LockHash;
        object provenance;
        try { provenance = Provenance(metadata, yamlHash, lockHash, doc.DeviceNames, doc.Safety); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or JsonException or FormatException)
        {
            throw new InvalidDataException("Malformed OpenTiaToolkit export manifest.");
        }
        foreach (var key in doc.Root.Children.Keys)
            if (key.ToString() is not ("Devices" or "SimaticSubnets" or "IoSystems"))
                _warnings.Add("Unrecognized top-level section. Review the declaration manually.");

        var devices = Rows(doc.Root, "Devices").Select(device =>
        {
            var id = Required(device, "Name");
            var modules = Modules(device, id, false);
            if (modules.Length == 0) throw new InvalidDataException($"No modules on '{id}'.");
            return new { id, name = doc.Names.TryGetValue(id, out var name) ? name : id, modules };
        }).ToArray();

        var subnets = Rows(doc.Root, "SimaticSubnets").Select(s => new
        {
            name = Required(s, "Name"),
            type = Field(s, "Type"),
            interfaces = Links(s, "Interfaces")
        }).ToArray();
        var systems = Rows(doc.Root, "IoSystems").Select(s =>
        {
            var controllers = Links(s, "ControllerInterfaces");
            var members = Links(s, "DeviceInterfaces");
            if (controllers.Intersect(members).Any())
                throw new InvalidDataException("An interface cannot be both controller and device in the same IO system.");
            var stations = controllers.Select(c => c.Split('/')[0]).Distinct().ToArray();
            _controllers.UnionWith(stations);
            var owner = stations.Length == 1 ? stations[0] : null;
            if (owner == null) _warnings.Add("IO system has ambiguous or missing controller ownership.");
            foreach (var member in members)
            {
                var station = member.Split('/')[0];
                // A shared station can participate in several systems. Never guess which PLC owns its IO.
                if (_owners.TryGetValue(station, out var previous) && previous != owner)
                {
                    _warnings.Add($"Ambiguous controller assignment for '{station}'.");
                    _owners[station] = null;
                }
                else _owners[station] = owner;
            }
            var name = Required(s, "Name");
            var numbers = new HashSet<int>();
            var deviceInterfaces = Rows(s, "DeviceInterfaces").Select(link =>
            {
                var reference = Required(link, "Ref");
                var pnDeviceNumber = PnDeviceNumber(link);
                if (pnDeviceNumber == 0)
                    _warnings.Add($"Unassigned PnDeviceNumber at '{reference}'.");
                else if (pnDeviceNumber.HasValue && !numbers.Add(pnDeviceNumber.Value))
                    _warnings.Add($"Repeated PnDeviceNumber {pnDeviceNumber} in IO system '{name}'.");
                return new { reference, pnDeviceNumber };
            }).ToArray();
            return new { name, controllers, members, deviceInterfaces };
        }).ToArray();

        var ioControllers = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<(string, string, int)>();
        foreach (var io in _io)
        {
            if (io.Address < 0) { _warnings.Add("Unassigned IO addresses."); continue; }
            bool member = _owners.TryGetValue(io.Device, out var owner);
            if (_controllers.Contains(io.Device))
                owner = member ? null : io.Device;
            if (owner == null)
            {
                _warnings.Add("IO addresses without confirmed controller ownership.");
                continue;
            }
            ioControllers[io.Device] = owner;
            if (!used.Add((owner, io.Direction, io.Address)))
                _warnings.Add($"Repeated {io.Direction} {io.Address} at '{io.Path}'.");
        }

        Input = new HardwareDeclarationInput(file.FullName, source, companion, doc, ioControllers);
        var data = CommandArtifactSupport.SerializeJson(new
        {
            valid = true,
            gsdmlAnalysis = gsdmlPath == null ? null : GsdmlSlotAnalysis.Analyze(gsdmlPath, check, _gsdItems),
            nativeValidationPerformed = false,
            sourceSha256 = yamlHash,
            manifestSha256 = metadata == null ? null : PlcWorkflowPrimitives.Hash(metadata),
            lockFile = new { present = companion != null, sha256 = lockHash, entries = doc.Names.Count },
            provenance,
            inventory = new
            {
                devices = devices.Length,
                modules = _modules,
                submodules = _submodules,
                interfaces = _interfaces.Count,
                controllers = _controllers.OrderBy(x => x).ToArray(),
                subnets = subnets.Length,
                ioSystems = systems.Length
            },
            safety = doc.Safety.Report(),
            diagnostics = _warnings.Distinct().ToArray(),
            devices,
            subnets,
            ioSystems = systems
        });
        string count = devices.Length == 1 ? "1 device" : $"{devices.Length} devices";
        return CommandResult.CreateSuccess(data, $"Inspected {count} offline. Native importability is unverified.");
    }

    private object Provenance(byte[]? bytes, string yamlHash, string? lockHash, string[] exported, HardwareDeclarationSafety safety)
    {
        if (bytes == null) return new { status = "absent", deviceCoverage = "unknown" };
        using var json = Json(bytes);
        var root = json.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidDataException("Unsupported export manifest version.");
        if (root.GetProperty("yamlSha256").GetString() != yamlHash || lockHash == null ||
            root.GetProperty("lockSha256").GetString() != lockHash)
        {
            _warnings.Add("Stale export manifest. Source coverage is unknown.");
            return new { status = "stale", deviceCoverage = "unknown" };
        }
        var state = root.GetProperty("nativeState").GetString();
        string[] ArrayOfNames(string key) => root.GetProperty(key).Deserialize<string[]>() ??
            throw new InvalidDataException("Missing export inventory.");
        var inventory = ArrayOfNames("inventory");
        var skipped = HardwareDeclarationPackage.Skipped(inventory, exported);
        if (state is not ("Success" or "PartialSuccess") || inventory.Any(string.IsNullOrWhiteSpace) ||
            !exported.SequenceEqual(ArrayOfNames("exportedDevices")) ||
            !skipped.SequenceEqual(ArrayOfNames("skippedDevices")))
            throw new InvalidDataException("Inconsistent export inventory.");
        string[]? OptionalInventory(string key)
        {
            if (!root.TryGetProperty(key, out _))
            {
                if (root.EnumerateObject().Any(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException($"Invalid casing for {key}.");
                return null;
            }
            var names = ArrayOfNames(key);
            if (names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.Ordinal).Count() != names.Length ||
                names.Except(inventory, StringComparer.Ordinal).Any())
                throw new InvalidDataException($"Inconsistent {key} inventory.");
            return names;
        }
        var drives = OptionalInventory("startdriveDevices");
        if (drives?.Length > 0)
            _warnings.Add("Startdrive configuration is unverified. Read drive telegrams separately in the source project.");
        var knownFailsafeDevices = OptionalInventory("knownFailsafeDevices");
        safety.HasKnownDevices = knownFailsafeDevices?.Length > 0;
        bool complete = state == "Success" && skipped.Length == 0;
        if (!complete) _warnings.Add("Partial source export. Review skipped devices.");
        return new
        {
            status = "matched",
            deviceCoverage = complete ? "complete" : "partial",
            nativeState = state,
            deviceCount = inventory.Length,
            startdriveDevices = drives,
            knownFailsafeDevices,
            skippedDevices = skipped
        };
    }

    private string[] Links(YamlMappingNode node, string key)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return Rows(node, key).Select(link =>
        {
            var id = Required(link, "Ref");
            if (!_interfaces.Contains(id)) throw new InvalidDataException($"Unknown interface reference '{id}'.");
            if (!seen.Add(id)) throw new InvalidDataException($"Duplicate interface reference '{id}' in {key}.");
            return id;
        }).ToArray();
    }

    private static int Number(string value, int minimum)
    {
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) || n < minimum)
            throw new InvalidDataException("Invalid slot or IO address.");
        return n;
    }

    private object[] Modules(YamlMappingNode parent, string path, bool sub)
    {
        var slots = new HashSet<int>();
        return Rows(parent, sub ? "Submodules" : "Modules").Select(m =>
        {
            var id = path + "/" + Required(m, "Name");
            int slot = Number(Required(m, "Slot"), 0);
            if (!slots.Add(slot)) throw new InvalidDataException($"Duplicate slot {slot} under '{path}'.");
            if (sub) _submodules++; else _modules++;
            var type = m.Children.TryGetValue("TypeIdentifier", out var value) ? value as YamlMappingNode : null;
            if (value != null && type == null) throw new InvalidDataException("Invalid module TypeIdentifier.");
            var order = type == null ? null : Field(type, "OrderNumber");
            if (order?.TrimStart().StartsWith("6SL", StringComparison.OrdinalIgnoreCase) == true)
                _warnings.Add($"Possible SINAMICS component at '{id}'. Startdrive configuration is inspection-only.");
            var gsd = type == null ? null : Field(type, "FileName");
            if (order != null && gsd != null)
                throw new InvalidDataException($"Conflicting module types at '{id}'.");
            if (!sub && string.IsNullOrWhiteSpace(order) && string.IsNullOrWhiteSpace(gsd))
                throw new InvalidDataException($"Missing module type at '{id}'.");
            if (gsd != null)
            {
                if (gsd.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || !gsd.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Expected a GSDML filename without a directory.");
                var gsdId = Required(type!, "GsdId");
                var station = path.Split('/')[0];
                var kind = Required(type!, "GsdType");
                _gsdItems.Add(new GsdmlSlotAnalysis.Member(station, id, slot, gsd, gsdId, kind));
                if (kind == "M" && !_gsdModules.Add((station, slot, gsd, gsdId)))
                    _warnings.Add($"Repeated GSDML module at slot {slot} on '{station}'. Check nested and top-level entries.");
                _warnings.Add("GSDML devices require catalog and slot checks. Preinstalled modules can collide.");
            }
            var interfaces = Rows(m, "Interfaces").Select(i =>
            {
                var reference = id + "/" + Required(i, "Name");
                _interfaces.Add(reference);
                if (i.Children.TryGetValue("Parameters", out var parameters))
                {
                    if (parameters is not YamlMappingNode settings) throw new InvalidDataException("Invalid interface parameters.");
                    if (Field(settings, "InterfaceOperatingMode") == "IoController") _controllers.Add(path.Split('/')[0]);
                }
                var addresses = Rows(i, "Addresses").Select(a =>
                {
                    var address = Required(a, "Address");
                    var kind = Required(a, "Type");
                    if (kind.Equals("IPv4", StringComparison.OrdinalIgnoreCase)) CheckAddress(address);
                    else _warnings.Add("Non-IPv4 interface address not validated.");
                    return new { kind, address };
                }).ToArray();
                return new { reference, label = Field(i, "Label"), addresses };
            }).ToArray();
            var addresses = new Dictionary<string, int>();
            if (m.Children.TryGetValue("IoConfiguration", out var io))
            {
                if (io is not YamlMappingNode config) throw new InvalidDataException("Invalid IO configuration.");
                foreach (var key in new[] { "InputAddress", "OutputAddress" })
                {
                    if (!config.Children.ContainsKey(key)) continue;
                    addresses[key] = Number(Required(config, key), -1);
                    _io.Add((path.Split('/')[0], id, key, addresses[key]));
                }
            }
            return (object)new
            {
                name = Field(m, "Name"),
                slot,
                orderNumber = order,
                version = type == null ? null : Field(type, "Version"),
                gsdFile = gsd,
                gsdId = type == null ? null : Field(type, "GsdId"),
                interfaces = interfaces.Length == 0 ? null : interfaces,
                io = addresses.Count == 0 ? null : addresses,
                submodules = m.Children.ContainsKey("Submodules") ? Modules(m, id, true) : null
            };
        }).ToArray();
    }

    private static void CheckAddress(string address)
    {
        var parts = address.Split('/');
        var octets = parts[0].Split('.');
        if (parts.Length > 2 || parts.Length == 2 && Number(parts[1], 0) > 32 || octets.Length != 4 ||
            octets.Any(s => !byte.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
            throw new InvalidDataException("Invalid IPv4 address or prefix.");
    }
}
