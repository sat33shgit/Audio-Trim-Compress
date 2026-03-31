using System;
using System.Globalization;
using System.IO;

namespace AudioCompressor.Models
{
    public sealed class AudioFileInfo
    {
        public string InputPath { get; set; }

        public string FormatName { get; set; }

        public string CodecName { get; set; }

        public int SampleRateHz { get; set; }

        public int Channels { get; set; }

        public int? BitrateKbps { get; set; }

        public double DurationSeconds { get; set; }

        public long FileSizeBytes { get; set; }

        public string DisplayName
        {
            get { return Path.GetFileName(InputPath); }
        }

        public string FormatDisplay
        {
            get { return string.IsNullOrWhiteSpace(FormatName) ? ExtensionDisplay : FormatName.ToUpperInvariant(); }
        }

        public string CodecDisplay
        {
            get { return string.IsNullOrWhiteSpace(CodecName) ? "-" : CodecName; }
        }

        public string DurationDisplay
        {
            get
            {
                if (DurationSeconds <= 0)
                {
                    return "-";
                }

                return FormatTimecode(DurationSeconds);
            }
        }

        public string BitrateDisplay
        {
            get { return BitrateKbps.HasValue ? BitrateKbps.Value.ToString(CultureInfo.InvariantCulture) + " kb/s" : "Unknown"; }
        }

        public string SampleRateDisplay
        {
            get { return SampleRateHz > 0 ? SampleRateHz.ToString(CultureInfo.InvariantCulture) + " Hz" : "-"; }
        }

        public string ChannelDisplay
        {
            get
            {
                if (Channels <= 0)
                {
                    return "-";
                }

                if (Channels == 1)
                {
                    return "Mono";
                }

                if (Channels == 2)
                {
                    return "Stereo";
                }

                return Channels.ToString(CultureInfo.InvariantCulture) + " channels";
            }
        }

        public string FileSizeDisplay
        {
            get { return FormatByteSize(FileSizeBytes); }
        }

        public string ExtensionDisplay
        {
            get
            {
                var extension = Path.GetExtension(InputPath);
                return string.IsNullOrWhiteSpace(extension)
                    ? "Unknown"
                    : extension.TrimStart('.').ToUpperInvariant();
            }
        }

        public string DisplayFormatSummary
        {
            get
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}, {1}, {2}",
                    FormatDisplay,
                    BitrateDisplay,
                    DurationDisplay);
            }
        }

        public static string FormatByteSize(long byteCount)
        {
            if (byteCount <= 0)
            {
                return "0 B";
            }

            string[] units = { "B", "KB", "MB", "GB" };
            double value = byteCount;
            var unitIndex = 0;

            while (value >= 1024 && unitIndex < units.Length - 1)
            {
                value /= 1024;
                unitIndex++;
            }

            return value.ToString(value >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[unitIndex];
        }

        public static string FormatTimecode(double seconds)
        {
            if (seconds < 0)
            {
                seconds = 0;
            }

            var rounded = Math.Round(seconds, 1, MidpointRounding.AwayFromZero);
            var wholeSeconds = (int)Math.Floor(rounded);
            var fractionalTenths = (int)Math.Round((rounded - wholeSeconds) * 10, MidpointRounding.AwayFromZero);

            if (fractionalTenths == 10)
            {
                wholeSeconds++;
                fractionalTenths = 0;
            }

            var span = TimeSpan.FromSeconds(wholeSeconds);
            var prefix = span.ToString(@"hh\:mm\:ss");
            return fractionalTenths > 0
                ? prefix + "." + fractionalTenths.ToString(CultureInfo.InvariantCulture)
                : prefix;
        }
    }
}
