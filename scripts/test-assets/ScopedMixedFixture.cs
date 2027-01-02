using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Siemens.Engineering;

// Fixture setup only. Never compile this entry point into the read-only probe.
internal static class ScopedMixedFixture
{
    // Exact read-only projection of the closed, unprovisioned ET 200MP example.
    private const string Seed = "B038ECDFE9A1F082F27CEB80838ACB8C208B71909BC34744255AA6C7E906E093";

    public static int Main(string[] args)
    {
        if (args.Length != 2 || args[1] != "--confirm-disposable") return 2;
        ScopedInventoryProbe.RegisterApi();
        try { Create(new DirectoryInfo(args[0])); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void CheckSeed(Project project, FileInfo file)
    {
        if (!String.Equals(project.Path.FullName, file.FullName, StringComparison.OrdinalIgnoreCase) || project.IsModified)
            throw new InvalidDataException("Unexpected or dirty fixture project.");
        var rows = ScopedInventoryProbe.Capture(project);
        var bytes = Encoding.UTF8.GetBytes("[" + string.Join(",", rows) + "]");
        using (var sha = SHA256.Create())
            if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") != Seed)
                throw new InvalidDataException("Fixture does not match the reviewed unprovisioned reference.");
    }

    private static void Create(DirectoryInfo root)
    {
        var file = new FileInfo(Path.Combine(root.FullName, "Seed", "TestF09.ap21_1"));
        var archive = new FileInfo(Path.Combine(root.FullName, "Reference.zap21_1"));
        var build = new DirectoryInfo(Path.Combine(root.FullName, "Build"));
        if (!file.Exists || build.Exists || archive.Exists || File.Exists(Path.Combine(root.FullName, "Mixed.zap21_1")))
            throw new InvalidDataException("Expected a fresh disposable ET 200MP reference copy.");
        using (var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
        {
            var seed = portal.Projects.Open(file);
            try
            {
                CheckSeed(seed, file);
                seed.Archive(root, archive.Name, ProjectArchivationMode.Compressed);
            }
            finally { seed.Close(); }

            build.Create();
            var project = portal.Projects.Retrieve(archive, build);
            try
            {
                using (portal.ExclusiveAccess("Prepare disposable mixed fixture"))
                {
                    CheckSeed(project, new FileInfo(Path.Combine(build.FullName, "TestF09", file.Name)));
                    project.Devices.CreateWithItem("OrderNumber:6ES7 511-1FK01-0AB0/V2.9", "ExcludedCPU", "ExcludedStation");
                    project.Save();
                }
                project.Archive(root, "Mixed.zap21_1", ProjectArchivationMode.Compressed);
            }
            finally { project.Close(); }
        }
    }
}
