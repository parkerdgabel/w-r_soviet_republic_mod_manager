using System.Globalization;
using System.Text.Json;
using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Workshop;

/// <summary>
/// Reads Workshop items out of Steam's JSON. The Web API and the Workshop pages use the same
/// field names with small differences (numbers as strings, alternative description fields),
/// all of which are tolerated here.
/// </summary>
internal static class SteamJson
{
    public static string String(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value))
        {
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? "",
                JsonValueKind.Number => value.GetRawText(),
                _ => "",
            };
        }

        return "";
    }

    public static long Int64(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
            {
                return number;
            }

            if (value.ValueKind == JsonValueKind.String
                && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return 0;
    }

    public static ulong UInt64(JsonElement element, string name) =>
        ulong.TryParse(String(element, name), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;

    public static double Double(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var number))
        {
            return number;
        }

        return 0;
    }

    public static IEnumerable<JsonElement> Array(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// Converts one <c>publishedfiledetails</c> object. Returns null for entries Steam reports as
    /// missing, and for items that belong to a different game.
    /// </summary>
    public static WorkshopItem? ParseItem(JsonElement element, IReadOnlyDictionary<ulong, string>? authorNames = null)
    {
        var id = UInt64(element, "publishedfileid");
        if (id == 0)
        {
            return null;
        }

        // "result" is present on Web API answers: 1 is success, anything else means "not found" or "hidden".
        if (element.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Number && result.GetInt32() != 1)
        {
            return null;
        }

        var app = Int64(element, "consumer_app_id");
        if (app == 0)
        {
            app = Int64(element, "consumer_appid");
        }

        if (app != 0 && app != GameIds.SteamAppId)
        {
            return null;
        }

        var tags = Array(element, "tags").Select(t => String(t, "tag")).Where(t => t.Length > 0).Distinct().ToArray();
        var description = String(element, "description");
        if (description.Length == 0)
        {
            description = String(element, "file_description");
        }

        if (description.Length == 0)
        {
            description = String(element, "short_description");
        }

        var author = UInt64(element, "creator");
        var children = Array(element, "children").Select(c => UInt64(c, "publishedfileid")).Where(c => c != 0).Distinct().ToArray();

        // The pages report a 0-5 star rating; the keyed API reports a 0-1 score.
        var score = 0.0;
        if (element.TryGetProperty("vote_data", out var votes))
        {
            score = Double(votes, "score");
        }
        else if (Int64(element, "star_rating") is var stars and > 0)
        {
            score = stars / 5.0;
        }

        return new WorkshopItem(
            id,
            String(element, "title"),
            description,
            WorkshopTags.CategoryOf(tags),
            tags,
            author,
            authorNames is not null && authorNames.TryGetValue(author, out var name) ? name : "",
            String(element, "preview_url"),
            Int64(element, "file_size"),
            Int64(element, "subscriptions"),
            Int64(element, "favorited"),
            Int64(element, "views"),
            score,
            DateTimeOffset.FromUnixTimeSeconds(Int64(element, "time_created")),
            DateTimeOffset.FromUnixTimeSeconds(Int64(element, "time_updated")),
            children,
            []);
    }
}
