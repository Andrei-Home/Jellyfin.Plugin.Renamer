using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.Renamer.Engine;

/// <summary>
/// Default implementation of <see cref="ITokenResolver"/>.
/// </summary>
public class TokenResolver : ITokenResolver
{
    private static readonly Regex PartRegex = new(
        @"(?:^|[\s._\-\(\[])(?<type>cd|part|pt|disc|disk|dvd)\s*(?<num>[0-9]+)(?:$|[\s._\-\)\]])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IMediaSourceManager? _mediaSourceManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="TokenResolver"/> class.
    /// </summary>
    public TokenResolver()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TokenResolver"/> class with an optional media source manager.
    /// </summary>
    /// <param name="mediaSourceManager">Optional media source manager used to look up technical streams.</param>
    public TokenResolver(IMediaSourceManager? mediaSourceManager)
    {
        _mediaSourceManager = mediaSourceManager;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> ResolveTokens(BaseItem item)
    {
        return ResolveTokens(item, null);
    }

    /// <summary>
    /// Resolves metadata tokens for the specified item with optional explicit media streams.
    /// </summary>
    /// <param name="item">The Jellyfin library item.</param>
    /// <param name="mediaStreamsOverride">Optional explicit media streams.</param>
    /// <returns>A dictionary of token names and resolved string values.</returns>
    public IReadOnlyDictionary<string, string> ResolveTokens(BaseItem item, IReadOnlyList<MediaStream>? mediaStreamsOverride)
    {
        ArgumentNullException.ThrowIfNull(item);

        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Basic Metadata
        string title = item.Name ?? string.Empty;
        string originalTitle = !string.IsNullOrWhiteSpace(item.OriginalTitle) ? item.OriginalTitle : title;
        string year = item.ProductionYear?.ToString(CultureInfo.InvariantCulture)
                      ?? item.PremiereDate?.Year.ToString(CultureInfo.InvariantCulture)
                      ?? string.Empty;

        tokens["Title"] = title;
        tokens["OriginalTitle"] = originalTitle;
        tokens["Year"] = year;

        // External Identifiers
        tokens["ImdbId"] = GetProviderId(item, "Imdb", "imdb");
        tokens["TmdbId"] = GetProviderId(item, "Tmdb", "tmdb");
        tokens["TvdbId"] = GetProviderId(item, "Tvdb", "tvdb");

        // Specific Item Types (TV Episode, Season, Series, Movie)
        if (item is Episode episode)
        {
            Series? parentSeries = TryGetEpisodeSeries(episode);
            string seriesName = !string.IsNullOrWhiteSpace(episode.SeriesName)
                ? episode.SeriesName
                : parentSeries?.Name ?? string.Empty;

            int seasonNum = episode.ParentIndexNumber ?? TryGetAiredSeasonNumber(episode) ?? 1;
            int? epNum = episode.IndexNumber;
            int? epNumEnd = episode.IndexNumberEnd;

            string epStr = epNum.HasValue ? epNum.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
            if (epNum.HasValue && epNumEnd.HasValue && epNumEnd.Value > epNum.Value)
            {
                epStr = $"{epNum.Value:00}-E{epNumEnd.Value:00}";
            }

            string seriesYear = parentSeries?.ProductionYear?.ToString(CultureInfo.InvariantCulture)
                                ?? parentSeries?.PremiereDate?.Year.ToString(CultureInfo.InvariantCulture)
                                ?? year;

            if (string.IsNullOrEmpty(tokens["Year"]) && !string.IsNullOrEmpty(seriesYear))
            {
                tokens["Year"] = seriesYear;
            }

            string seasonStr = seasonNum.ToString(CultureInfo.InvariantCulture);
            tokens["SeriesName"] = seriesName;
            tokens["SeriesYear"] = seriesYear;
            tokens["SeasonNumber"] = seasonStr;
            tokens["Season"] = seasonStr;
            tokens["EpisodeNumber"] = epStr;
            tokens["Episode"] = epStr;
            tokens["EpisodeTitle"] = episode.Name ?? string.Empty;
        }
        else if (item is Season season)
        {
            Series? parentSeries = TryGetSeasonSeries(season);
            string seriesName = !string.IsNullOrWhiteSpace(season.SeriesName)
                ? season.SeriesName
                : parentSeries?.Name ?? string.Empty;
            int seasonNum = season.IndexNumber ?? 1;
            string seasonStr = seasonNum.ToString(CultureInfo.InvariantCulture);

            tokens["SeriesName"] = seriesName;
            tokens["SeasonNumber"] = seasonStr;
            tokens["Season"] = seasonStr;
        }
        else if (item is Series series)
        {
            tokens["SeriesName"] = series.Name ?? string.Empty;
        }
        else if (item is Movie movie)
        {
            if (!string.IsNullOrWhiteSpace(movie.CollectionName))
            {
                tokens["CollectionName"] = movie.CollectionName;
            }
        }

        // Multi-part detection (e.g. cd1, part1, disc1)
        if (TryExtractPartInfo(item, out var partType, out var partNumber))
        {
            tokens["PartType"] = partType;
            tokens["PartNumber"] = partNumber;
            tokens["PartSuffix"] = $"{partType}{partNumber}";
        }

        // Technical / MediaStream tokens
        PopulateMediaInfoTokens(item, tokens, mediaStreamsOverride);

        return tokens;
    }

    private static Series? TryGetEpisodeSeries(Episode episode)
    {
        try
        {
            return BaseItem.LibraryManager != null ? episode.Series : null;
        }
        catch
        {
            return null;
        }
    }

    private static int? TryGetAiredSeasonNumber(Episode episode)
    {
        try
        {
            return episode.AiredSeasonNumber;
        }
        catch
        {
            return null;
        }
    }

    private static Series? TryGetSeasonSeries(Season season)
    {
        try
        {
            return BaseItem.LibraryManager != null ? season.Series : null;
        }
        catch
        {
            return null;
        }
    }

    private void PopulateMediaInfoTokens(BaseItem item, Dictionary<string, string> tokens, IReadOnlyList<MediaStream>? mediaStreamsOverride)
    {
        if (item is not Video video)
        {
            return;
        }

        IReadOnlyList<MediaStream>? streams = mediaStreamsOverride;
        if (streams == null)
        {
            try
            {
                if (_mediaSourceManager != null)
                {
                    streams = _mediaSourceManager.GetMediaStreams(video.Id);
                }
                else if (BaseItem.MediaSourceManager != null)
                {
                    streams = video.GetMediaStreams();
                }
            }
            catch
            {
                streams = null;
            }
        }

        if (streams == null || streams.Count == 0)
        {
            if (video.Width > 0 || video.Height > 0)
            {
                tokens["Resolution"] = GetResolutionString(video.Width, video.Height);
            }

            return;
        }

        var videoStream = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        if (videoStream != null)
        {
            tokens["Resolution"] = GetResolutionString(videoStream.Width, videoStream.Height);
            tokens["VideoCodec"] = NormalizeVideoCodec(videoStream.Codec);
            tokens["DynamicRange"] = GetDynamicRange(videoStream);
        }

        var audioStream = streams.FirstOrDefault(s => s.Type == MediaStreamType.Audio);
        if (audioStream != null)
        {
            tokens["AudioCodec"] = NormalizeAudioCodec(audioStream.Codec);
            tokens["AudioChannels"] = GetAudioChannels(audioStream.Channels);
        }
    }

    private static string GetResolutionString(int? width, int? height)
    {
        if (!width.HasValue && !height.HasValue)
        {
            return string.Empty;
        }

        int w = width ?? 0;
        int h = height ?? 0;

        if (w >= 3800 || h >= 2000)
        {
            return "2160p";
        }
        if (w >= 1900 || h >= 1000)
        {
            return "1080p";
        }
        if (w >= 1200 || h >= 700)
        {
            return "720p";
        }
        if (w >= 700 || h >= 460)
        {
            return "480p";
        }

        return "SD";
    }

    private static string NormalizeVideoCodec(string? codec)
    {
        if (string.IsNullOrWhiteSpace(codec))
        {
            return string.Empty;
        }

        return codec.ToLowerInvariant() switch
        {
            "hevc" or "h265" => "HEVC",
            "h264" or "avc" => "H264",
            "av1" => "AV1",
            "vp9" => "VP9",
            "vc1" => "VC-1",
            "mpeg4" or "xvid" => "XviD",
            "mpeg2video" => "MPEG2",
            _ => codec.ToUpperInvariant()
        };
    }

    private static string NormalizeAudioCodec(string? codec)
    {
        if (string.IsNullOrWhiteSpace(codec))
        {
            return string.Empty;
        }

        return codec.ToLowerInvariant() switch
        {
            "truehd" => "TrueHD",
            "dts-hd ma" or "dts-hd" => "DTS-HD MA",
            "dts" or "dca" => "DTS",
            "eac3" or "ec-3" => "EAC3",
            "ac3" => "AC3",
            "aac" => "AAC",
            "flac" => "FLAC",
            "opus" => "Opus",
            "vorbis" => "Vorbis",
            "mp3" => "MP3",
            _ => codec.ToUpperInvariant()
        };
    }

    private static string GetAudioChannels(int? channels)
    {
        return channels switch
        {
            8 => "7.1",
            6 => "5.1",
            2 => "2.0",
            1 => "1.0",
            _ => channels.HasValue ? $"{channels.Value}.0" : string.Empty
        };
    }

    private static string GetDynamicRange(MediaStream videoStream)
    {
        string rangeType = videoStream.VideoRangeType.ToString();
        if (rangeType.Contains("DOVI", StringComparison.OrdinalIgnoreCase) || rangeType.Contains("Vision", StringComparison.OrdinalIgnoreCase))
        {
            return "DV";
        }
        if (rangeType.Contains("HDR10Plus", StringComparison.OrdinalIgnoreCase) || rangeType.Contains("HDR10+", StringComparison.OrdinalIgnoreCase))
        {
            return "HDR10+";
        }
        if (rangeType.Contains("HDR", StringComparison.OrdinalIgnoreCase))
        {
            return "HDR";
        }

        string range = videoStream.VideoRange.ToString();
        if (range.Contains("HDR", StringComparison.OrdinalIgnoreCase))
        {
            return "HDR";
        }

        return "SDR";
    }

    private static string GetProviderId(BaseItem item, params string[] providerKeys)
    {
        if (item.ProviderIds == null)
        {
            return string.Empty;
        }

        foreach (var key in providerKeys)
        {
            if (item.ProviderIds.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static bool TryExtractPartInfo(BaseItem item, out string partType, out string partNumber)
    {
        partType = string.Empty;
        partNumber = string.Empty;

        string path = item.Path ?? string.Empty;
        if (!string.IsNullOrEmpty(path))
        {
            string fileName = Path.GetFileNameWithoutExtension(path);
            var match = PartRegex.Match(fileName);
            if (match.Success)
            {
                string rawType = match.Groups["type"].Value.ToLowerInvariant();
                partType = rawType switch
                {
                    "pt" or "part" => "part",
                    "cd" => "cd",
                    "disc" or "disk" => "disc",
                    "dvd" => "dvd",
                    _ => rawType
                };
                partNumber = match.Groups["num"].Value;
                return !string.IsNullOrEmpty(partNumber);
            }
        }

        return false;
    }
}
