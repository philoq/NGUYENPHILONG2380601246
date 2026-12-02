using System.Buffers;
using SkiaSharp;

namespace TravelPlannerAPI.Services;

public sealed class UploadLimitException(string message) : Exception(message);

// Originals never enter wwwroot. Decode and re-encode before any file or DB write.
public static class SafeImageUpload
{
    public const int MaxImages = 10;
    public const long MaxImageBytes = 8 * 1024 * 1024;
    public const long MaxBatchBytes = 30 * 1024 * 1024;
    public const long RequestBytes = 35 * 1024 * 1024;
    private static readonly SemaphoreSlim DecodeGate = new(2, 2);

    public static async Task<PreparedImages> Prepare(IEnumerable<IFormFile>? source, int maxCount = MaxImages, CancellationToken ct = default)
    {
        var files = source?.ToArray() ?? [];
        if (files.Length > maxCount) throw new UploadLimitException($"Chỉ được tải tối đa {maxCount} ảnh trong lượt này.");
        if (files.Any(f => f.Length <= 0)) throw new ArgumentException("Ảnh tải lên không được rỗng.");
        if (files.Any(f => f.Length > MaxImageBytes) || files.Sum(f => f.Length) > MaxBatchBytes)
            throw new UploadLimitException("Mỗi ảnh tối đa 8 MB; tổng ảnh mỗi lượt tối đa 30 MB.");
        var prepared = new List<byte[]>();
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            var expected = extension switch { ".jpg" or ".jpeg" => "JPEG", ".png" => "PNG", ".webp" => "WEBP", _ => "" };
            if (expected == "") throw new ArgumentException("Chỉ nhận ảnh JPG, PNG hoặc WebP; không nhận SVG hay tệp thực thi.");
            await DecodeGate.WaitAsync(ct);
            try {
                using var input = new MemoryStream();
                await using (var stream = file.OpenReadStream())
                {
                    var buffer = ArrayPool<byte>.Shared.Rent(81920);
                    try {
                        int read;
                        while ((read = await stream.ReadAsync(buffer.AsMemory(), ct)) > 0)
                        {
                            if (input.Length + read > MaxImageBytes) throw new UploadLimitException("Ảnh vượt giới hạn 8 MB.");
                            await input.WriteAsync(buffer.AsMemory(0, read), ct);
                        }
                    } finally { ArrayPool<byte>.Shared.Return(buffer); }
                }
                if (input.Length != file.Length) throw new ArgumentException("Độ dài tệp ảnh không hợp lệ.");
                using var codec = SKCodec.Create(new SKMemoryStream(input.ToArray()));
                if (codec == null) throw new ArgumentException("Tệp không phải ảnh hợp lệ hoặc đã bị hỏng.");
                var actual = codec.EncodedFormat switch { SKEncodedImageFormat.Jpeg => "JPEG", SKEncodedImageFormat.Png => "PNG", SKEncodedImageFormat.Webp => "WEBP", _ => "" };
                if (actual != expected) throw new ArgumentException("Nội dung ảnh không khớp phần mở rộng tệp.");
                var mime = file.ContentType?.Trim().ToLowerInvariant();
                var actualMime = actual == "JPEG" ? "image/jpeg" : "image/" + actual.ToLowerInvariant();
                if (!string.IsNullOrEmpty(mime) && mime != "application/octet-stream" && mime != actualMime && !(expected == "JPEG" && mime == "image/jpg"))
                    throw new ArgumentException("Loại nội dung khai báo không khớp ảnh thực tế.");
                var info = codec.Info;
                if (info.Width <= 0 || info.Height <= 0 || info.Width > 8192 || info.Height > 8192 || (long)info.Width * info.Height > 20_000_000)
                    throw new UploadLimitException("Ảnh tối đa 20 triệu điểm ảnh, mỗi chiều không quá 8192 px.");
                using var bitmap = new SKBitmap(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
                if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
                    throw new ArgumentException("Tệp ảnh bị hỏng hoặc chưa tải đầy đủ.");
                var origin = codec.EncodedOrigin;
                var swap = (int)origin >= 5;
                var width = swap ? info.Height : info.Width;
                var height = swap ? info.Width : info.Height;
                var scale = Math.Min(1f, 2048f / Math.Max(width, height));
                using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale))));
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.White);
                canvas.Scale(scale);
                var matrix = origin switch {
                    SKEncodedOrigin.TopRight => new SKMatrix(-1,0,info.Width,0,1,0,0,0,1),
                    SKEncodedOrigin.BottomRight => new SKMatrix(-1,0,info.Width,0,-1,info.Height,0,0,1),
                    SKEncodedOrigin.BottomLeft => new SKMatrix(1,0,0,0,-1,info.Height,0,0,1),
                    SKEncodedOrigin.LeftTop => new SKMatrix(0,1,0,1,0,0,0,0,1),
                    SKEncodedOrigin.RightTop => new SKMatrix(0,-1,info.Height,1,0,0,0,0,1),
                    SKEncodedOrigin.RightBottom => new SKMatrix(0,-1,info.Height,-1,0,info.Width,0,0,1),
                    SKEncodedOrigin.LeftBottom => new SKMatrix(0,1,0,-1,0,info.Width,0,0,1),
                    _ => SKMatrix.Identity
                };
                canvas.Concat(matrix);
                using var image = SKImage.FromBitmap(bitmap);
                canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
                using var snapshot = surface.Snapshot();
                using var output = snapshot.Encode(SKEncodedImageFormat.Jpeg, 85);
                prepared.Add(output.ToArray());
            }
            finally { DecodeGate.Release(); }
        }
        return new PreparedImages(prepared);
    }

    internal static string Folder(string root, string category)
    {
        if (category is not ("avatars" or "posts" or "properties")) throw new ArgumentException("Invalid upload category.");
        return Path.GetFullPath(Path.Combine(root, "uploads", category));
    }
    public static void DeleteOwned(string root, string category, string? url)
    {
        var prefix = $"/uploads/{category}/";
        if (url == null || !url.StartsWith(prefix, StringComparison.Ordinal)) return;
        var name = url[prefix.Length..];
        if (name.Length == 0 || name.Contains('/') || name.Contains('\\') || name.Contains(':') || name is "." or "..") return;
        TryDelete(Path.Combine(Folder(root, category), name));
    }
    internal static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
}

public sealed class PreparedImages(List<byte[]> images) : IAsyncDisposable
{
    private readonly List<string> written = new();
    private bool committed;
    public int Count => images.Count;
    public async Task<string[]> Write(string root, string category, CancellationToken ct = default)
    {
        if (written.Count > 0) throw new InvalidOperationException("Image batch already written.");
        var directory = SafeImageUpload.Folder(root, category);
        var urls = new List<string>();
        if (images.Count > 0) Directory.CreateDirectory(directory);
        foreach (var image in images)
        {
            var name = Guid.NewGuid().ToString("N") + ".jpg";
            var path = Path.GetFullPath(Path.Combine(directory, name));
            if (!path.StartsWith(directory + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new InvalidOperationException("Upload path escaped its directory.");
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            written.Add(path);
            await stream.WriteAsync(image, ct);
            urls.Add($"/uploads/{category}/{name}");
        }
        return urls.ToArray();
    }
    public void Confirm() => committed = true;
    public ValueTask DisposeAsync()
    {
        if (!committed) foreach (var path in written) SafeImageUpload.TryDelete(path);
        return ValueTask.CompletedTask;
    }
}
