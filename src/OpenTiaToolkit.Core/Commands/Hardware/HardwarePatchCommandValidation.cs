using OpenTiaToolkit.Core.Models;
using OpenTiaToolkit.Core.Services.Hardware;
using OpenTiaToolkit.Core.Services.Hardware.Patching;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace OpenTiaToolkit.Core.Commands.Hardware
{
    internal static class HardwarePatchCommandValidation
    {
        // A generic patch accepts fields for many different operations. Reject ignored
        // settings on a layout so callers cannot mistake them for restored configuration.
        private static readonly HashSet<string> LayoutFields = new(StringComparer.OrdinalIgnoreCase)
            { "op", "deviceName", "itemName", "typeIdentifier", "gsdSlots" };
        private static readonly HashSet<string> SlotFields = new(StringComparer.OrdinalIgnoreCase)
            { "slot", "action", "expectedModule", "module", "submodule", "ioType", "lengthBits", "startAddress" };

        internal static void CheckGsdFields(JsonElement operations)
        {
            foreach (var operation in operations.EnumerateArray())
            {
                if (operation.ValueKind != JsonValueKind.Object || !operation.EnumerateObject().Any(p =>
                    p.Name.Equals("op", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String &&
                    HardwarePatchRules.NormalizeOperation(p.Value.GetString()!) == "create-gsd-layout")) continue;

                CheckFields(operation, LayoutFields);
                foreach (var property in operation.EnumerateObject())
                {
                    if (!property.Name.Equals("gsdSlots", StringComparison.OrdinalIgnoreCase) ||
                        property.Value.ValueKind != JsonValueKind.Array) continue;
                    foreach (var slot in property.Value.EnumerateArray())
                        if (slot.ValueKind == JsonValueKind.Object) CheckFields(slot, SlotFields);
                }
            }

            static void CheckFields(JsonElement obj, HashSet<string> allowed)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in obj.EnumerateObject())
                    if (!allowed.Contains(field.Name) || !seen.Add(field.Name))
                        throw new ArgumentException($"Unsupported or repeated create-gsd-layout field '{field.Name}'.");
            }
        }

        public static bool TryValidate(
            CommandArgs args,
            bool dryRun,
            out IReadOnlyList<HardwarePatchOperation> operations,
            out CommandResult? failure)
        {
            operations = HardwareCommandSupport.RequireOperations(args);
            var issues = HardwarePatchStructuralValidator.Validate(operations);
            if (issues.Count == 0)
            {
                if (operations.Any(op => HardwarePatchRules.NormalizeOperation(op.Op) == "create-gsd-layout")
                    && (!args.GetBool("confirm-destructive") || (!dryRun && !args.GetBool("confirm"))))
                {
                    failure = CommandResult.CreateFailure(
                        "create-gsd-layout requires confirm-destructive=true for preview and apply. Apply also requires confirm=true.");
                    return false;
                }
                failure = null;
                return true;
            }

            var blocked = HardwarePatchStructuralValidator.CreateBlockedResult(
                operations,
                dryRun,
                args.Has("transaction-description") ? args.GetString("transaction-description") : null,
                issues);
            failure = CommandResult.CreateFailure(blocked.SafetyMessage!, blocked);
            return false;
        }
    }
}
