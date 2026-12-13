using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.SW;
using HardwareHmiConnection = Siemens.Engineering.HW.CommunicationConnections.HmiConnection;

public static class TagMemberFixture
{
    private const string ProjectName = "OTT42_TagMember";
    private const string Panel = "OrderNumber:6AV2 128-3GB06-0AXx/21.0.1.0";
    private const string Cpu = "OrderNumber:6ES7 511-1AK02-0AB0/V2.9";

    public static string Build(string rootPath, string sourcePath)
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

                var plcDevice = project.Devices.CreateWithItem(Cpu, "Member_CPU", "MemberPLC");
                var hmiDevice = project.Devices.CreateWithItem(Panel, "Member_Panel", "ValveConsole");
                var plcItem = Items(plcDevice.DeviceItems).Single(item => Software(item) is PlcSoftware);
                var plc = (PlcSoftware)Software(plcItem);
                var hmiItem = Items(hmiDevice.DeviceItems).Single(item => Software(item) is HmiSoftware);
                var hmi = (HmiSoftware)Software(hmiItem);

                var sources = plc.ExternalSourceGroup.ExternalSources;
                var source = sources.CreateFromFile("MemberFixtureData.scl", sourcePath);
                source.GenerateBlocksFromSource();
                if (plc.BlockGroup.Blocks.Find("MemberFixtureData") == null ||
                    plc.TypeGroup.Types.Find("MemberFixtureType") == null)
                    throw new InvalidOperationException("Missing the exact synthetic DB or type.");
                var compile = plc.GetService<ICompilable>().Compile();
                if (compile.ErrorCount != 0)
                    throw new InvalidOperationException("Synthetic PLC software had " + compile.ErrorCount + " compile errors.");
                Console.WriteLine("Synthetic data declarations compiled: zero errors.");

                var plcNetworkItem = NetworkItem(plcDevice, false);
                var hmiNetworkItem = NetworkItem(hmiDevice, true);
                var plcNode = plcNetworkItem.GetService<NetworkInterface>().Nodes.Single();
                var hmiNode = hmiNetworkItem.GetService<NetworkInterface>().Nodes.Single();
                var subnet = plcNode.CreateAndConnectToSubnet("FixtureOnlyPN");
                hmiNode.ConnectToSubnet(subnet);
                var manager = new[] { hmiItem, hmiNetworkItem }
                    .Concat(Items(hmiDevice.DeviceItems)).Select(item => item.GetService<CommunicationManagement>())
                    .FirstOrDefault(candidate => candidate != null);
                if (manager == null)
                    throw new InvalidOperationException("The selected fixture panel has no communication management service.");
                var link = manager.Connections.Create<HardwareHmiConnection>(hmiNode, plcItem, plcNode);
                if (link == null || !link.IsValid)
                    throw new InvalidOperationException("Unable to create the isolated HMI/PLC binding.");
                var connection = hmi.Connections.Find(link.LocalConnectionName);
                if (connection == null)
                    throw new InvalidOperationException("Cannot find the integrated HMI connection in software.");
                connection.DisabledAtStartup = true;

                var tag = hmi.TagTables.Create("FixtureSignals").Tags.Create("CoolingDemand");
                tag.Connection = connection.Name;
                tag.PlcTag = "\"MemberFixtureData\".Demand";
                Console.WriteLine("Binding: " + hmiDevice.Name + "/" + hmi.Name + " " + tag.Name +
                    " [" + tag.Connection + "] [" + tag.PlcTag + "] " + tag.TagType + " / " + tag.DataType);
                var wanted = tag.Members.Find("FlowTarget");
                var decoy = tag.Members.Find("FlowTargetBackup");
                if (wanted == null || decoy == null || wanted.DataType != "Real" || decoy.DataType != "Int")
                    throw new InvalidOperationException("Expected named Real and Int members on the synthetic HMI tag.");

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

    private static object Software(DeviceItem item)
    {
        var container = item.GetService<SoftwareContainer>();
        return container == null ? null : container.Software;
    }

    private static DeviceItem NetworkItem(Device device, bool panel)
    {
        var candidates = Items(device.DeviceItems).Where(item =>
        {
            var feature = item.GetService<NetworkInterface>();
            return feature != null && feature.Nodes.Count == 1;
        }).ToArray();
        if (candidates.Length != 1 && (!panel || candidates.Length != 2))
            throw new InvalidOperationException("Unexpected network interface count on " + device.Name + ": " + candidates.Length);
        // The freshly created panel has two unused interfaces. Choose its first
        // hardware position consistently; only the synthetic subnet uses it.
        var selected = candidates.OrderBy(item => item.PositionNumber).ThenBy(item => item.Name, StringComparer.Ordinal).First();
        Console.WriteLine("Fixture port " + device.Name + ": " + selected.Name + " (" + selected.PositionNumber + ")");
        return selected;
    }

    private static IEnumerable<DeviceItem> Items(IEnumerable<DeviceItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in Items(item.DeviceItems)) yield return child;
        }
    }
}
