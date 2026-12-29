using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Markdig;

namespace personal_website_blazor.Services;

public sealed record DiaryEntry(string Id, DateOnly Date, string Category, string Action, string Title,
    string? Rating, string? Url, string Description, string? ImdbId = null, string? Director = null,
    string? PlatformUrl = null, TimeOnly? LocalTime = null)
{
    // Url remains the original RSS destination, independent of the links shown in the UI.
    public IEnumerable<(string Label, string Href)> SourceLinks()
    {
        if (Category == "games")
        {
            if (Url != null) yield return ("IGDB", Url);
            yield return ("Backloggd", PlatformUrl ?? "https://backloggd.com/u/sametc001/journal/");
            yield break;
        }

        if (ImdbId != null) yield return ("IMDb", $"https://www.imdb.com/title/{ImdbId}/");
        else if (Category == "series" && Url != null) yield return ("IMDb", Url);

        if (Category == "films" && (Url ?? PlatformUrl) is { } film)
            yield return ("Letterboxd", film);
        if (Category == "series")
            yield return ("Serializd", PlatformUrl ?? "https://serializd.com/user/sametc001/diary");
    }
}

public static class DiaryParser
{
    private static readonly MarkdownPipeline Tables = new MarkdownPipelineBuilder()
        .DisableHtml().UsePipeTables().Build();

    public static IEnumerable<DiaryEntry> Parse(string category, string markdown)
    {
        var document = new HtmlDocument();
        document.LoadHtml(Markdown.ToHtml(markdown, Tables));
        var found = false;
        foreach (var table in document.DocumentNode.Descendants("table"))
        {
            var headers = table.Descendants("th").Select(Text).ToArray();
            var dateColumn = category switch { "films" => "Watched", "series" => "Logged on", _ => "Date" };
            if (!headers.Contains(dateColumn)) continue;
            found = true;
            foreach (var row in table.Descendants("tr").Where(r => r.Elements("td").Any()))
            {
                var cells = row.Elements("td").ToArray();
                if (cells.Length != headers.Length) throw new InvalidDataException("Invalid diary row");
                var fields = headers.Zip(cells).ToDictionary(x => x.First, x => x.Second);
                string Read(string key) => Text(fields[key]);
                var date = DateOnly.ParseExact(Read(dateColumn), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var activity = category switch
                {
                    "films" => Film(Read, fields["Links"]),
                    "series" => Series(Read, fields["Series"], fields.ContainsKey("Episode")),
                    "games" => Game(Read, fields["Game"]),
                    _ => throw new InvalidDataException("Unknown diary")
                };
                var (key, action, title, score, link, description) = activity;
                if (key is "" or "—" || title.Length == 0) throw new InvalidDataException("Missing diary identity");
                var rating = score.Split('/')[0].Trim();
                if (rating is "" or "—" or "Unrated") rating = null;
                else if (!decimal.TryParse(rating, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var stars)
                         || stars is < 0 or > 5) throw new InvalidDataException("Invalid diary rating");
                var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(category + "/" + key)));
                var imdb = category switch
                {
                    "films" => fields["Links"],
                    "series" => fields["Series"],
                    _ => null
                };
                var director = fields.TryGetValue("Director", out var credit) ? Text(credit) : null;
                var platform = category == "films" && link != null
                    ? null : PlatformLink(category, key, fields.GetValueOrDefault("Links"));
                yield return new(id, date, category, action, title, rating, link, description, ImdbId(imdb), director, platform);
            }
        }
        if (!found) throw new InvalidDataException("No matching diary table");
    }

    private static (string, string, string, string, string?, string) Film(Func<string, string> read, HtmlNode links)
    {
        var diary = links.Descendants("a").FirstOrDefault(a => Text(a) == "Diary");
        var url = Link(diary, "letterboxd.com", "www.letterboxd.com", "boxd.it");
        var manual = Regex.Match(Text(links), @"\bfilm-[\da-fA-F-]{36}\b");
        var key = manual.Success ? manual.Value : url ?? throw new InvalidDataException("Missing viewing ID");
        return (key, read("Rewatch") == "Yes" ? "Rewatched" : "Watched",
            $"{read("Title")} ({read("Year")})", read("Diary rating"), url, read("Synopsis"));
    }

    private static (string, string, string, string, string?, string) Series(Func<string, string> read, HtmlNode series, bool isEpisode)
    {
        var scope = isEpisode ? $"{read("Season")} {read("Episode")}" : read("Season");
        return (read("Event ID"), "Watched", $"{Text(series)} · {scope}",
            read(isEpisode ? "Episode rating" : "Season rating"),
            Link(series.Descendants("a").FirstOrDefault(), "www.imdb.com", "imdb.com"), "");
    }

    private static (string, string, string, string, string?, string) Game(Func<string, string> read, HtmlNode game)
    {
        var action = read("Activity");
        if (action is not ("Started" or "Completed" or "Abandoned" or "Replayed"))
            throw new InvalidDataException("Unknown game activity");
        var note = read("Public note");
        return (read("Event ID"), action, Text(game), read("Rating"),
            Link(game.Descendants("a").FirstOrDefault(), "www.igdb.com", "igdb.com"), note == "—" ? "" : note);
    }

    private static string? PlatformLink(string category, string key, HtmlNode? links)
    {
        // Imported Serializd events use the public review number. Manual UUIDs are internal.
        if (category == "series" && Regex.Match(key, @"^serializd-([0-9]+)$") is { Success: true } match)
            return $"https://serializd.com/review/{match.Groups[1].Value}";

        return links?.Descendants("a").Select(a => category switch
        {
            "films" => Link(a, "letterboxd.com", "www.letterboxd.com", "boxd.it"),
            "series" => Link(a, "serializd.com", "www.serializd.com"),
            "games" => Link(a, "backloggd.com", "www.backloggd.com"),
            _ => null
        }).FirstOrDefault(url => url != null);
    }

    private static string? ImdbId(HtmlNode? cell)
    {
        if (cell == null) return null;
        var ids = cell.Descendants("a").Select(a => Link(a, "www.imdb.com", "imdb.com"))
            .Select(url => Regex.Match(url ?? "", @"/title/(tt[0-9]{7,10})(?:/|$)").Groups[1].Value)
            .Where(value => value.Length > 0).Distinct().ToArray();
        return ids.Length == 1 ? ids[0] : null;
    }

    private static string Text(HtmlNode node) => WebUtility.HtmlDecode(node.InnerText).Trim();

    private static string? Link(HtmlNode? anchor, params string[] hosts)
    {
        var href = anchor?.GetAttributeValue("href", "");
        return Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme == "https"
            && hosts.Contains(uri.Host) && uri.IsDefaultPort && uri.UserInfo == "" ? uri.AbsoluteUri : null;
    }
}
