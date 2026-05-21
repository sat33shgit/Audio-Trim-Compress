using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using AudioCompressor.Models;

namespace AudioCompressor.Services
{
    public sealed class FfmpegService
    {
        private static readonly Regex DurationRegex = new Regex(
            @"Duration:\s*(?<hours>\d+):(?<minutes>\d+):(?<seconds>\d+(?:\.\d+)?)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex InputFormatRegex = new Regex(
            @"Input #0,\s*(?<format>[^,]+),\s*from",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex AudioStreamRegex = new Regex(
            @"Audio:\s*(?<codec>[^,]+),\s*(?<sampleRate>\d+)\s*Hz,\s*(?<channels>[^,\r\n]+)(?:, [^,\r\n]+)*(?:,\s*(?<bitrate>\d+)\s*kb/s)?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex YoutubeDownloadPercentRegex = new Regex(
            @"(?<percent>\d{1,3}(?:\.\d+)?)%",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly string _applicationFolder = AppDomain.CurrentDomain.BaseDirectory;

        public bool IsReady(out string message)
        {
            if (ResolveToolPath("ffmpeg.exe") == null)
            {
                message = "FFmpeg was not found. Place ffmpeg.exe next to AudioCompressor.exe or make it available on the PATH.";
                return false;
            }

            message = ResolveToolPath("ffprobe.exe") != null
                ? "FFmpeg and FFprobe are available. The app can analyze files and create compressed output."
                : "FFmpeg is available. Analysis will fall back to FFmpeg if FFprobe is not bundled.";
            return true;
        }

        public bool IsPlaybackReady(out string message)
        {
            if (ResolveToolPath("ffplay.exe") == null)
            {
                message = "FFplay was not found. Audio preview is unavailable until ffplay.exe is bundled next to the app.";
                return false;
            }

            message = "Audio preview is available.";
            return true;
        }

        public bool IsYoutubeImportReady(out string message)
        {
            if (ResolveToolPath("ffmpeg.exe") == null)
            {
                message = "YouTube to MP3 import requires ffmpeg.exe.";
                return false;
            }

            if (ResolveYoutubeImportToolPath() == null)
            {
                message = "Add yt-dlp.exe next to the app or on the PATH to enable YouTube to MP3 import.";
                return false;
            }

            message = "YouTube to MP3 import is available.";
            return true;
        }

        public Task<CompressionResult> ImportYoutubeAudioAsync(
            string youtubeUrl,
            string outputFolder,
            IProgress<CompressionProgress> progress,
            CancellationToken cancellationToken)
        {
            return ImportYoutubeAudioAsyncCore(youtubeUrl, outputFolder, progress, cancellationToken);
        }

        private async Task<CompressionResult> ImportYoutubeAudioAsyncCore(
            string youtubeUrl,
            string outputFolder,
            IProgress<CompressionProgress> progress,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(youtubeUrl))
            {
                throw new ArgumentException("Enter a YouTube URL first.", "youtubeUrl");
            }

            var ytDlpPath = ResolveYoutubeImportToolPath();
            if (string.IsNullOrWhiteSpace(ytDlpPath))
            {
                throw new InvalidOperationException("yt-dlp.exe was not found. Place it next to the application or make it available on the PATH.");
            }

            var ffmpegPath = ResolveToolPath("ffmpeg.exe");
            if (string.IsNullOrWhiteSpace(ffmpegPath))
            {
                throw new InvalidOperationException("FFmpeg was not found. Place ffmpeg.exe next to the application or make it available on the PATH.");
            }

            if (string.IsNullOrWhiteSpace(outputFolder))
            {
                throw new InvalidOperationException("The current output folder is invalid.");
            }

            Directory.CreateDirectory(outputFolder);

            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var outputTemplate = Path.Combine(outputFolder, "youtube-" + stamp + "-%(id)s-%(title).80B.%(ext)s");
            var ffmpegFolder = Path.GetDirectoryName(ffmpegPath) ?? _applicationFolder;
            var arguments = new List<string>
            {
                "--ignore-config",
                "--extract-audio",
                "--audio-format",
                "mp3",
                "--audio-quality",
                "0",
                "--no-playlist",
                "--extractor-args",
                "youtube:player_client=android",
                "--windows-filenames",
                "--trim-filenames",
                "120",
                "--newline",
                "--ffmpeg-location",
                Quote(ffmpegFolder),
                "-o",
                Quote(outputTemplate),
                Quote(youtubeUrl),
            };

            if (progress != null)
            {
                progress.Report(new CompressionProgress
                {
                    Percentage = 0,
                    StatusText = "Starting YouTube import",
                    LogLine = "yt-dlp " + string.Join(" ", arguments),
                });
            }

            string lastMeaningfulLine = null;

            using (var process = new Process())
            using (cancellationToken.Register(() => TryKillProcess(process)))
            {
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = ytDlpPath,
                    Arguments = string.Join(" ", arguments),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                process.EnableRaisingEvents = true;

                var completion = new TaskCompletionSource<bool>();
                Action<string> handleLine = delegate(string line)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        return;
                    }

                    lastMeaningfulLine = line.Trim();
                    ParseYoutubeImportProgress(line, progress);
                };

                process.Exited += (sender, args) => completion.TrySetResult(true);
                process.OutputDataReceived += (sender, args) => handleLine(args.Data);
                process.ErrorDataReceived += (sender, args) => handleLine(args.Data);

                if (!process.Start())
                {
                    throw new InvalidOperationException("Unable to start yt-dlp.");
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await completion.Task;
                process.WaitForExit();

                if (cancellationToken.IsCancellationRequested)
                {
                    CleanupYoutubeImportArtifacts(outputFolder, stamp);
                    throw new OperationCanceledException(cancellationToken);
                }

                if (process.ExitCode != 0)
                {
                    CleanupYoutubeImportArtifacts(outputFolder, stamp);
                    throw new InvalidOperationException(FormatYoutubeImportError(lastMeaningfulLine, process.ExitCode));
                }
            }

            var importedPath = ResolveYoutubeImportOutputPath(outputFolder, stamp);
            if (string.IsNullOrWhiteSpace(importedPath) || !File.Exists(importedPath))
            {
                CleanupYoutubeImportArtifacts(outputFolder, stamp);
                throw new InvalidOperationException("yt-dlp completed without creating the MP3 file.");
            }

            if (progress != null)
            {
                progress.Report(new CompressionProgress
                {
                    Percentage = 100,
                    StatusText = "YouTube import complete",
                    LogLine = "Created " + importedPath,
                });
            }

            return new CompressionResult
            {
                OutputPath = importedPath,
                Message = "Imported YouTube audio as MP3.",
            };
        }

        public Task<float[]> GetWaveformPeaksAsync(AudioFileInfo info, int peakCount, CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                if (info == null)
                {
                    return new float[0];
                }

                var ffmpegPath = ResolveToolPath("ffmpeg.exe");
                if (string.IsNullOrWhiteSpace(ffmpegPath))
                {
                    throw new InvalidOperationException("FFmpeg was not found. Waveform preview is unavailable.");
                }

                if (!File.Exists(info.InputPath))
                {
                    throw new FileNotFoundException("The selected input file does not exist.", info.InputPath);
                }

                peakCount = Math.Max(32, peakCount);
                var sampleRate = 2000;
                var estimatedSamples = Math.Max(sampleRate, (int)Math.Ceiling(Math.Max(1, info.DurationSeconds) * sampleRate));
                var samplesPerPeak = Math.Max(1, estimatedSamples / peakCount);
                var peaks = new float[peakCount];
                var peakIndex = 0;
                var samplesInPeak = 0;
                short maxSample = 0;

                using (var process = new Process())
                using (cancellationToken.Register(() => TryKillProcess(process)))
                {
                    process.StartInfo = new ProcessStartInfo
                    {
                        FileName = ffmpegPath,
                        Arguments = string.Join(" ",
                            "-hide_banner",
                            "-loglevel",
                            "error",
                            "-i",
                            Quote(info.InputPath),
                            "-vn",
                            "-sn",
                            "-dn",
                            "-ac",
                            "1",
                            "-ar",
                            sampleRate.ToString(CultureInfo.InvariantCulture),
                            "-f",
                            "s16le",
                            "pipe:1"),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };

                    if (!process.Start())
                    {
                        throw new InvalidOperationException("Unable to start FFmpeg for waveform generation.");
                    }

                    var stream = process.StandardOutput.BaseStream;
                    var buffer = new byte[8192];
                    var leftoverByte = -1;

                    while (peakIndex < peaks.Length)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var bytesRead = stream.Read(buffer, 0, buffer.Length);
                        if (bytesRead <= 0)
                        {
                            break;
                        }

                        var offset = 0;
                        if (leftoverByte >= 0 && bytesRead > 0)
                        {
                            var sample = (short)(leftoverByte | (buffer[0] << 8));
                            ConsumeWaveformSample(sample, peaks, ref peakIndex, ref samplesInPeak, ref maxSample, samplesPerPeak);
                            offset = 1;
                            leftoverByte = -1;
                        }

                        while (offset + 1 < bytesRead && peakIndex < peaks.Length)
                        {
                            var sample = BitConverter.ToInt16(buffer, offset);
                            ConsumeWaveformSample(sample, peaks, ref peakIndex, ref samplesInPeak, ref maxSample, samplesPerPeak);
                            offset += 2;
                        }

                        if (offset < bytesRead)
                        {
                            leftoverByte = buffer[offset];
                        }
                    }

                    if (samplesInPeak > 0 && peakIndex < peaks.Length)
                    {
                        peaks[peakIndex] = maxSample / 32768f;
                        peakIndex++;
                    }

                    process.StandardError.ReadToEnd();
                    process.WaitForExit();

                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException("FFmpeg failed while generating waveform data.");
                    }
                }

                NormalizeWaveform(peaks);
                return peaks;
            }, cancellationToken);
        }

        public ProcessStartInfo CreatePreviewStartInfo(string inputPath, double startSeconds, double durationSeconds)
        {
            var ffplayPath = ResolveToolPath("ffplay.exe");
            if (string.IsNullOrWhiteSpace(ffplayPath))
            {
                throw new InvalidOperationException("FFplay was not found. Audio preview is unavailable.");
            }

            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            {
                throw new FileNotFoundException("The selected input file does not exist.", inputPath);
            }

            var arguments = new List<string>
            {
                "-autoexit",
                "-nodisp",
                "-hide_banner",
                "-loglevel",
                "error",
            };

            if (startSeconds > 0.05)
            {
                arguments.Add("-ss");
                arguments.Add(FormatSeconds(startSeconds));
            }

            if (durationSeconds > 0.05)
            {
                arguments.Add("-t");
                arguments.Add(FormatSeconds(durationSeconds));
            }

            arguments.Add(Quote(inputPath));

            return new ProcessStartInfo
            {
                FileName = ffplayPath,
                Arguments = string.Join(" ", arguments),
                CreateNoWindow = true,
                UseShellExecute = false,
            };
        }

        public Task<AudioFileInfo> InspectAsync(string inputPath, CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
                {
                    throw new FileNotFoundException("The selected input file does not exist.", inputPath);
                }

                var ffprobePath = ResolveToolPath("ffprobe.exe");
                if (!string.IsNullOrWhiteSpace(ffprobePath))
                {
                    try
                    {
                        return InspectWithFfprobe(ffprobePath, inputPath, cancellationToken);
                    }
                    catch
                    {
                    }
                }

                var ffmpegPath = ResolveToolPath("ffmpeg.exe");
                if (string.IsNullOrWhiteSpace(ffmpegPath))
                {
                    throw new InvalidOperationException("FFmpeg was not found. Place ffmpeg.exe next to the application or make it available on the PATH.");
                }

                return InspectWithFfmpeg(ffmpegPath, inputPath, cancellationToken);
            }, cancellationToken);
        }

        public CompressionPlan CreatePlan(AudioFileInfo info, int reductionPercent, bool protectQuality, bool hasTrim = false)
        {
            if (info == null)
            {
                return new CompressionPlan
                {
                    CanProceed = false,
                    Summary = "No input file selected.",
                    WarningMessage = "Select an input file first.",
                };
            }

            var extension = Path.GetExtension(info.InputPath).ToLowerInvariant();
            var safePercent = Clamp(reductionPercent, 0, 80);
            var inputBitrate = info.BitrateKbps ?? EstimateBitrate(info);

            if (safePercent <= 0 && hasTrim)
            {
                return new CompressionPlan
                {
                    CanProceed = true,
                    Summary = "Trim-only export will keep the original audio stream without recompression.",
                    EncoderArguments = "-c:a copy",
                    WarningMessage = "Zero compression is enabled. The trimmed file will be saved without re-encoding.",
                };
            }

            if (extension == ".flac")
            {
                var compressionLevel = MapValue(safePercent, 0, 80, 5, 12);
                return new CompressionPlan
                {
                    CanProceed = true,
                    Summary = "Lossless FLAC compression will increase the FLAC compression level to " + compressionLevel.ToString(CultureInfo.InvariantCulture) + " without changing audio quality.",
                    EncoderArguments = "-c:a flac -compression_level " + compressionLevel.ToString(CultureInfo.InvariantCulture),
                    WarningMessage = "FLAC stays lossless. File-size reduction depends on how aggressively the source file was originally encoded.",
                };
            }

            if (extension == ".wav")
            {
                if (protectQuality)
                {
                    return new CompressionPlan
                    {
                        CanProceed = false,
                        Summary = "WAV uses large PCM streams by default.",
                        WarningMessage = "Keeping .wav and shrinking it meaningfully requires switching to a lossy WAV codec. Quality guard blocks that change.",
                    };
                }

                var wavCodec = safePercent <= 35 ? "adpcm_ms" : safePercent <= 60 ? "adpcm_ima_wav" : "gsm_ms";
                return new CompressionPlan
                {
                    CanProceed = true,
                    Summary = "WAV compression will switch the file to the " + wavCodec + " codec inside the .wav container. This reduces size aggressively but is not transparent.",
                    EncoderArguments = "-c:a " + wavCodec,
                    WarningMessage = "WAV compression is lossy. Disable it if transparent quality is required.",
                };
            }

            if (extension == ".aif" || extension == ".aiff")
            {
                return new CompressionPlan
                {
                    CanProceed = false,
                    Summary = "AIFF normally stores uncompressed PCM audio.",
                    WarningMessage = "AIFF is not recompressed because keeping the same extension and meaningfully shrinking it is not transparent.",
                };
            }

            if (inputBitrate <= 0)
            {
                return new CompressionPlan
                {
                    CanProceed = false,
                    Summary = "The source bitrate could not be determined.",
                    WarningMessage = "This file does not expose enough metadata to calculate a safe compression target.",
                };
            }

            var requestedBitrate = RoundToStep(Math.Max(32, inputBitrate - (inputBitrate * safePercent / 100.0)), 8);
            var protectedFloor = protectQuality ? GetProtectedFloor(extension, info, inputBitrate) : GetAbsoluteFloor(extension, info, inputBitrate);
            var targetBitrate = Math.Max(requestedBitrate, protectedFloor);
            var effectiveReduction = inputBitrate > 0
                ? Math.Max(0, (int)Math.Round((1 - (targetBitrate / (double)inputBitrate)) * 100, MidpointRounding.AwayFromZero))
                : 0;

            if (targetBitrate >= inputBitrate && protectQuality && !hasTrim)
            {
                return new CompressionPlan
                {
                    CanProceed = false,
                    Summary = "The source file is already at or below the protected bitrate floor for this format.",
                    WarningMessage = "The selected file is already compressed close to the safe limit. Lowering it further would likely introduce audible artifacts.",
                };
            }

            var encoderArguments = BuildLossyEncoderArguments(extension, info, targetBitrate);
            if (string.IsNullOrWhiteSpace(encoderArguments))
            {
                return new CompressionPlan
                {
                    CanProceed = false,
                    Summary = "This file type is not currently supported for same-extension compression.",
                    WarningMessage = "Supported formats include MP3, M4A, AAC, FLAC, OGG, OPUS, WMA, WAV and MP2.",
                };
            }

            var warning = string.Empty;
            if (protectQuality && targetBitrate > requestedBitrate)
            {
                warning = "The requested reduction was clamped to " + effectiveReduction.ToString(CultureInfo.InvariantCulture) + "% to protect audio quality.";
            }

            return new CompressionPlan
            {
                CanProceed = true,
                Summary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Target bitrate: {0} kb/s from {1} kb/s. Estimated effective reduction: {2}%.",
                    targetBitrate,
                    inputBitrate,
                    effectiveReduction),
                WarningMessage = warning,
                EncoderArguments = encoderArguments,
            };
        }

        public Task<CompressionResult> CompressAsync(
            CompressionOptions options,
            IProgress<CompressionProgress> progress,
            CancellationToken cancellationToken)
        {
            return CompressAsyncCore(options, progress, cancellationToken);
        }

        private async Task<CompressionResult> CompressAsyncCore(
            CompressionOptions options,
            IProgress<CompressionProgress> progress,
            CancellationToken cancellationToken)
        {
            if (options == null)
            {
                throw new ArgumentNullException("options");
            }

            var ffmpegPath = ResolveToolPath("ffmpeg.exe");
            if (string.IsNullOrWhiteSpace(ffmpegPath))
            {
                throw new InvalidOperationException("FFmpeg was not found. Place ffmpeg.exe next to the application or make it available on the PATH.");
            }

            if (!File.Exists(options.InputPath))
            {
                throw new FileNotFoundException("The selected input file does not exist.", options.InputPath);
            }

            var info = await InspectAsync(options.InputPath, cancellationToken);
            double trimStartSeconds;
            double trimEndSeconds;
            var hasTrim = TryGetTrimRange(info, options, out trimStartSeconds, out trimEndSeconds);
            var plan = CreatePlan(info, options.ReductionPercent, options.ProtectQuality, hasTrim);
            if (!plan.CanProceed)
            {
                throw new InvalidOperationException(plan.WarningMessage ?? "Unable to build a compression plan for the selected file.");
            }

            var outputDirectory = Path.GetDirectoryName(options.OutputPath);
            if (string.IsNullOrWhiteSpace(outputDirectory))
            {
                throw new InvalidOperationException("The output path is invalid.");
            }

            Directory.CreateDirectory(outputDirectory);

            var outputPath = EnsureUniquePath(options.OutputPath);
            var tempOutputPath = Path.Combine(
                outputDirectory,
                Path.GetFileNameWithoutExtension(outputPath) + ".working" + Path.GetExtension(outputPath));

            TryDeleteFile(tempOutputPath);

            var arguments = BuildCompressionArguments(options.InputPath, tempOutputPath, plan.EncoderArguments, hasTrim, trimStartSeconds, trimEndSeconds);
            if (progress != null)
            {
                progress.Report(new CompressionProgress
                {
                    Percentage = 0,
                    StatusText = "Starting compression",
                    LogLine = "ffmpeg " + arguments,
                });
            }

            var errorBuffer = new StringBuilder();
            using (var process = new Process())
            using (cancellationToken.Register(() => TryKillProcess(process)))
            {
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = arguments,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                process.EnableRaisingEvents = true;

                var completion = new TaskCompletionSource<bool>();
                process.Exited += (sender, args) => completion.TrySetResult(true);
                process.OutputDataReceived += (sender, args) =>
                {
                    if (!string.IsNullOrWhiteSpace(args.Data))
                    {
                        ParseProgressLine(args.Data, info.DurationSeconds, progress);
                    }
                };
                process.ErrorDataReceived += (sender, args) =>
                {
                    if (!string.IsNullOrWhiteSpace(args.Data))
                    {
                        errorBuffer.AppendLine(args.Data);
                    }
                };

                if (!process.Start())
                {
                    throw new InvalidOperationException("Unable to start FFmpeg.");
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await completion.Task;
                process.WaitForExit();

                if (cancellationToken.IsCancellationRequested)
                {
                    TryDeleteFile(tempOutputPath);
                    throw new OperationCanceledException(cancellationToken);
                }

                if (process.ExitCode != 0)
                {
                    TryDeleteFile(tempOutputPath);
                    var message = errorBuffer.Length > 0
                        ? errorBuffer.ToString().Trim()
                        : "FFmpeg exited with code " + process.ExitCode.ToString(CultureInfo.InvariantCulture) + ".";
                    throw new InvalidOperationException(message);
                }
            }

            if (!File.Exists(tempOutputPath))
            {
                throw new InvalidOperationException("FFmpeg completed without creating the output file.");
            }

            var inputSize = new FileInfo(options.InputPath).Length;
            var outputSize = new FileInfo(tempOutputPath).Length;
            if (outputSize >= inputSize)
            {
                TryDeleteFile(tempOutputPath);
                throw new InvalidOperationException("The selected settings did not produce a smaller file. The source is likely already efficiently encoded for the requested quality guard.");
            }

            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }

            File.Move(tempOutputPath, outputPath);

            if (progress != null)
            {
                progress.Report(new CompressionProgress
                {
                    Percentage = 100,
                    StatusText = "Compression complete",
                    LogLine = "Created " + outputPath,
                });
            }

            var savedBytes = inputSize - outputSize;
            var savedPercent = inputSize > 0
                ? (int)Math.Round(savedBytes * 100.0 / inputSize, MidpointRounding.AwayFromZero)
                : 0;

            return new CompressionResult
            {
                OutputPath = outputPath,
                Message = string.Format(
                    CultureInfo.InvariantCulture,
                    hasTrim
                        ? "Trimmed and compressed successfully. Saved {0} ({1}%)."
                        : "Compression complete. Saved {0} ({1}%).",
                    AudioFileInfo.FormatByteSize(savedBytes),
                    savedPercent),
                WarningMessage = plan.WarningMessage,
            };
        }

        private AudioFileInfo InspectWithFfprobe(string ffprobePath, string inputPath, CancellationToken cancellationToken)
        {
            var json = RunProcess(
                ffprobePath,
                "-v error -print_format json -show_format -show_streams " + Quote(inputPath),
                cancellationToken,
                new[] { 0 },
                true);

            var serializer = new JavaScriptSerializer();
            var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null)
            {
                throw new InvalidOperationException("FFprobe returned an unexpected response.");
            }

            var streams = GetArray(root, "streams");
            IDictionary audioStream = null;
            foreach (var stream in streams)
            {
                var dictionary = stream as IDictionary;
                if (dictionary == null)
                {
                    continue;
                }

                var codecType = GetString(dictionary, "codec_type");
                if (string.Equals(codecType, "audio", StringComparison.OrdinalIgnoreCase))
                {
                    audioStream = dictionary;
                    break;
                }
            }

            var format = GetDictionary(root, "format");
            var info = new AudioFileInfo
            {
                InputPath = inputPath,
                FormatName = GetString(format, "format_name"),
                CodecName = GetString(audioStream, "codec_name"),
                SampleRateHz = GetInt(audioStream, "sample_rate"),
                Channels = GetInt(audioStream, "channels"),
                BitrateKbps = ConvertBitrateToKbpsNullable(GetString(audioStream, "bit_rate")) ?? ConvertBitrateToKbpsNullable(GetString(format, "bit_rate")),
                DurationSeconds = GetDouble(format, "duration"),
                FileSizeBytes = GetLong(format, "size"),
            };

            if (info.FileSizeBytes <= 0)
            {
                info.FileSizeBytes = new FileInfo(inputPath).Length;
            }

            return info;
        }

        private AudioFileInfo InspectWithFfmpeg(string ffmpegPath, string inputPath, CancellationToken cancellationToken)
        {
            var banner = RunProcess(
                ffmpegPath,
                "-hide_banner -i " + Quote(inputPath),
                cancellationToken,
                new[] { 0, 1 },
                false);

            var durationMatch = DurationRegex.Match(banner);
            var formatMatch = InputFormatRegex.Match(banner);
            var audioMatch = AudioStreamRegex.Match(banner);

            if (!audioMatch.Success)
            {
                throw new InvalidOperationException("The selected file does not contain an audio stream that FFmpeg can decode.");
            }

            var bitrateMatch = Regex.Match(banner, @"bitrate:\s*(?<bitrate>\d+)\s*kb/s");
            var info = new AudioFileInfo
            {
                InputPath = inputPath,
                FormatName = formatMatch.Success ? formatMatch.Groups["format"].Value.Trim() : Path.GetExtension(inputPath).Trim('.'),
                CodecName = audioMatch.Groups["codec"].Value.Trim(),
                SampleRateHz = ParseInt(audioMatch.Groups["sampleRate"].Value),
                Channels = ParseChannelCount(audioMatch.Groups["channels"].Value),
                BitrateKbps = ParseNullableInt(audioMatch.Groups["bitrate"].Value) ?? ParseNullableInt(bitrateMatch.Groups["bitrate"].Value),
                DurationSeconds = ParseDuration(durationMatch),
                FileSizeBytes = new FileInfo(inputPath).Length,
            };

            return info;
        }

        private string BuildCompressionArguments(
            string inputPath,
            string outputPath,
            string encoderArguments,
            bool hasTrim,
            double trimStartSeconds,
            double trimEndSeconds)
        {
            var arguments = new List<string>
            {
                "-y",
                "-hide_banner",
                "-loglevel",
                "error",
                "-nostats",
                "-progress",
                "pipe:1",
                "-threads",
                "0",
                "-i",
                Quote(inputPath),
            };

            if (hasTrim)
            {
                arguments.Add("-ss");
                arguments.Add(FormatSeconds(trimStartSeconds));
                arguments.Add("-t");
                arguments.Add(FormatSeconds(trimEndSeconds - trimStartSeconds));
            }

            arguments.Add("-map");
            arguments.Add("0:a:0");
            arguments.Add("-map_metadata");
            arguments.Add("0");
            arguments.Add("-vn");
            arguments.Add("-sn");
            arguments.Add("-dn");
            arguments.Add(encoderArguments);
            arguments.Add(Quote(outputPath));
            return string.Join(" ", arguments);
        }

        private string BuildLossyEncoderArguments(string extension, AudioFileInfo info, int targetBitrate)
        {
            switch (extension)
            {
                case ".mp3":
                    return "-c:a libmp3lame -b:a " + targetBitrate.ToString(CultureInfo.InvariantCulture) + "k -id3v2_version 3";
                case ".m4a":
                case ".m4b":
                case ".mp4":
                case ".aac":
                    return "-c:a aac -b:a " + targetBitrate.ToString(CultureInfo.InvariantCulture) + "k";
                case ".ogg":
                    if (info.CodecName != null && info.CodecName.IndexOf("opus", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return "-c:a libopus -b:a " + targetBitrate.ToString(CultureInfo.InvariantCulture) + "k -vbr on -application audio";
                    }

                    return "-c:a libvorbis -b:a " + targetBitrate.ToString(CultureInfo.InvariantCulture) + "k";
                case ".opus":
                    return "-c:a libopus -b:a " + targetBitrate.ToString(CultureInfo.InvariantCulture) + "k -vbr on -application audio";
                case ".wma":
                    return "-c:a wmav2 -b:a " + targetBitrate.ToString(CultureInfo.InvariantCulture) + "k";
                case ".mp2":
                    return "-c:a mp2 -b:a " + targetBitrate.ToString(CultureInfo.InvariantCulture) + "k";
                default:
                    return string.Empty;
            }
        }

        private static int GetProtectedFloor(string extension, AudioFileInfo info, int inputBitrate)
        {
            var stereo = info.Channels <= 1 ? 1 : 2;
            var highSampleRate = info.SampleRateHz >= 48000;

            switch (extension)
            {
                case ".mp3":
                    return stereo == 1 ? 96 : highSampleRate ? 192 : 160;
                case ".m4a":
                case ".m4b":
                case ".mp4":
                case ".aac":
                case ".wma":
                case ".ogg":
                    return stereo == 1 ? 80 : highSampleRate ? 160 : 128;
                case ".opus":
                    return stereo == 1 ? 64 : 96;
                case ".mp2":
                    return stereo == 1 ? 112 : 160;
                default:
                    return Math.Max(64, inputBitrate / 2);
            }
        }

        private static int GetAbsoluteFloor(string extension, AudioFileInfo info, int inputBitrate)
        {
            switch (extension)
            {
                case ".opus":
                    return info.Channels <= 1 ? 24 : 48;
                case ".m4a":
                case ".m4b":
                case ".mp4":
                case ".aac":
                case ".ogg":
                case ".wma":
                    return info.Channels <= 1 ? 48 : 64;
                case ".mp3":
                case ".mp2":
                    return info.Channels <= 1 ? 56 : 80;
                default:
                    return Math.Max(32, inputBitrate / 4);
            }
        }

        private static int EstimateBitrate(AudioFileInfo info)
        {
            if (info.DurationSeconds <= 0 || info.FileSizeBytes <= 0)
            {
                return 0;
            }

            return (int)Math.Round((info.FileSizeBytes * 8d / 1000d) / info.DurationSeconds, MidpointRounding.AwayFromZero);
        }

        private static int ConvertBitrateToKbps(string bitRateString)
        {
            long bitRate;
            if (!long.TryParse(bitRateString, NumberStyles.Integer, CultureInfo.InvariantCulture, out bitRate) || bitRate <= 0)
            {
                return 0;
            }

            return (int)Math.Round(bitRate / 1000d, MidpointRounding.AwayFromZero);
        }

        private static int? ConvertBitrateToKbpsNullable(string bitRateString)
        {
            var bitrate = ConvertBitrateToKbps(bitRateString);
            return bitrate > 0 ? (int?)bitrate : null;
        }

        private static int? ParseNullableInt(string value)
        {
            var result = ParseInt(value);
            return result > 0 ? (int?)result : null;
        }

        private static int ParseInt(string value)
        {
            int result;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ? result : 0;
        }

        private static double ParseDuration(Match match)
        {
            if (!match.Success)
            {
                return 0;
            }

            var hours = ParseInt(match.Groups["hours"].Value);
            var minutes = ParseInt(match.Groups["minutes"].Value);
            double seconds;
            if (!double.TryParse(match.Groups["seconds"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
            {
                seconds = 0;
            }

            return new TimeSpan(0, hours, minutes, 0).TotalSeconds + seconds;
        }

        private static int ParseChannelCount(string channelText)
        {
            if (string.IsNullOrWhiteSpace(channelText))
            {
                return 0;
            }

            var normalized = channelText.ToLowerInvariant();
            if (normalized.Contains("mono"))
            {
                return 1;
            }

            if (normalized.Contains("stereo"))
            {
                return 2;
            }

            if (normalized.Contains("5.1"))
            {
                return 6;
            }

            if (normalized.Contains("7.1"))
            {
                return 8;
            }

            var match = Regex.Match(normalized, @"(?<count>\d+)\s*channels?");
            return match.Success ? ParseInt(match.Groups["count"].Value) : 0;
        }

        private static int RoundToStep(double value, int step)
        {
            if (value <= 0)
            {
                return step;
            }

            return (int)(Math.Round(value / step, MidpointRounding.AwayFromZero) * step);
        }

        private static int MapValue(int value, int sourceMin, int sourceMax, int targetMin, int targetMax)
        {
            if (sourceMax <= sourceMin)
            {
                return targetMin;
            }

            var ratio = (value - sourceMin) / (double)(sourceMax - sourceMin);
            return (int)Math.Round(targetMin + ((targetMax - targetMin) * ratio), MidpointRounding.AwayFromZero);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        private static void ConsumeWaveformSample(
            short sample,
            float[] peaks,
            ref int peakIndex,
            ref int samplesInPeak,
            ref short maxSample,
            int samplesPerPeak)
        {
            var absolute = sample == short.MinValue ? short.MaxValue : (short)Math.Abs(sample);
            if (absolute > maxSample)
            {
                maxSample = absolute;
            }

            samplesInPeak++;
            if (samplesInPeak >= samplesPerPeak && peakIndex < peaks.Length)
            {
                peaks[peakIndex] = maxSample / 32768f;
                peakIndex++;
                samplesInPeak = 0;
                maxSample = 0;
            }
        }

        private static void NormalizeWaveform(float[] peaks)
        {
            if (peaks == null || peaks.Length == 0)
            {
                return;
            }

            float max = 0;
            for (var i = 0; i < peaks.Length; i++)
            {
                if (peaks[i] > max)
                {
                    max = peaks[i];
                }
            }

            if (max <= 0.001f)
            {
                return;
            }

            for (var i = 0; i < peaks.Length; i++)
            {
                peaks[i] = Math.Min(1f, peaks[i] / max);
            }
        }

        private static bool TryGetTrimRange(AudioFileInfo info, CompressionOptions options, out double trimStartSeconds, out double trimEndSeconds)
        {
            trimStartSeconds = 0;
            trimEndSeconds = info != null ? info.DurationSeconds : 0;

            if (info == null || options == null || info.DurationSeconds <= 0)
            {
                return false;
            }

            if (options.TrimStartSeconds.HasValue)
            {
                trimStartSeconds = ClampDouble(options.TrimStartSeconds.Value, 0, info.DurationSeconds);
            }

            if (options.TrimEndSeconds.HasValue)
            {
                trimEndSeconds = ClampDouble(options.TrimEndSeconds.Value, 0, info.DurationSeconds);
            }

            if (trimEndSeconds <= trimStartSeconds + 0.05)
            {
                throw new InvalidOperationException("End time must be greater than start time.");
            }

            return trimStartSeconds > 0.05 || trimEndSeconds < info.DurationSeconds - 0.05;
        }

        private static double ClampDouble(double value, double min, double max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        private static void ParseProgressLine(string line, double durationSeconds, IProgress<CompressionProgress> progress)
        {
            if (progress == null)
            {
                return;
            }

            if (line.StartsWith("out_time_ms=", StringComparison.OrdinalIgnoreCase))
            {
                long microseconds;
                if (long.TryParse(line.Substring("out_time_ms=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out microseconds) && durationSeconds > 0)
                {
                    var seconds = microseconds / 1000000d;
                    var percentage = (int)Math.Round((seconds / durationSeconds) * 100, MidpointRounding.AwayFromZero);
                    if (percentage > 99)
                    {
                        percentage = 99;
                    }

                    progress.Report(new CompressionProgress
                    {
                        Percentage = percentage,
                        StatusText = "Compressing " + percentage.ToString(CultureInfo.InvariantCulture) + "%",
                    });
                }
            }
            else if (line.StartsWith("progress=end", StringComparison.OrdinalIgnoreCase))
            {
                progress.Report(new CompressionProgress
                {
                    Percentage = 100,
                    StatusText = "Finalizing output",
                });
            }
        }

        private static void ParseYoutubeImportProgress(string line, IProgress<CompressionProgress> progress)
        {
            if (progress == null || string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            if (line.StartsWith("[download]", StringComparison.OrdinalIgnoreCase))
            {
                if (line.IndexOf("Destination", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    progress.Report(new CompressionProgress
                    {
                        IsIndeterminate = true,
                        StatusText = "Preparing YouTube download",
                        LogLine = line,
                    });
                    return;
                }

                var match = YoutubeDownloadPercentRegex.Match(line);
                if (match.Success)
                {
                    double percentValue;
                    if (double.TryParse(match.Groups["percent"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out percentValue))
                    {
                        var percentage = Clamp((int)Math.Round(percentValue, MidpointRounding.AwayFromZero), 0, 99);
                        progress.Report(new CompressionProgress
                        {
                            Percentage = percentage,
                            StatusText = "Downloading from YouTube",
                        });
                    }

                    return;
                }

                if (line.IndexOf("already been downloaded", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    progress.Report(new CompressionProgress
                    {
                        Percentage = 100,
                        StatusText = "Using existing YouTube download",
                        LogLine = line,
                    });
                }

                return;
            }

            if (line.StartsWith("[ExtractAudio]", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("[ffmpeg]", StringComparison.OrdinalIgnoreCase) ||
                line.IndexOf("Post-process", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                progress.Report(new CompressionProgress
                {
                    IsIndeterminate = true,
                    StatusText = "Extracting MP3 audio",
                    LogLine = line,
                });
                return;
            }

            if (line.IndexOf("Deleting original file", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                progress.Report(new CompressionProgress
                {
                    IsIndeterminate = true,
                    StatusText = "Cleaning up temporary video",
                    LogLine = line,
                });
            }
        }

        private string RunProcess(string fileName, string arguments, CancellationToken cancellationToken, int[] expectedExitCodes, bool readStdOut)
        {
            using (var process = new Process())
            using (cancellationToken.Register(() => TryKillProcess(process)))
            {
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };

                if (!process.Start())
                {
                    throw new InvalidOperationException("Unable to start process: " + fileName);
                }

                var standardOutput = process.StandardOutput.ReadToEnd();
                var standardError = process.StandardError.ReadToEnd();
                process.WaitForExit();

                if (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                if (Array.IndexOf(expectedExitCodes, process.ExitCode) < 0)
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(standardError)
                        ? "Process exited with code " + process.ExitCode.ToString(CultureInfo.InvariantCulture)
                        : standardError.Trim());
                }

                return readStdOut ? standardOutput : standardError;
            }
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string FormatSeconds(double seconds)
        {
            if (seconds < 0)
            {
                seconds = 0;
            }

            return seconds.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private string ResolveToolPath(string fileName)
        {
            var localCandidate = Path.Combine(_applicationFolder, fileName);
            if (File.Exists(localCandidate))
            {
                return localCandidate;
            }

            var pathValue = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            var folders = pathValue.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var folder in folders)
            {
                try
                {
                    var candidate = Path.Combine(folder.Trim(), fileName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
                }
            }

            return null;
        }

        private string ResolveYoutubeImportToolPath()
        {
            return ResolveToolPath("yt-dlp.exe");
        }

        private static string FormatYoutubeImportError(string lastMeaningfulLine, int exitCode)
        {
            var fallback = "yt-dlp exited with code " + exitCode.ToString(CultureInfo.InvariantCulture) + ".";
            if (string.IsNullOrWhiteSpace(lastMeaningfulLine))
            {
                return fallback;
            }

            var message = lastMeaningfulLine.Trim();
            var lowerMessage = message.ToLowerInvariant();
            if (lowerMessage.Contains("this video is not available") ||
                lowerMessage.Contains("video unavailable") ||
                lowerMessage.Contains("sign in to confirm") ||
                lowerMessage.Contains("private video") ||
                lowerMessage.Contains("members-only"))
            {
                return message + Environment.NewLine + Environment.NewLine +
                    "The app sent a direct YouTube video URL to yt-dlp, but YouTube did not provide downloadable audio. Update yt-dlp.exe, then try again. If the video needs sign-in, age verification, membership access, or is blocked in your region, choose a publicly available YouTube video.";
            }

            return message;
        }

        private static string ResolveYoutubeImportOutputPath(string outputFolder, string stamp)
        {
            if (string.IsNullOrWhiteSpace(outputFolder) || string.IsNullOrWhiteSpace(stamp) || !Directory.Exists(outputFolder))
            {
                return null;
            }

            try
            {
                var files = Directory.GetFiles(outputFolder, "youtube-" + stamp + "-*.mp3");
                var newestPath = null as string;
                var newestTimestamp = DateTime.MinValue;

                foreach (var filePath in files)
                {
                    var lastWriteTime = File.GetLastWriteTimeUtc(filePath);
                    if (newestPath == null || lastWriteTime > newestTimestamp)
                    {
                        newestPath = filePath;
                        newestTimestamp = lastWriteTime;
                    }
                }

                return newestPath;
            }
            catch
            {
                return null;
            }
        }

        private static string EnsureUniquePath(string outputPath)
        {
            if (!File.Exists(outputPath))
            {
                return outputPath;
            }

            var folder = Path.GetDirectoryName(outputPath);
            var name = Path.GetFileNameWithoutExtension(outputPath);
            var extension = Path.GetExtension(outputPath);
            var index = 2;
            var candidate = outputPath;

            while (File.Exists(candidate))
            {
                candidate = Path.Combine(folder, name + "-" + index.ToString(CultureInfo.InvariantCulture) + extension);
                index++;
            }

            return candidate;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        private static void CleanupYoutubeImportArtifacts(string outputFolder, string stamp)
        {
            if (string.IsNullOrWhiteSpace(outputFolder) || string.IsNullOrWhiteSpace(stamp) || !Directory.Exists(outputFolder))
            {
                return;
            }

            try
            {
                var files = Directory.GetFiles(outputFolder, "youtube-" + stamp + "-*");
                foreach (var filePath in files)
                {
                    TryDeleteFile(filePath);
                }
            }
            catch
            {
            }
        }

        private static void TryKillProcess(Process process)
        {
            try
            {
                if (process != null && !process.HasExited)
                {
                    process.Kill();
                }
            }
            catch
            {
            }
        }

        private static IDictionary GetDictionary(IDictionary dictionary, string key)
        {
            return dictionary != null && dictionary.Contains(key) ? dictionary[key] as IDictionary : null;
        }

        private static object[] GetArray(IDictionary dictionary, string key)
        {
            if (dictionary == null || !dictionary.Contains(key))
            {
                return new object[0];
            }

            var arrayList = dictionary[key] as ArrayList;
            return arrayList != null ? arrayList.ToArray() : new object[0];
        }

        private static string GetString(IDictionary dictionary, string key)
        {
            if (dictionary == null || !dictionary.Contains(key) || dictionary[key] == null)
            {
                return string.Empty;
            }

            return Convert.ToString(dictionary[key], CultureInfo.InvariantCulture);
        }

        private static int GetInt(IDictionary dictionary, string key)
        {
            return ParseInt(GetString(dictionary, key));
        }

        private static double GetDouble(IDictionary dictionary, string key)
        {
            double result;
            return double.TryParse(GetString(dictionary, key), NumberStyles.Float, CultureInfo.InvariantCulture, out result)
                ? result
                : 0;
        }

        private static long GetLong(IDictionary dictionary, string key)
        {
            long result;
            return long.TryParse(GetString(dictionary, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out result)
                ? result
                : 0;
        }
    }
}
