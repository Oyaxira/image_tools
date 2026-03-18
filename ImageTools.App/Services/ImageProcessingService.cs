using ImageMagick;
using System.Collections.Concurrent;
using System.IO;

namespace ImageTools.App.Services;

internal sealed class ImageProcessingService
{
    private static readonly HashSet<string> ScannableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".bmp",
        ".tif",
        ".tiff",
        ".webp",
        ".avif"
    };

    private static readonly HashSet<string> FormatSourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".bmp",
        ".tif",
        ".tiff"
    };

    private static readonly HashSet<string> ThumbnailSourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".bmp",
        ".tif",
        ".tiff"
    };

    public IReadOnlyList<string> ScanFiles(string folderPath, bool includeSubfolders)
    {
        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

        return Directory
            .EnumerateFiles(folderPath, "*.*", option)
            .Where(file => ScannableExtensions.Contains(Path.GetExtension(file)))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<string> FilterFormatSourceFiles(IReadOnlyList<string> inputFiles)
    {
        return inputFiles
            .Where(file => FormatSourceExtensions.Contains(Path.GetExtension(file)))
            .ToArray();
    }

    public IReadOnlyList<string> FilterThumbnailTargetFiles(IReadOnlyList<string> inputFiles, bool skipExisting)
    {
        return inputFiles
            .Where(file => ThumbnailSourceExtensions.Contains(Path.GetExtension(file)))
            .Where(file => !skipExisting || !File.Exists(GetThumbnailOutputPath(file)))
            .ToArray();
    }

    public IReadOnlyList<string> FilterFormatTargetFiles(IReadOnlyList<string> inputFiles, bool skipExisting)
    {
        return inputFiles
            .Where(file => FormatSourceExtensions.Contains(Path.GetExtension(file)))
            .Where(file => !skipExisting || !HasExistingFormatOutput(file))
            .ToArray();
    }

    public async Task<ProcessingSummary> GenerateThumbnailsAsync(
        IReadOnlyList<string> inputFiles,
        int thumbnailSize,
        bool skipExisting,
        IProgress<ProcessingUpdate> progress,
        CancellationToken cancellationToken)
    {
        return await ProcessFilesAsync(
            inputFiles,
            progress,
            cancellationToken,
            file => GenerateThumbnail(file, thumbnailSize, skipExisting));
    }

    public async Task<ProcessingSummary> GenerateFormatsAsync(
        IReadOnlyList<string> inputFiles,
        int avifQuality,
        int webpQuality,
        bool skipExisting,
        IProgress<ProcessingUpdate> progress,
        CancellationToken cancellationToken)
    {
        return await ProcessFilesAsync(
            inputFiles,
            progress,
            cancellationToken,
            file => GenerateFormats(file, avifQuality, webpQuality, skipExisting));
    }

    private static async Task<ProcessingSummary> ProcessFilesAsync(
        IReadOnlyList<string> inputFiles,
        IProgress<ProcessingUpdate> progress,
        CancellationToken cancellationToken,
        Action<string> fileAction)
    {
        var successCount = 0;
        var skippedOrFailedCount = 0;
        var completedCount = 0;
        var messages = new ConcurrentQueue<string>();
        var parallelOptions = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1)
        };

        await Parallel.ForEachAsync(inputFiles, parallelOptions, async (file, token) =>
        {
            var currentMessage = string.Empty;

            try
            {
                fileAction(file);
                Interlocked.Increment(ref successCount);
                currentMessage = $"成功: {Path.GetFileName(file)}";
                messages.Enqueue(currentMessage);
            }
            catch (SkipProcessingException skipException)
            {
                Interlocked.Increment(ref skippedOrFailedCount);
                currentMessage = $"跳过: {Path.GetFileName(file)} - {skipException.Message}";
                messages.Enqueue(currentMessage);
            }
            catch (OperationCanceledException)
            {
                currentMessage = $"取消: {Path.GetFileName(file)}";
                messages.Enqueue(currentMessage);
                throw;
            }
            catch (Exception exception)
            {
                Interlocked.Increment(ref skippedOrFailedCount);
                currentMessage = $"失败: {Path.GetFileName(file)} - {exception.Message}";
                messages.Enqueue(currentMessage);
            }
            finally
            {
                var current = Interlocked.Increment(ref completedCount);
                progress.Report(new ProcessingUpdate(current, inputFiles.Count, successCount, skippedOrFailedCount, currentMessage));
            }

            await Task.CompletedTask;
        });

        return new ProcessingSummary(successCount, skippedOrFailedCount, messages.ToArray());
    }

    private static void GenerateThumbnail(string inputPath, int thumbnailSize, bool skipExisting)
    {
        var outputPath = GetThumbnailOutputPath(inputPath);

        EnsureOutputWritable(outputPath, skipExisting);

        using var image = new MagickImage(inputPath);
        image.AutoOrient();
        ResizeToLongestEdge(image, thumbnailSize);
        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaOption.Remove);
        image.Format = MagickFormat.Jpeg;
        image.Write(outputPath);
    }

    private static void GenerateFormats(string inputPath, int avifQuality, int webpQuality, bool skipExisting)
    {
        var (avifPath, webpPath) = GetFormatOutputPaths(inputPath);

        if (string.Equals(inputPath, avifPath, StringComparison.OrdinalIgnoreCase)
            || string.Equals(inputPath, webpPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new SkipProcessingException("源文件与目标文件路径相同，已跳过该格式文件。") ;
        }

        EnsureOutputWritable(avifPath, skipExisting);
        EnsureOutputWritable(webpPath, skipExisting);

        using var image = new MagickImage(inputPath);
        image.AutoOrient();

        using (var avifImage = image.Clone())
        {
            avifImage.Quality = (uint)avifQuality;
            avifImage.Format = MagickFormat.Avif;
            avifImage.Write(avifPath);
        }

        using var webpImage = image.Clone();
        webpImage.Quality = (uint)webpQuality;
        webpImage.Format = MagickFormat.WebP;
        webpImage.Write(webpPath);
    }

    private static void ResizeToLongestEdge(MagickImage image, int longestEdge)
    {
        var longestEdgeValue = (uint)longestEdge;

        if (image.Width <= longestEdgeValue && image.Height <= longestEdgeValue)
        {
            return;
        }

        var ratio = image.Width >= image.Height
            ? longestEdge / (double)image.Width
            : longestEdge / (double)image.Height;

        var width = (uint)Math.Max(1, (int)Math.Round(image.Width * ratio));
        var height = (uint)Math.Max(1, (int)Math.Round(image.Height * ratio));

        image.Resize(width, height);
    }

    private static string GetThumbnailOutputPath(string inputPath)
    {
        var directory = Path.GetDirectoryName(inputPath) ?? throw new InvalidOperationException("找不到源文件目录。");
        var filename = Path.GetFileNameWithoutExtension(inputPath);
        return Path.Combine(directory, $"{filename}_proc.jpg");
    }

    private static (string AvifPath, string WebpPath) GetFormatOutputPaths(string inputPath)
    {
        var directory = Path.GetDirectoryName(inputPath) ?? throw new InvalidOperationException("找不到源文件目录。");
        var filename = Path.GetFileNameWithoutExtension(inputPath);
        return (
            Path.Combine(directory, $"{filename}.avif"),
            Path.Combine(directory, $"{filename}.webp"));
    }

    private static bool HasExistingFormatOutput(string inputPath)
    {
        var (avifPath, webpPath) = GetFormatOutputPaths(inputPath);
        return File.Exists(avifPath) || File.Exists(webpPath);
    }

    private static void EnsureOutputWritable(string outputPath, bool skipExisting)
    {
        if (!File.Exists(outputPath))
        {
            return;
        }

        if (skipExisting)
        {
            throw new SkipProcessingException("目标文件已存在");
        }

        File.Delete(outputPath);
    }

    private sealed class SkipProcessingException(string message) : Exception(message);
}

internal sealed record ProcessingUpdate(
    int CompletedCount,
    int TotalCount,
    int SuccessCount,
    int FailureOrSkippedCount,
    string LatestMessage);

internal sealed record ProcessingSummary(
    int SuccessCount,
    int FailureOrSkippedCount,
    IReadOnlyList<string> Messages);