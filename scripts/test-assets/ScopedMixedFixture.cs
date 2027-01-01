using System;
using System.IO;
using System.Linq;
using Siemens.Engineering;

// Fixture setup only. Never compile this entry point into the read-only probe.
internal static class ScopedMixedFixture
{
    public static int Main(string[] args)
    {
        ScopedInventoryProbe.RegisterApi();
        try { Create(new DirectoryInfo(args[0])); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Create(DirectoryInfo root)
    {
        var file = new FileInfo(Path.Combine(root.FullName, "Seed", "TestF09.ap21_1"));
        if (!file.Exists || File.Exists(Path.Combine(root.FullName, "Mixed.zap21_1")))
            throw new InvalidDataException("Expected a fresh disposable ET 200MP reference copy.");
        using (var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
        {
            var project = portal.Projects.Open(file);
            try
            {
                if (!String.Equals(project.Path.FullName, file.FullName, StringComparison.OrdinalIgnoreCase) ||
                    !project.Devices.Select(d => d.Name).OrderBy(n => n).SequenceEqual(new[] { "MainPLC", "Remote1" }) ||
                    project.DeviceGroups.Count != 0 || project.UngroupedDevicesGroup.Devices.Count != 0)
                    throw new InvalidDataException("Unexpected fixture inventory.");
                project.Devices.CreateWithItem("OrderNumber:6ES7 511-1FK01-0AB0/V2.9", "ExcludedCPU", "ExcludedStation");
                project.Save();
                project.Archive(root, "Mixed.zap21_1", ProjectArchivationMode.Compressed);
            }
            finally { project.Close(); }
        }
    }
}
