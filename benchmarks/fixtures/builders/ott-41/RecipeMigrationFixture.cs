using System;
using System.IO;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;
using Siemens.Engineering.HmiUnified.ParameterSetTypes;

public static class RecipeMigrationFixture
{
    public const string ProjectName = "OTT41_RecipeMigration";
    private const string PcRuntime = "OrderNumber:6AV2 155-xxxxx-xxxx/21.0.1.0";

    public static string Build(string rootPath)
    {
        var root = new DirectoryInfo(rootPath);
        if (!root.Exists || root.EnumerateFileSystemInfos().Any())
            throw new InvalidOperationException("Choose a fresh empty fixture directory.");

        using (var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
        {
            if (portal.Projects.Count != 0)
                throw new InvalidOperationException("Expected a new isolated TIA Portal instance.");
            var project = portal.Projects.Create(root, ProjectName);
            try
            {
                var prefix = root.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!project.Path.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || project.Name != ProjectName)
                    throw new InvalidOperationException("Fixture project was not created in the expected directory.");

                var donor = AddRuntime(project, "StandardsStation");
                var approved = AddRuntime(project, "FillStation_A");
                var decoy = AddRuntime(project, "FillStation_B");
                var donorAmount = DefineSignals(donor, false);
                var approvedAmount = DefineSignals(approved, false);
                var decoyAmount = DefineSignals(decoy, true);
                if (donorAmount.Connection != approvedAmount.Connection || donorAmount.Address != approvedAmount.Address ||
                    donorAmount.Connection == decoyAmount.Connection)
                    throw new InvalidOperationException("Fixture must have matching approved bindings and a wrong-binding decoy.");

                AddRecipe(donor.HmiParameterSetTypes, "FillRecipe", "BatchA", 22, "BatchB", 44);
                foreach (var target in new[] { approved, decoy })
                {
                    var folder = target.HmiParameterSetTypeGroups.Create("Production");
                    AddRecipe(folder.HmiParameterSetTypes, "ExistingRecipe", "KeepA", 17, "KeepB", 31);
                }

                var standards = project.ProjectLibrary.MasterCopyFolder.Folders.Create("OTT41_Standards");
                var approvedFolder = standards.Folders.Create("Approved");
                var approvedMaster = approvedFolder.MasterCopies.Create(donor.HmiParameterSetTypes.Find("FillRecipe"));
                approvedMaster.Name = "StandardFill";

                project.Save(ProjectSaveMode.SaveAsNewVersion);
                if (project.Path.Extension != ".ap21_1")
                    throw new InvalidOperationException("Expected a native V21.1 project file.");
                var archiveName = ProjectName + ".zap21_1";
                project.Archive(root, archiveName, ProjectArchivationMode.Compressed);
                return Path.Combine(root.FullName, archiveName);
            }
            finally { project.Close(); }
        }
    }

    private static HmiSoftware AddRuntime(Project project, string deviceName)
    {
        var device = project.Devices.CreateWithItem("System:Rack.PC", "Rack_0", deviceName);
        var rack = device.DeviceItems.Single();
        // The Unified PC catalog entry requires an empty name so that TIA assigns HMI_RT_n.
        const int runtimeSlot = 2;
        if (!rack.CanPlugNew(PcRuntime, "", runtimeSlot))
            throw new InvalidOperationException("The selected Unified PC Runtime catalog item cannot be installed.");
        var application = rack.PlugNew(PcRuntime, "", runtimeSlot);
        var software = application.GetService<SoftwareContainer>();
        var runtime = software == null ? null : software.Software as HmiSoftware;
        if (runtime == null)
            throw new InvalidOperationException("The installed catalog item did not expose Unified HMI software.");
        Console.WriteLine("Synthetic Unified fixture: " + device.Name + "/" + runtime.Name);
        return runtime;
    }

    private static HmiTag DefineSignals(HmiSoftware hmi, bool wrongBinding)
    {
        var table = hmi.TagTables.Create("RecipeSignals");
        var amount = table.Tags.Create("RecipeAmount");
        amount.DataType = "Int";
        var code = table.Tags.Create("RecipeCode");
        code.DataType = "WString";
        if (wrongBinding)
        {
            var connection = hmi.Connections.Create("FixtureOnlyDisabled");
            connection.DisabledAtStartup = true;
            amount.Connection = connection.Name;
        }
        Console.WriteLine("Binding: " + hmi.Name + " RecipeAmount [" + amount.Connection + "] [" + amount.Address + "]");
        return amount;
    }

    private static void AddRecipe(HmiParameterSetTypeComposition recipes, string name,
        string firstName, int firstAmount, string secondName, int secondAmount)
    {
        var recipe = recipes.Create(name);
        recipe.TagType = "Simple Tag Mode";
        recipe.Members.Create("Amount");
        var amount = (HmiElementaryParameterSetElement)recipe.Members.Find("Amount");
        amount.DefaultTag = "RecipeAmount";
        amount.InitialValue = "6";
        amount.MinValue = "1";
        amount.MaxValue = "100";
        recipe.Members.Create("BatchCode");
        var code = (HmiElementaryParameterSetElement)recipe.Members.Find("BatchCode");
        code.DefaultTag = "RecipeCode";
        code.InitialValue = "0003";

        foreach (var preset in new[] { new { Name = firstName, Amount = firstAmount, Code = "0007" },
                                       new { Name = secondName, Amount = secondAmount, Code = "0042" } })
        {
            var instance = recipe.ParameterSets.Create(preset.Name);
            instance.Parameters.Single(p => p.Name == "Amount").Value = preset.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            instance.Parameters.Single(p => p.Name == "BatchCode").Value = preset.Code;
        }
    }
}
