using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;

// Isolated qualification only. Only the optional fourth archive restore can be saved.
internal static class ScopedTransaction
{
    // Exact 55 sorted records from the two validated Phase 11B mixed fixture reads.
    private const string Baseline = "1B886D93B9404E759484830AD32CC4669BAB025978BD1D4B2A6FF7FA703A1278";
    private const string Article = "OrderNumber:6ES7 521-1BL00-0AB0/V1.0";
    private const string Module = "ExtraInputs";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    public static int Main(string[] args)
    {
        ScopedInventoryProbe.RegisterApi();
        try
        {
            bool persist = args.Length == 5 && args[4] == "--save-fixture-copy";
            if ((!persist && args.Length != 4) || args[3] != "--confirm-disposable")
                throw new ArgumentException("Supply the fixture archive, new run directory, reviewed archive SHA-256 and --confirm-disposable.");
            var file = new FileInfo(args[0]);
            var root = new DirectoryInfo(args[1]);
            Require(file.Exists && file.Extension == ".zap21_1" && !root.Exists, "Expected archive and new directory.");
            root.Create();
            using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var hash = Hash(stream);
                Require(String.Equals(hash, args[2], StringComparison.OrdinalIgnoreCase), "Wrong archive digest.");
                Console.WriteLine("Archive " + hash);
                Run(file, root, persist);
                stream.Position = 0;
                Require(Hash(stream) == hash, "Archive changed.");
            }
            Console.WriteLine(persist ? "PASS: transaction, rollback and persistence verified."
                : "PASS: transaction and cleanup verified.");
            Console.WriteLine("Review baseline compiler diagnostics separately.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Require(bool ok, string error)
    {
        if (!ok) throw new InvalidDataException(error);
    }

    private static string Hash(Stream stream)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    private static string Snapshot(Project project, DirectoryInfo directory, string stage)
    {
        string ignored;
        return Snapshot(project, directory, stage, out ignored);
    }

    private static string Snapshot(Project project, DirectoryInfo directory, string stage, out string json)
    {
        var rows = ScopedInventoryProbe.Capture(project);
        json = "[" + string.Join(",", rows) + "]";
        var bytes = Encoding.UTF8.GetBytes(json);
        File.WriteAllBytes(Path.Combine(directory.FullName, stage + ".json"), bytes);
        string digest;
        using (var stream = new MemoryStream(bytes)) digest = Hash(stream);
        Console.WriteLine("{0} rows={1} modified={2} {3}", stage, rows.Count, project.IsModified, digest);
        return digest;
    }

    private static void Run(FileInfo file, DirectoryInfo root, bool persist)
    {
        var paths = new Dictionary<string, DirectoryInfo>();
        var diagnostics = new Dictionary<string, string[]>();
        string savedPath = null, savedBaseline = null, savedDigest = null;
        var modes = new List<string> { "baseline", "rollback", "commit" };
        if (persist) modes.Add("persist");
        using (var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
        {
            foreach (var mode in modes)
            {
                var dir = root.CreateSubdirectory(mode);
                var project = portal.Projects.Retrieve(file, dir);
                try
                {
                    var path = project.Path.FullName;
                    Require(path.StartsWith(dir.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                        "Unexpected retrieval target.");
                    paths.Add(path, dir);
                    Console.WriteLine(mode + " " + path);
                    using (var access = portal.ExclusiveAccess("Scoped ET 200MP disposable validation"))
                    {
                        string initial;
                        var preview = Snapshot(project, dir, "preview", out initial);
                        Require(preview == Baseline && !project.IsModified, "Unqualified or dirty baseline.");
                        var committed = mode == "baseline" ? null : Exercise(project, access, dir, path, mode == "rollback");
                        if (mode == "persist")
                        {
                            Require(project.Path.FullName == path && project.IsModified && committed != null,
                                "Expected a modified disposable project.");
                            project.Save();
                            CheckPersisted(project, dir, "saved", path, initial, committed, true);
                            savedPath = path;
                            savedBaseline = initial;
                            savedDigest = committed;
                        }
                        else if (mode != "rollback")
                        {
                            Compile(project, dir, diagnostics, mode == "baseline", "");
                            string compiled;
                            var after = Snapshot(project, dir, "compiled", out compiled);
                            if (mode == "baseline") Require(after == Baseline, "Compilation changed baseline hardware.");
                            else Verify(project, initial, compiled);
                        }
                    }
                }
                finally { project.Close(); }
            }
        }
        using (var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
        {
            foreach (var path in paths.Keys)
            {
                var project = portal.Projects.Open(new FileInfo(path));
                try
                {
                    using (portal.ExclusiveAccess("Verify restored fixture"))
                    {
                        if (path == savedPath)
                        {
                            CheckPersisted(project, paths[path], "reopened", path, savedBaseline, savedDigest, true);
                            Compile(project, paths[path], diagnostics, false, "reopened-");
                            CheckPersisted(project, paths[path], "compiled", path, savedBaseline, savedDigest, false);
                        }
                        else
                        {
                            Require(project.Path.FullName == path && Snapshot(project, paths[path], "reopened") == Baseline
                                && !project.IsModified, "Reopen did not restore baseline.");
                        }
                    }
                }
                finally { project.Close(); }
            }
        }
    }

    private static void CheckPersisted(Project project, DirectoryInfo dir, string stage, string path,
        string initial, string committed, bool requireClean)
    {
        Require(project.Path.FullName == path, "Unexpected persisted project path.");
        string current;
        Require(Snapshot(project, dir, stage, out current) == committed, "Persisted inventory differs at " + stage);
        Require(!requireClean || !project.IsModified, "Unexpected unsaved changes at " + stage);
        Verify(project, initial, current);
    }

    private static void Compile(Project project, DirectoryInfo dir, Dictionary<string, string[]> diagnostics,
        bool baseline, string prefix)
    {
        foreach (var name in new[] { "MainPLC", "Remote1" })
        {
            var result = project.Devices.Single(d => d.Name == name).GetService<ICompilable>().Compile();
            Console.WriteLine("{0} compile {1} errors={2} warnings={3}", name, result.State,
                result.ErrorCount, result.WarningCount);
            var report = new[] { result.State + " " + result.ErrorCount + " " + result.WarningCount }
                .Concat(Diagnostics(result.Messages)).ToArray();
            File.WriteAllLines(Path.Combine(dir.FullName, prefix + name + ".txt"), report);
            if (baseline) diagnostics.Add(name, report);
            else Require(diagnostics[name].SequenceEqual(report), "Compiler diagnostics changed.");
        }
    }

    private static IEnumerable<string> Diagnostics(IEnumerable<CompilerResultMessage> messages)
    {
        foreach (var m in messages)
        {
            yield return m.State + " " + m.Path + " " + m.Description;
            foreach (var child in Diagnostics(m.Messages)) yield return child;
        }
    }

    private sealed class InjectedMismatch : Exception { }

    private static string Exercise(Project project, ExclusiveAccess access, DirectoryInfo dir, string path, bool rollback)
    {
        string initial, current = null;
        var before = Snapshot(project, dir, "recheck", out initial);
        Require(before == Baseline && !project.IsModified && project.Path.FullName == path, "Stale preview.");
        var rack = project.Devices.Single(d => d.Name == "Remote1").DeviceItems.Single(i =>
            i.PositionNumber == 0 && i.TypeIdentifier == "OrderNumber:6ES7 590-1***0-0AA0");
        Require(rack.CanPlugNew(Article, Module, 7), "Slot unavailable.");
        string pending = null;
        try
        {
            using (var transaction = access.Transaction(project, "Test one scoped module"))
            {
                var item = rack.PlugNew(Article, Module, 7);
                var address = item.DeviceItems.Single().Addresses.Single();
                Require(address.IoType.ToString() == "Input" && address.Length == 32, "Wrong IO type.");
                if (address.StartAddress != 120) address.StartAddress = 120;
                pending = Snapshot(project, dir, "pending", out current);
                Verify(project, initial, current);
                // Fail a post-write assertion. Never put the wrong address into the project.
                if (rollback && ReadAddress(project).StartAddress != 121) throw new InjectedMismatch();
                Require(!rollback, "Unexpected fault injection result.");
                transaction.CommitOnDispose();
            }
        }
        catch (Exception ex)
        {
            var restored = Snapshot(project, dir, "restored");
            Require(restored == Baseline && !project.IsModified, "Rollback uncertain. Discard this copy.");
            if (!(ex is InjectedMismatch) || !rollback) throw;
            Console.WriteLine("Induced address mismatch, rollback verified.");
            return null;
        }
        Require(!rollback && Snapshot(project, dir, "committed", out current) == pending, "Commit readback changed.");
        Verify(project, initial, current);
        return pending;
    }

    private static Address ReadAddress(Project project)
    {
        var item = project.Devices.Single(d => d.Name == "Remote1").DeviceItems.Single(i => i.Name == Module);
        Require(item.PositionNumber == 7 && item.TypeIdentifier == Article, "Missing input module.");
        var child = item.DeviceItems.Single();
        Require(child.PositionNumber == 1, "Wrong submodule.");
        return child.Addresses.Single();
    }

    private static void Verify(Project project, string baseline, string actual)
    {
        var address = ReadAddress(project);
        Require(address.IoType.ToString() == "Input" && address.StartAddress == 120 && address.Length == 32 &&
            address.AddressControllers.Single().OwnedBy.Name == "SeedCPU", "Address readback mismatch.");
        VerifyDelta(baseline, actual);
    }

    private static void VerifyDelta(string baseline, string actual)
    {
        // Multiset subtraction preserves duplicate rows. Only the slot eligibility bit can flip.
        var original = Json.Deserialize<object[][]>(baseline);
        var rows = Json.Deserialize<object[][]>(actual).Select(r => Json.Serialize(r)).ToList();
        foreach (var old in original)
        {
            if ((string)old[0] == "candidate") old[6] = false;
            Require(rows.Remove(Json.Serialize(old)), "Existing hardware changed: " + old[0]);
        }
        Require(rows.Count == 3, "Unexpected extra hardware records.");
        var added = rows.Select(r => Json.Deserialize<object[]>(r)).ToArray();
        var items = added.Where(r => (string)r[0] == "item").OrderByDescending(r => (int)r[2]).ToArray();
        Require(items.Length == 2 && (int)items[0][2] == 7 && (string)items[0][3] == Article &&
            (int)items[1][2] == 1 && items[1][3] == null, "Unexpected module tree.");
        var ids = original.Where(r => (string)r[0] == "item")
            .SelectMany(r => ((System.Collections.IEnumerable)r[4]).Cast<int>()).ToArray();
        var generated = ((System.Collections.IEnumerable)items[1][4]).Cast<int>().ToArray();
        Require(Json.Serialize(items[0][4]) == "[]" && generated.Length == 1 && generated[0] > 0 &&
            !ids.Contains(generated[0]), "Invalid generated hardware identifier.");
        var rack = new object[] { 0, "Rack", "OrderNumber:6ES7 590-1***0-0AA0" };
        var module = new object[] { 7, Module, Article };
        var parent = new object[] { new[] { "root", "Remote1", Module }, new object[] { "Remote1", rack, module } };
        var child = new object[] { new[] { "root", "Remote1", Module, Module },
            new object[] { "Remote1", rack, module, new object[] { 1, Module, null } } };
        Require(Json.Serialize(items[0][1]) == Json.Serialize(parent) && Json.Serialize(items[1][1]) == Json.Serialize(child),
            "Unexpected physical path.");
        var owner = new object[] { "MainPLC", rack, new object[] { 1, "SeedCPU", "OrderNumber:6ES7 511-1AK02-0AB0/V2.9" } };
        Require(rows.Contains(Json.Serialize(new object[] { "io", child, "Input", 120, 32, new[] { Json.Serialize(owner) } })),
            "Unexpected input owner or range.");
    }
}
