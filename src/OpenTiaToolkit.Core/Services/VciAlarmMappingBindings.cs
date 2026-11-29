using OpenTiaToolkit.Core.Models;
using Siemens.Engineering;
using Siemens.Engineering.VersionControl;
using System;
using System.Collections.Generic;

namespace OpenTiaToolkit.Core.Services;

internal sealed class VciAlarmMappingBindings
{
    private readonly Dictionary<string, (MappedObject Mapping, string Target)> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private TiaPortal? _portal;
    private ProjectBase? _project;

    internal void Remember(EngineeringSessionContext session, MappedObject mapping, VciObjectTarget target, string workspaceName)
    {
        if (!IsCurrent(session))
        {
            _bindings.Clear();
            _portal = session.Portal;
            _project = session.Project;
        }
        _bindings[MappingKey(workspaceName, mapping)] = (mapping, TargetKey(target));
    }

    internal MappedObject Require(EngineeringSessionContext session, string workspaceName, MappedObject mapping, VciObjectTarget target)
    {
        if (!IsCurrent(session) || !_bindings.TryGetValue(MappingKey(workspaceName, mapping), out var binding) ||
            !VciService.SameName(binding.Target, TargetKey(target)))
            throw new InvalidOperationException("Siemens does not expose the engineering target of this alarm mapping. Export the exact alarm list into an empty dedicated workspace in this toolkit session, then review and apply the edits using that mapping.");
        // Use the actual mapping handle returned by the export. Enumeration only verifies
        // that the path is still present. A replacement at that path does not authorize sync.
        return binding.Mapping;
    }

    private static string MappingKey(string workspaceName, MappedObject mapping) =>
        string.Join("\0", workspaceName, mapping.DirectoryPath.FullName.TrimEnd('\\'), mapping.FileNameWithoutExtension);

    private static string TargetKey(VciObjectTarget target) =>
        string.Join("\0", target.PlcName, target.UnitName, target.TextListName);

    private bool IsCurrent(EngineeringSessionContext session) => session.Portal != null && session.Project != null &&
        ReferenceEquals(_portal, session.Portal) && ReferenceEquals(_project, session.Project);
}
