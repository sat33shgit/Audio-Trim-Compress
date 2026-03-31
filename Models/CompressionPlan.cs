namespace AudioCompressor.Models
{
    public sealed class CompressionPlan
    {
        public bool CanProceed { get; set; }

        public string Summary { get; set; }

        public string WarningMessage { get; set; }

        public string EncoderArguments { get; set; }
    }
}
