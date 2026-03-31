namespace AudioCompressor.Models
{
    public sealed class CompressionOptions
    {
        public string InputPath { get; set; }

        public string OutputPath { get; set; }

        public int ReductionPercent { get; set; }

        public bool ProtectQuality { get; set; }

        public double? TrimStartSeconds { get; set; }

        public double? TrimEndSeconds { get; set; }
    }
}
