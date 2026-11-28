using System;
using System.Collections.Generic;

namespace OpenTiaToolkit.Core.Models;

public sealed class VciObjectTarget
{
    public string ObjectKind { get; set; } = string.Empty;
    public string HmiName { get; set; } = string.Empty;
    public string ScreenPath { get; set; } = string.Empty;
}

public sealed class VciObjectCapabilities
{
    public VciObjectTarget Target { get; set; } = new VciObjectTarget();
    public string WorkspaceName { get; set; } = string.Empty;
    public string? PortalRelease { get; set; }
    public string? OpennessAssemblyVersion { get; set; }
    public IReadOnlyList<string> FileFormats { get; set; } = Array.Empty<string>();
    public bool CanExport { get; set; }
    public VciMappingInfo? Mapping { get; set; }
    public string? UnavailableReason { get; set; }
}

public sealed class VciObjectExport
{
    public VciObjectTarget Target { get; set; } = new VciObjectTarget();
    public VciMappingInfo Mapping { get; set; } = new VciMappingInfo();
    public string PackageDirectory { get; set; } = string.Empty;
    public IReadOnlyList<VciPackageFile> Files { get; set; } = Array.Empty<VciPackageFile>();
}

public sealed class VciPackageFile
{
    public string RelativePath { get; set; } = string.Empty;
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}
