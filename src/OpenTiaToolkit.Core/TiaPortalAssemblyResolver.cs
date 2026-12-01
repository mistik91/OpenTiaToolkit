using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace OpenTiaToolkit.Core
{
    /// <summary>Resolves the Siemens API for one Portal installation per worker process.</summary>
    public static class TiaPortalAssemblyResolver
    {
        private const string BaseAssembly = "Siemens.Engineering.Base.dll";
#if OPENTIA_NATIVE_V211
        internal const string ApiRelease = "V21.1";
        internal const string ProfileName = "tia-v211";
        private const string RegisteredApiVersion = "21.1.0.0";
        private static readonly string[] RegisteredPortalVersions = { "21.1" };
#else
        internal const string ApiRelease = "V21";
        internal const string ProfileName = "tia-v21";
        private const string RegisteredApiVersion = "21.0.0.0";
        private static readonly string[] RegisteredPortalVersions = { "21.0", "21.1" };
#endif

        internal static bool SupportsNativeV211 =>
            ApiRelease == "V21.1" && GetPortalRelease() == new Version(21, 1);
        internal static bool SupportsNativeScreenExchange => SupportsNativeV211;
        private static readonly Lazy<string?> PortalRoot = new Lazy<string?>(FindTiaPortalRoot);
        private static readonly object SyncRoot = new object();
        private static bool _isRegistered;

        public static void Register()
        {
            lock (SyncRoot)
            {
                if (_isRegistered)
                    return;

                AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
                _isRegistered = true;
            }
        }

        internal static string? GetTiaPortalRoot() => PortalRoot.Value;

        internal static Version? GetPortalRelease()
        {
            string? root = GetTiaPortalRoot();
            if (root == null) return null;
            string executable = Path.Combine(root, "Bin", "Siemens.Automation.Portal.exe");
            if (!File.Exists(executable)) return null;
            int buildFamily = FileVersionInfo.GetVersionInfo(executable).FileMajorPart;
            return new Version(buildFamily / 100, buildFamily % 100);
        }

        internal static string? GetPublicApiDirectory()
        {
            string? root = GetTiaPortalRoot();
            return root == null ? null : PublicApiDirectory(root);
        }

        private static string PublicApiDirectory(string root) => Path.Combine(root, "PublicAPI", ApiRelease, "net48");

        private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
        {
            var requested = new AssemblyName(args.Name);
            if (!requested.Name.StartsWith("Siemens.Engineering.", StringComparison.OrdinalIgnoreCase) &&
                !requested.Name.Equals("Siemens.Engineering", StringComparison.OrdinalIgnoreCase))
                return null;

            try
            {
                string? root = GetTiaPortalRoot();
                if (root == null)
                    return null;

#if OPENTIA_NATIVE_V211
                string[] searchPaths = { PublicApiDirectory(root) };
#else
                string bin = Path.Combine(root, "Bin");
                string[] searchPaths =
                {
                    PublicApiDirectory(root),
                    Path.Combine(bin, "PublicAPI"),
                    Path.Combine(bin, "PublicAPI", "Client"),
                    bin
                };
#endif

                foreach (string directory in searchPaths)
                {
                    string path = Path.Combine(directory, requested.Name + ".dll");
                    if (!File.Exists(path))
                        continue;

                    if (requested.Version != null && AssemblyName.GetAssemblyName(path).Version != requested.Version)
                        continue;

                    return Assembly.LoadFrom(path);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[TiaPortalAssemblyResolver] Failed to resolve '{args.Name}': {ex.Message}");
            }

            return null;
        }

        private static string? FindTiaPortalRoot()
        {
            foreach (string variable in new[] { "OPEN_TIA_PORTAL_ROOT", "TiaPortalLocation" })
            {
                string? root = Environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
                    return Path.GetFullPath(root);
            }

            foreach (string version in RegisteredPortalVersions)
            {
                string? registeredRoot = GetRegisteredPortalRoot(version);
                if (registeredRoot != null)
                    return registeredRoot;

                string folder = version == "21.0" ? "Portal V21" : "Portal V21.1";
                foreach (Environment.SpecialFolder location in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
                {
                    string programFiles = Environment.GetFolderPath(location);
                    if (string.IsNullOrEmpty(programFiles))
                        continue;

                    string root = Path.Combine(programFiles, "Siemens", "Automation", folder);
                    if (File.Exists(Path.Combine(PublicApiDirectory(root), BaseAssembly)))
                        return root;
                }
            }

            return null;
        }

        private static string? GetRegisteredPortalRoot(string version)
        {
            try
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = machine.OpenSubKey($@"SOFTWARE\Siemens\Automation\Openness\{version}\PublicAPI\{RegisteredApiVersion}\net48");
                string? basePath = key?.GetValue("Siemens.Engineering.Base") as string;
                if (string.IsNullOrWhiteSpace(basePath) || !File.Exists(basePath))
                {
                    string displayVersion = version == "21.0" ? "V21" : "V21.1";
                    using var legacyKey = machine.OpenSubKey($@"SOFTWARE\Siemens\Automation\Shared Settings\General\{displayVersion}");
                    string? legacyRoot = legacyKey?.GetValue("Root") as string;
                    return !string.IsNullOrWhiteSpace(legacyRoot) && File.Exists(Path.Combine(PublicApiDirectory(legacyRoot!), BaseAssembly))
                        ? Path.GetFullPath(legacyRoot!)
                        : null;
                }

                DirectoryInfo? root = new FileInfo(basePath).Directory?.Parent?.Parent?.Parent;
                return root != null && string.Equals(Path.Combine(PublicApiDirectory(root.FullName), BaseAssembly),
                    Path.GetFullPath(basePath), StringComparison.OrdinalIgnoreCase) ? root.FullName : null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
            {
                Trace.TraceWarning($"[TiaPortalAssemblyResolver] Could not read Openness registration for {version}: {ex.Message}");
                return null;
            }
        }
    }
}
