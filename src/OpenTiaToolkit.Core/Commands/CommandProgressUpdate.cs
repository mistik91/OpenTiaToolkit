namespace OpenTiaToolkit.Core.Commands
{
    /// <summary>
    /// Progress update emitted by long-running commands.
    /// </summary>
    public sealed class CommandProgressUpdate
    {
        public CommandProgressUpdate(string message, double? percentage = null, string? stage = null,
            int? scanned = null, int? matched = null)
        {
            Message = message;
            Percentage = percentage;
            Stage = stage;
            Scanned = scanned;
            Matched = matched;
        }

        public string Message { get; }

        public double? Percentage { get; }

        public string? Stage { get; }
        public int? Scanned { get; }
        public int? Matched { get; }
    }
}
