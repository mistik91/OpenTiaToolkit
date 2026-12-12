using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;
using System;
using System.Collections.Generic;

namespace OpenTiaToolkit.Core.Services;

internal sealed class V21HmiTagSource(HmiSoftware software) : IHmiTagSource<HmiTag>
{
    private static readonly string[] TraversalAttributes = { nameof(HmiTag.Name), nameof(HmiTag.TagType) };
    private static readonly string[] DetailAttributes =
    {
        nameof(HmiTag.Name), nameof(HmiTag.TagType), nameof(HmiTag.DataType), nameof(HmiTag.HmiDataType), nameof(HmiTag.TagTableName)
    };

    public IEnumerable<HmiTag> Roots => software.Tags;
    public HmiTag? Find(string normalizedPath) => V21HmiTagPathLookup.Find(software, normalizedPath, null);
    public ICollection<HmiTag> Members(HmiTag tag) => tag.Members;
    public int LoggingCount(HmiTag tag) => tag.LoggingTags.Count;

    public HmiTagFields ReadFields(HmiTag tag, bool includeDetails, bool includeDisplayNames, bool canDescend)
    {
        if (!includeDetails && !canDescend) return new HmiTagFields(tag.Name);

        // Ask for the kind alongside the name. A simple tag has no children, so
        // it needs no separate Openness reads for Members and Members.Count.
        var attributes = includeDetails ? DetailAttributes : TraversalAttributes;
        var values = ((IEngineeringObject)tag).GetAttributes(attributes);
        if (values.Count != attributes.Length || values[0] is not string name)
            throw new InvalidOperationException("TIA returned incomplete Unified HMI tag details.");
        var isScalar = values[1] is HmiTagType.Simple;
        if (!includeDetails) return new HmiTagFields(name, isScalar: isScalar);

        var displayName = includeDisplayNames ? V21HmiEngineeringPrimitives.FormatValue(tag.DisplayName) : null;
        return new HmiTagFields(name, displayName,
            values[2]?.ToString(), values[3]?.ToString(), (string?)values[4], isScalar);
    }
}
