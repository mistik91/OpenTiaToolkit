using OpenTiaToolkit.Core.Commands;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

internal sealed class PlcCredentialPair : IDisposable
{
    internal const string Article = "6ES7 511-1AK02-0AB0";
    internal const string Version = "V2.9";
    internal SecureString Access { get; } = new();
    internal SecureString Confidential { get; } = new();
    internal string Station { get; }
    internal string Id { get; }
    internal long AccessRevision { get; private set; }
    internal long ConfidentialRevision { get; private set; }

    private readonly Func<string, SecureString, long> _read;

    internal PlcCredentialPair(string station, string id, Func<string, SecureString, long>? read = null)
    {
        Station = station;
        Id = Guid.ParseExact(id, "D").ToString("D");
        _read = read ?? Read;
    }

    // Only a verified commit or verified absence of a commit establishes the final state.
    internal static bool? Outcome(string status, bool verified) => status switch
    {
        "committed" when verified => true,
        "rolledBack" or "notStarted" => false,
        _ => null
    };

    internal static bool ValidRequest(CommandArgs args) =>
        args.Keys.All(k => k.ToLowerInvariant() is "device-name" or "credential-id" or "expected-project-path"
            or "source-path" or "dry-run" or "preview-sha256" or "confirm") &&
        !string.IsNullOrWhiteSpace(args.GetString("device-name")) &&
        Guid.TryParseExact(args.GetString("credential-id"), "D", out var id) && id != Guid.Empty;

    internal static bool Supports(HardwareDeclarationDocument doc, string station)
    {
        var devices = Rows(doc.Root, "Devices").Where(d => Required(d, "Name") == station).ToArray();
        if (devices.Length != 1 || doc.ProjectName(station) != station) return false;
        var heads = Rows(devices[0], "Modules").Where(m => Field(m, "Slot") == "1").ToArray();
        return heads.Length == 1 && heads[0].Children["TypeIdentifier"] is YamlMappingNode type
            && Field(type, "OrderNumber") == Article && Field(type, "Version") == Version;
    }

    // Only read the two application-owned generic targets. No free-form vault lookup or secret arguments.
    internal bool Load()
    {
        var prefix = "OpenTiaToolkit/PLC/" + Id + "/";
        AccessRevision = _read(prefix + "Access", Access);
        if (AccessRevision == 0) return false;
        ConfidentialRevision = _read(prefix + "Confidential", Confidential);
        return ConfidentialRevision != 0 && !Equal(Access, Confidential);
    }

    private static bool Equal(SecureString a, SecureString b)
    {
        if (a.Length != b.Length) return false;
        var left = Marshal.SecureStringToBSTR(a);
        try
        {
            var right = Marshal.SecureStringToBSTR(b);
            try
            {
                int difference = 0;
                for (int i = 0; i < a.Length * 2; i++)
                    difference |= Marshal.ReadByte(left, i) ^ Marshal.ReadByte(right, i);
                return difference == 0;
            }
            finally { Marshal.ZeroFreeBSTR(right); }
        }
        finally { Marshal.ZeroFreeBSTR(left); }
    }

    // Leading fields of CREDENTIALW through CredentialBlob.
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags, Type;
        public IntPtr Target, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME Written;
        public int Size;
        public IntPtr Blob;
    }

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr entry);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern void CredFree(IntPtr entry);

    private static long Read(string target, SecureString secret)
    {
        if (!CredReadW(target, 1, 0, out var entry)) return 0;
        try
        {
            var value = Marshal.PtrToStructure<Credential>(entry);
            try
            {
                if (value.Size <= 0 || value.Size % 2 != 0 || value.Blob == IntPtr.Zero) return 0;
                for (int i = 0; i < value.Size; i += 2)
                {
                    var c = (char)Marshal.ReadInt16(value.Blob, i);
                    if (char.IsControl(c)) return 0;
                    secret.AppendChar(c);
                }
                secret.MakeReadOnly();
                return ((long)value.Written.dwHighDateTime << 32) | (uint)value.Written.dwLowDateTime;
            }
            finally
            {
                if (value.Blob != IntPtr.Zero)
                    for (int i = 0; i < value.Size; i++) Marshal.WriteByte(value.Blob, i, 0);
            }
        }
        finally { CredFree(entry); }
    }

    public void Dispose()
    {
        Access.Dispose();
        Confidential.Dispose();
    }
}
