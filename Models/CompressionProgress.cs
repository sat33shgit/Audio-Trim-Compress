namespace AudioCompressor.Models
{
    public sealed class CompressionProgress
    {
        public int Percentage { get; set; }

        public string StatusText { get; set; }

        public string LogLine { get; set; }

        public bool IsIndeterminate { get; set; }
    }
}
