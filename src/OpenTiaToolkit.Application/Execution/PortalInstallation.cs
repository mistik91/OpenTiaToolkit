#if NET48
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace OpenTiaToolkit.Application.Execution;

internal sealed class PortalInstallation
{
    private const string BaseDll = "Siemens.Engineering.Base.dll";
    private static readonly Version ApiVersion = new Version(21, 0, 0, 0);
    private readonly Version _release;
    public string Root { get; }
    public string Release => _release.Minor == 0 ? "V21" : $"V21.{_release.Minor}";
    private string ExecutablePath => Path.Combine(Root, "Bin", "Siemens.Automation.Portal.exe");

    private PortalInstallation(Version release, string root)
    {
        _release = release;
        Root = root;
    }

    public static PortalInstallation[] Discover()
    {
        var installations = new List<PortalInstallation>();
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var openness = machine.OpenSubKey(@"SOFTWARE\Siemens\Automation\Openness");
        foreach (string key in openness?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            if (!Version.TryParse(key, out Version release) || release.Major != 21 || release.Build != -1)
                continue;

            using var api = openness!.OpenSubKey($@"{key}\PublicAPI\21.0.0.0\net48");
            if (api?.GetValue("Siemens.Engineering.Base") is not string path || !File.Exists(path))
                continue;

            DirectoryInfo? root = new FileInfo(path).Directory?.Parent?.Parent?.Parent;
            if (root == null || !string.Equals(path, Path.Combine(root.FullName, "PublicAPI", "V21", "net48", BaseDll),
                StringComparison.OrdinalIgnoreCase))
                continue;

            var candidate = new PortalInstallation(release, root.FullName);
            try
            {
                if (File.Exists(candidate.ExecutablePath) && AssemblyName.GetAssemblyName(path).Version == ApiVersion)
                    installations.Add(candidate);
            }
            catch (Exception ex) when (ex is IOException || ex is BadImageFormatException || ex is UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Skipping Openness registration '{key}': {ex.Message}");
            }
        }
        return installations.OrderByDescending(value => value._release).ToArray();
    }

    public static PortalInstallation Select(string value, PortalInstallation[] installations)
    {
        string normalized = value.Trim().TrimStart('V', 'v');
        if (normalized == "21") normalized = "21.0";
        return installations.FirstOrDefault(item =>
            string.Equals(item._release.ToString(2), normalized, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"TIA Portal release '{value}' has no usable V21 Openness registration.");
    }

    public bool OwnsProcess(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return string.Equals(process.MainModule?.FileName, ExecutablePath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
#endif
