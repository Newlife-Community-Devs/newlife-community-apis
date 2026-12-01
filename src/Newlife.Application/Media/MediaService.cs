using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Newlife.Application.Common.Exceptions;
using Newlife.Application.Common.Interfaces;
using Newlife.Application.Common.Models;
using Newlife.Application.Media.DTOs;
using Newlife.Domain.Entities;
using Newlife.Application.Common.Searching;

namespace Newlife.Application.Media;

public sealed partial class MediaService(IAppDbContext db, IStorageProvider storage, ILogger<MediaService> logger)
{
    private static readonly Dictionary<string, string> ExtensionByContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp"
    };

    private const long MaxImageBytes = 5 * 1024 * 1024;

    [GeneratedRegex(@"^media/\d{4}/\d{2}/[0-9a-f]{32}\.(jpg|png|webp)$")]
    private static partial Regex KeyPattern();

    private static bool SignatureMatches(string contentType, byte[] head) => contentType switch
    {
        // JPEG: FF D8 FF
        "image/jpeg" => head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF,
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        "image/png" => head.Length >= 8
            && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47
            && head[4] == 0x0D && head[5] == 0x0A && head[6] == 0x1A && head[7] == 0x0A,
        // WebP: "RIFF"...."WEBP"
        "image/webp" => head.Length >= 12
            && head[0] == (byte)'R' && head[1] == (byte)'I' && head[2] == (byte)'F' && head[3] == (byte)'F'
            && head[8] == (byte)'W' && head[9] == (byte)'E' && head[10] == (byte)'B' && head[11] == (byte)'P',
        _ => false
    };

    public async Task<PresignedUpload> CreatePresignedUploadAsync(
        CreateUploadRequest request,
        CancellationToken cancellationToken)
    {
        if (!ExtensionByContentType.TryGetValue(request.ContentType, out var extension))
        {
            throw new BadRequestException(
                "media.invalid_content_type",
                "Only image/jpeg, image/png and image/webp uploads are allowed.");
        }

        var now = DateTime.UtcNow;
        var key = $"media/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}.{extension}";

        return await storage.CreatePresignedUploadAsync(key, request.ContentType, TimeSpan.FromMinutes(15), cancellationToken);
    }

    public async Task<MediaAssetResponse> RegisterAsync(
        RegisterMediaRequest request,
        CancellationToken cancellationToken)
    {
        if (!KeyPattern().IsMatch(request.Key))
        {
            throw new BadRequestException("media.invalid_key", "The media key is not valid.");
        }

        if (!ExtensionByContentType.TryGetValue(request.ContentType, out var expectedExtension) ||
            !request.Key.EndsWith($".{expectedExtension}", StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException(
                "media.invalid_content_type",
                "The content type does not match the uploaded key.");
        }

        if (await db.Set<MediaAsset>().AnyAsync(media => media.StorageKey == request.Key, cancellationToken))
        {
            throw new ConflictException("media.duplicate_key", "This media file was already registered.");
        }

        var stored = await storage.FindAsync(request.Key, cancellationToken);
        if (stored is null)
        {
            throw new BadRequestException("media.object_missing", "The uploaded object was not found.");
        }

        if (stored.SizeBytes > MaxImageBytes)
        {
            throw new BadRequestException(
                "media.too_large",
                $"Images must be {MaxImageBytes / (1024 * 1024)} MB or smaller.");
        }

        if (!SignatureMatches(request.ContentType, stored.Head))
        {
            throw new BadRequestException(
                "media.content_mismatch",
                "The uploaded file does not match the declared image type.");
        }

        var media = new MediaAsset
        {
            StorageKey = request.Key,
            Url = storage.GetPublicUrl(request.Key),
            FileName = request.FileName.Trim(),
            ContentType = request.ContentType,
            // The verified object size, not the client-declared value.
            SizeBytes = stored.SizeBytes,
            Title = string.IsNullOrWhiteSpace(request.Title) ? null : request.Title.Trim(),
            AltText = string.IsNullOrWhiteSpace(request.AltText) ? null : request.AltText.Trim()
        };

        db.Set<MediaAsset>().Add(media);
        await db.SaveChangesAsync(cancellationToken);

        return ToResponse(media);
    }

    public async Task<PagedResult<MediaAssetResponse>> ListAsync(
        MediaQuery query,
        CancellationToken cancellationToken)
    {
        IQueryable<MediaAsset> source = db.Set<MediaAsset>().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.FromSearch(query.Search);
            source = source.Where(media =>
                EF.Functions.Like(media.FileName.ToLower(), pattern, LikePattern.EscapeCharacter)
                || (media.Title != null && EF.Functions.Like(media.Title.ToLower(), pattern, LikePattern.EscapeCharacter))
                || (media.AltText != null && EF.Functions.Like(media.AltText.ToLower(), pattern, LikePattern.EscapeCharacter)));
        }

        var totalCount = await source.CountAsync(cancellationToken);
        var items = await source
            .OrderByDescending(media => media.CreatedAt)
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return PagedResult<MediaAssetResponse>.Create(
            items.Select(ToResponse).ToArray(),
            query.Page,
            query.PageSize,
            totalCount);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var media = await db.Set<MediaAsset>()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new NotFoundException("media.not_found", "Media asset was not found.");

        if (await db.Set<Event>().AnyAsync(evt => evt.BannerMediaId == id, cancellationToken))
        {
            throw new ConflictException("media.in_use", "This media asset is used as an event banner.");
        }

        try
        {
            await storage.DeleteAsync(media.StorageKey, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Failed to delete storage object {Key}", media.StorageKey);
        }

        db.Set<MediaAsset>().Remove(media);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static MediaAssetResponse ToResponse(MediaAsset media)
        => new(
            media.Id,
            media.Url,
            media.StorageKey,
            media.FileName,
            media.ContentType,
            media.SizeBytes,
            media.Title,
            media.AltText,
            media.CreatedAt);
}
