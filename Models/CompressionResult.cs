namespace AudioCompressor.Models
{
    public sealed class CompressionResult
    {
        public string OutputPath { get; set; }

        public string Message { get; set; }

        public string WarningMessage { get; set; }
    }
}
