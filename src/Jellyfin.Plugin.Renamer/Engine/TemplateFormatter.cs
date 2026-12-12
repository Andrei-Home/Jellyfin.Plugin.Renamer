using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Renamer.Engine;

/// <summary>
/// Formats template strings with resolved metadata tokens.
/// </summary>
public static class TemplateFormatter
{
    private static readonly Regex TokenRegex = new(@"\{(?<token>[A-Za-z0-9_]+)(?::(?<format>[^}]+))?\}", RegexOptions.Compiled);
    private static readonly Regex EmptyBracketsRegex = new(@"\[\s*\]|\(\s*\)|\{\s*\}", RegexOptions.Compiled);
    private static readonly Regex MultipleSeparatorsRegex = new(@"(\s*-\s*){2,}", RegexOptions.Compiled);
    private static readonly Regex MultipleSpacesRegex = new(@"[ ]{2,}", RegexOptions.Compiled);
    private static readonly Regex MultipleDotsRegex = new(@"\.{2,}", RegexOptions.Compiled);
    private static readonly Regex FourDigitYearRegex = new(@"^(?:19|20)\d{2}$", RegexOptions.Compiled);
    private static readonly Regex SingleTrailingEnclosedYearRegex = new(
        @"^(?<stem>.+?)[\s._\-]*[\(\[](?<year>(?:19|20)\d{2})[\)\]]$",
        RegexOptions.Compiled);

    private static readonly HashSet<string> TitleTokenNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Title",
        "OriginalTitle",
        "SeriesName",
        "CollectionName",
        "EpisodeTitle"
    };

    /// <summary>
    /// Formats a template using the provided token dictionary.
    /// </summary>
    /// <param name="template">The template string containing tokens (e.g. "{Title} ({Year})").</param>
    /// <param name="tokens">The dictionary of resolved tokens.</param>
    /// <param name="spaceReplacement">Optional character/string to replace whitespace.</param>
    /// <returns>The evaluated and cleaned string.</returns>
    public static string Format(string template, IReadOnlyDictionary<string, string> tokens, string? spaceReplacement = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(tokens);

        HashSet<string>? templateYears = CollectReferencedYears(template, tokens);

        string result = TokenRegex.Replace(template, match =>
        {
            string tokenName = match.Groups["token"].Value;
            string format = match.Groups["format"].Value;

            if (!tokens.TryGetValue(tokenName, out var value) || string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            value = value.Trim();

            if (templateYears != null && TitleTokenNames.Contains(tokenName))
            {
                value = StripTrailingMatchingYears(value, templateYears);
            }

            if (!string.IsNullOrEmpty(format))
            {
                value = ApplyFormat(value, format);
            }

            return value;
        });

        // Clean up empty enclosures e.g. "[]", "()", "{}" resulting from empty tokens
        result = EmptyBracketsRegex.Replace(result, string.Empty);

        // Collapse any consecutive duplicate year tags e.g. "(2008) (2008)" -> "(2008)"
        result = PathSanitizer.CollapseDuplicateYears(result);

        // Normalize multiple dashes e.g. " -  - " -> " - "
        result = MultipleSeparatorsRegex.Replace(result, " - ");

        // Normalize multiple spaces
        result = MultipleSpacesRegex.Replace(result, " ");

        // Trim leading and trailing punctuation and spaces
        result = CleanDelimiters(result);

        // Replace whitespace if requested (e.g. space -> "." or "_")
        if (!string.IsNullOrEmpty(spaceReplacement) && spaceReplacement != " ")
        {
            result = result.Replace(" ", spaceReplacement);
            // Deduplicate dots if dot replacement
            if (spaceReplacement == ".")
            {
                result = MultipleDotsRegex.Replace(result, ".");
            }
        }

        return result.Trim();
    }

    private static readonly Regex MultiEpisodeValueRegex = new(@"^(?<start>[0-9]+)-E(?<end>[0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string ApplyFormat(string value, string format)
    {
        string lowerFormat = format.ToLowerInvariant();

        switch (lowerFormat)
        {
            case "upper":
                return value.ToUpperInvariant();
            case "lower":
                return value.ToLowerInvariant();
            case "title":
                return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.ToLowerInvariant());
        }

        // Check if numeric format (e.g. "00", "000")
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericVal))
        {
            try
            {
                return numericVal.ToString(format, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                return value;
            }
        }

        // Support zero-padding on multi-episode ranges (e.g. "01-E02" with format "000" -> "001-E002")
        var rangeMatch = MultiEpisodeValueRegex.Match(value);
        if (rangeMatch.Success &&
            int.TryParse(rangeMatch.Groups["start"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int startEp) &&
            int.TryParse(rangeMatch.Groups["end"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int endEp))
        {
            try
            {
                return $"{startEp.ToString(format, CultureInfo.InvariantCulture)}-E{endEp.ToString(format, CultureInfo.InvariantCulture)}";
            }
            catch (FormatException)
            {
                return value;
            }
        }

        return value;
    }

    private static HashSet<string>? CollectReferencedYears(string template, IReadOnlyDictionary<string, string> tokens)
    {
        HashSet<string>? years = null;
        foreach (Match match in TokenRegex.Matches(template))
        {
            string tokenName = match.Groups["token"].Value;
            if ((tokenName.Equals("Year", StringComparison.OrdinalIgnoreCase) ||
                 tokenName.Equals("SeriesYear", StringComparison.OrdinalIgnoreCase)) &&
                tokens.TryGetValue(tokenName, out var yearValue) &&
                !string.IsNullOrWhiteSpace(yearValue))
            {
                string trimmed = yearValue.Trim();
                if (FourDigitYearRegex.IsMatch(trimmed))
                {
                    years ??= new HashSet<string>(StringComparer.Ordinal);
                    years.Add(trimmed);
                }
            }
        }

        return years;
    }

    private static string StripTrailingMatchingYears(string value, HashSet<string> templateYears)
    {
        string current = value;
        while (true)
        {
            var match = SingleTrailingEnclosedYearRegex.Match(current);
            if (!match.Success || !templateYears.Contains(match.Groups["year"].Value))
            {
                break;
            }

            string candidateStem = CleanDelimiters(match.Groups["stem"].Value);
            if (string.IsNullOrEmpty(candidateStem))
            {
                break;
            }

            current = candidateStem;
        }

        return current;
    }

    private static string CleanDelimiters(string text)
    {
        char[] trimChars = { ' ', '-', '_', '.' };
        return text.Trim(trimChars);
    }
}
