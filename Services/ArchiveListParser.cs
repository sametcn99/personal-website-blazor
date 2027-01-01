using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Markdig;

namespace personal_website_blazor.Services;

public enum ListKind { Watchlist, Backlog, Wishlist, Personal, Current }

public sealed record ListEntry(string Title, string? Year, string? Url, string? ImdbId,
    string? Info, DateOnly? Added, int? Rank, string? Rating,
    string? Synopsis = null, string? Genres = null, string? Country = null, int? Minutes = null,
    string? Cast = null, string? Director = null)
{
    public string[] GenreNames() => Genres?.Split([',', '·'], StringSplitOptions.TrimEntries |
        StringSplitOptions.RemoveEmptyEntries) ?? [];
}

public sealed record ArchiveList(string Category, ListKind Kind, string Name, string? Url, ListEntry[] Items);

public static class ArchiveListParser
{
    private static readonly MarkdownPipeline Tables = new MarkdownPipelineBuilder().DisableHtml().UsePipeTables().Build();

    public static bool IsListDocument(string category, string title) => title == "Personal Lists" ||
        category switch
        {
            "films" => title.StartsWith("Watchlist · ", StringComparison.Ordinal),
            "series" => title is "Watchlist" or "Archive Overview",
            "games" => title == "Play Status",
            _ => false
        };

    public static IEnumerable<ArchiveList> Parse(string category, string title, string markdown)
    {
        if (!IsListDocument(category, title)) yield break;
        var doc = new HtmlDocument();
        doc.LoadHtml(Markdown.ToHtml(markdown, Tables));
        string heading = "";
        string? listUrl = null;
        foreach (var node in doc.DocumentNode.ChildNodes)
        {
            if (node.Name is "h2" or "h3")
            {
                heading = Text(node);
                listUrl = null;
            }
            if (node.Name == "p" && title == "Personal Lists")
                listUrl ??= Link(node, "boxd.it", "letterboxd.com", "serializd.com", "backloggd.com");
            if (node.Name != "table") continue;
            // An empty Personal Lists template has no heading and is not a public list.
            ListKind? kind = title switch
            {
                "Personal Lists" when heading.Length > 0 => ListKind.Personal,
                "Archive Overview" when heading == "Currently watching" => ListKind.Current,
                "Play Status" when heading == "Playing" => ListKind.Current,
                "Play Status" when heading == "Wishlist" => ListKind.Wishlist,
                "Play Status" when heading == "Backlog" => ListKind.Backlog,
                "Watchlist" => ListKind.Watchlist,
                _ when title.StartsWith("Watchlist · ", StringComparison.Ordinal) => ListKind.Watchlist,
                _ => null
            };
            if (kind == null) continue;
            var columns = node.Descendants("th").Select(Text).ToArray();
            var titleColumn = category switch { "films" => "Title", "series" => "Series", _ => "Game" };
            if (!columns.Contains(titleColumn) || (kind == ListKind.Personal && !columns.Contains("Rank")))
                throw new InvalidDataException("Invalid archive list columns");
            var entries = new List<ListEntry>();
            foreach (var row in node.Descendants("tr"))
            {
                var cells = row.Elements("td").ToArray();
                if (cells.Length == 0) continue;
                if (cells.Length != columns.Length) throw new InvalidDataException("Invalid archive list row");
                var fields = columns.Zip(cells).ToDictionary(p => p.First, p => p.Second);
                string? Value(string key) => fields.TryGetValue(key, out var cell) && Text(cell) is not ("" or "—")
                    ? Text(cell) : null;
                var name = Value(titleColumn);
                if (name == null) continue;
                var year = Value("Year") ?? Value("Premiere");
                var suffix = Regex.Match(name, @" \((\d{4})\)$");
                if (suffix.Success && year == null)
                {
                    year = suffix.Groups[1].Value;
                    name = name[..suffix.Index];
                }
                var links = category == "films" ? fields.GetValueOrDefault("Links") : fields[titleColumn];
                var imdb = Link(links, "imdb.com");
                var id = Regex.Match(imdb ?? "", @"/title/(tt[0-9]{7,10})(?:/|$)").Groups[1].Value;
                var url = category == "games" ? Link(links, "igdb.com") :
                    id.Length > 0 ? imdb : Link(links, "boxd.it", "letterboxd.com");
                var info = kind == ListKind.Current ? Value("Latest diary entry") ?? Value("Status")
                    : Value("Director") ?? Value("Studio") ?? Value("Genres") ?? Value("Genre");
                entries.Add(new(name, year, url, id.Length > 0 ? id : null, info,
                    DateOnly.TryParseExact(Value("Added"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date) ? date : null,
                    int.TryParse(Value("Rank"), out var rank) ? rank : null, Value("Rating")?.Split(' ')[0],
                    Value("Synopsis"), Value("Genres") ?? Value("Genre"), Value("Country") ?? Value("Origin"),
                    int.TryParse(Value("Min"), out var minutes) && minutes > 0 ? minutes : null,
                    Value("Cast"), Value("Director")));
            }
            yield return new(category, kind.Value, kind == ListKind.Personal ? heading : kind.Value.ToString(),
                listUrl, entries.ToArray());
        }
    }

    public static ArchiveList[] Combine(IEnumerable<ArchiveList> tables)
    {
        // Only watchlists span alphabetic sections and multiple archive documents.
        return tables.GroupBy(l => (l.Category, l.Kind, l.Name, l.Url)).Select(group =>
        {
            var list = group.First();
            var items = group.SelectMany(l => l.Items);
            if (list.Kind == ListKind.Personal)
                items = items.OrderBy(i => i.Rank ?? int.MaxValue);
            else
            {
                items = items.DistinctBy(i => i.ImdbId ?? i.Url?.TrimEnd('/') ?? $"{i.Title}/{i.Year}");
                if (list.Category == "films")
                    items = items.OrderByDescending(i => i.Added).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase);
            }
            return list with { Items = items.ToArray() };
        }).ToArray();
    }

    private static string Text(HtmlNode node) => WebUtility.HtmlDecode(node.InnerText).Trim();

    private static string? Link(HtmlNode? node, params string[] hosts)
    {
        if (node == null) return null;
        foreach (var a in node.Descendants("a"))
        {
            if (Uri.TryCreate(WebUtility.HtmlDecode(a.GetAttributeValue("href", "")), UriKind.Absolute, out var uri)
                && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0
                && hosts.Any(host => uri.Host == host || uri.Host == "www." + host))
                return uri.AbsoluteUri;
        }
        return null;
    }
}
