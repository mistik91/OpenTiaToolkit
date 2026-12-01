#if OPENTIA_NATIVE_V211
using System;
using System.Collections.Generic;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;

namespace OpenTiaToolkit.Core.Services;

internal sealed class UnifiedHmiEngineeringTarget(Device device, DeviceItem item, HmiSoftware software, string path)
{
    public Device Device { get; } = device;
    public DeviceItem Item { get; } = item;
    public HmiSoftware Software { get; } = software;
    public string Path { get; } = path;

    public static UnifiedHmiEngineeringTarget Resolve(ProjectBase project, string selector)
    {
        if (string.IsNullOrWhiteSpace(selector)) throw new ArgumentException("Supply hmi-name from list-hmis.");
        string normalized = selector.Replace('\\', '/');
        int separator = normalized.IndexOf('/');
        var matches = ProjectDeviceEnumerator.EnumerateDevices(project)
            .Where(device => separator < 0 || device.Name == normalized.Substring(0, separator))
            .SelectMany(device => Enumerate(device, device.DeviceItems, device.Name))
            .Where(target => separator >= 0 ? target.Path == normalized : target.Software.Name == normalized)
            .Take(2).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new ArgumentException($"Unified HMI '{selector}' was not found. Use its exact name or path from list-hmis."),
            _ => throw new ArgumentException($"Unified HMI name '{selector}' is ambiguous. Use its exact path from list-hmis.")
        };
    }

    private static IEnumerable<UnifiedHmiEngineeringTarget> Enumerate(Device device, IEnumerable<DeviceItem> items, string prefix)
    {
        foreach (var item in items)
        {
            string path = prefix + "/" + item.Name;
            if (item.GetService<SoftwareContainer>()?.Software is HmiSoftware software)
                yield return new UnifiedHmiEngineeringTarget(device, item, software, path);
            foreach (var child in Enumerate(device, item.DeviceItems, path))
                yield return child;
        }
    }
}
#endif
