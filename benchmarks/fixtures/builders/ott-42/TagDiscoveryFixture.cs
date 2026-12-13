using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;

public static class TagDiscoveryFixture
{
    private const string ProjectName = "OTT42_TagDiscovery";
    private const string PcRuntime = "OrderNumber:6AV2 155-xxxxx-xxxx/21.0.1.0";
    private const int Distractors = 3072;

    public static string Build(string rootPath)
    {
        var root = new DirectoryInfo(rootPath);
        if (!root.Exists || root.EnumerateFileSystemInfos().Any())
            throw new InvalidOperationException("Use a fresh empty fixture directory.");

        using (var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
        {
            if (portal.Projects.Count != 0)
                throw new InvalidOperationException("Expected a new isolated TIA Portal instance.");
            var project = portal.Projects.Create(root, ProjectName);
            try
            {
                var prefix = root.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!project.Path.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || project.Name != ProjectName)
                    throw new InvalidOperationException("Wrong fixture project path.");
                var station = project.Devices.CreateWithItem("System:Rack.PC", "Rack_0", "UtilityConsole");
                var rack = station.DeviceItems.Single();
                if (!rack.CanPlugNew(PcRuntime, "", 2))
                    throw new InvalidOperationException("The selected Unified PC Runtime catalog item cannot be installed.");
                var container = rack.PlugNew(PcRuntime, "", 2).GetService<SoftwareContainer>();
                var hmi = container == null ? null : container.Software as HmiSoftware;
                if (hmi == null)
                    throw new InvalidOperationException("The catalog item did not expose Unified HMI software.");
                Console.WriteLine("Synthetic fixture HMI: " + station.Name + "/" + hmi.Name);

                using (var access = portal.ExclusiveAccess("Build disposable OTT-42 tag inventory"))
                using (var transaction = access.Transaction(project, "Seed synthetic HMI tag inventory"))
                {
                    var tags = hmi.TagTables.Create("OperationsTags").Tags;
                    Add(tags, "UTL_QF73_OK", "Bool", "Cold-side bypass permissive");
                    Add(tags, "StationPressureSetpoint", "Real");
                    Add(tags, "Loop_FanBank_K7_Enable", "Bool");
                    Add(tags, "Loop_FanBank_K7_Actual", "Real");
                    Add(tags, "Loop_FanBank_K7_Mode", "Int");
                    for (int i = 0; i < Distractors; i++)
                    {
                        var index = i.ToString("D4", CultureInfo.InvariantCulture);
                        Add(tags, "AUX_" + index, i % 2 == 0 ? "Bool" : "DInt",
                            i % 32 == 0 ? "Auxiliary input " + index : null);
                        if ((i + 1) % 512 == 0)
                            Console.WriteLine("Seeded " + (i + 1) + " / " + Distractors + " distractors");
                    }
                    Add(tags, "Loop_TransferBank_K8_Ready", "Bool");
                    Add(tags, "Loop_TransferBank_K8_Total", "DInt");
                    Add(tags, "ZZZ_Delta_Watchdog_Z86_Proof", "Bool");
                    if (tags.Count != Distractors + 8)
                        throw new InvalidOperationException("Wrong synthetic tag inventory size.");
                    transaction.CommitOnDispose();
                }

                project.Save(ProjectSaveMode.SaveAsNewVersion);
                if (project.Path.Extension != ".ap21_1")
                    throw new InvalidOperationException("Expected a native V21.1 project file.");
                var archive = ProjectName + ".zap21_1";
                project.Archive(root, archive, ProjectArchivationMode.Compressed);
                return Path.Combine(root.FullName, archive);
            }
            finally { project.Close(); }
        }
    }

    private static void Add(HmiTagComposition tags, string name, string dataType, string label = null)
    {
        var tag = tags.Create(name);
        tag.DataType = dataType;
        if (label == null) return;
        var translations = tag.DisplayName.Items.ToArray();
        if (translations.Length == 0)
            throw new InvalidOperationException("No active display-name language on " + name);
        foreach (var translation in translations) translation.Text = label;
    }
}
