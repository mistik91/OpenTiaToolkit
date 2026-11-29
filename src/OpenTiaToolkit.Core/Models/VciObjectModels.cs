using System;
using System.Collections.Generic;

namespace OpenTiaToolkit.Core.Models;

public sealed class VciObjectTarget
{
    public string ObjectKind { get; set; } = string.Empty;
    public string? HmiName { get; set; }
    public string? ScreenPath { get; set; }
    public string? TablePath { get; set; }
    public string? PlcName { get; set; }
    public string? UnitName { get; set; }
    public string? DocumentPath { get; set; }
    public string? TextListName { get; set; }
    public string? LibraryTypePath { get; set; }
}

public sealed class VciObjectCapabilities
{
    public VciObjectTarget Target { get; set; } = new VciObjectTarget();
    public string WorkspaceName { get; set; } = string.Empty;
    public string? PortalRelease { get; set; }
    public string? OpennessAssemblyVersion { get; set; }
    public IReadOnlyList<string> FileFormats { get; set; } = Array.Empty<string>();
    public bool CanExport { get; set; }
    public bool CanConnect { get; set; }
    public bool MappingIdentityUnavailable { get; set; }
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

public sealed class VciNamedValueSyncResult
{
    public VciObjectTarget Target { get; set; } = new VciObjectTarget();
    public VciMappingInfo Mapping { get; set; } = new VciMappingInfo();
    public string WorkspaceFile { get; set; } = string.Empty;
    public string PreviewSha256 { get; set; } = string.Empty;
    public string ProjectSha256 { get; set; } = string.Empty;
    public string WorkspaceSha256 { get; set; } = string.Empty;
    public IReadOnlyList<VciNamedValueChange> Changes { get; set; } = Array.Empty<VciNamedValueChange>();
    public bool Applied { get; set; }
    public bool Verified { get; set; }
    public int? CompileWarnings { get; set; }
}

public sealed class VciNamedValueChange
{
    public string Member { get; set; } = string.Empty;
    public string Before { get; set; } = string.Empty;
    public string After { get; set; } = string.Empty;
}

public sealed class VciPackageSyncResult
{
    public VciObjectTarget Target { get; set; } = new VciObjectTarget();
    public VciMappingInfo Mapping { get; set; } = new VciMappingInfo();
    public string PreviewSha256 { get; set; } = string.Empty;
    public IReadOnlyList<VciPackageFileChange> Changes { get; set; } = Array.Empty<VciPackageFileChange>();
    public bool Applied { get; set; }
    public bool Verified { get; set; }
    public string? DraftVersion { get; set; }
}

public sealed class VciPackageFileChange
{
    public string RelativePath { get; set; } = string.Empty;
    public string? ProjectSha256 { get; set; }
    public string? WorkspaceSha256 { get; set; }
}
