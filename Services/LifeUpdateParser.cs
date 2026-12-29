using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using personal_website_blazor.Utilities;

namespace personal_website_blazor.Services;

public static partial class LifeUpdateParser
{
    // One update per date or local minute. Editing the text keeps the RSS identity stable.
    [GeneratedRegex(@"^(?<date>\d{4}-\d{2}-\d{2}|\d{2}\.\d{2}\.\d{4})(?:\s+(?<time>\d{2}:\d{2}))?(?:\s+[-–—]\s+(?<text>.+))?$")]
    private static partial Regex Stamp();

    public static DiaryEntry[] Parse(string markdown)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(PublishedHtml.Render(markdown));
        foreach (var br in doc.DocumentNode.Descendants("br").ToArray())
            br.ParentNode.ReplaceChild(doc.CreateTextNode("\n"), br);
        var updates = new Dictionary<(DateOnly Date, TimeOnly? Time), List<string>>();
        List<string>? current = null;
        foreach (var node in doc.DocumentNode.ChildNodes.Where(n => n.NodeType == HtmlNodeType.Element))
        {
            var heading = node.Name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";
            if (heading) current = null;
            if (!heading && node.Name is not ("p" or "ul" or "ol" or "blockquote")) continue;
            var text = HtmlEntity.DeEntitize(node.InnerText).Replace('\u00a0', ' ');
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                var stamp = Stamp().Match(line);
                if (!stamp.Success)
                {
                    current?.Add(line);
                    continue;
                }

                current = null;
                if (!DateOnly.TryParseExact(stamp.Groups["date"].Value, ["yyyy-MM-dd", "dd.MM.yyyy"],
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                TimeOnly? time = null;
                if (stamp.Groups["time"].Success)
                {
                    if (!TimeOnly.TryParseExact(stamp.Groups["time"].Value, "HH:mm",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) continue;
                    time = parsed;
                }
                if (!updates.TryGetValue((date, time), out current))
                    updates[(date, time)] = current = [];
                if (stamp.Groups["text"].Success) current.Add(stamp.Groups["text"].Value);
            }
        }

        return updates.Where(pair => pair.Value.Count > 0)
            .OrderByDescending(pair => pair.Key.Date).ThenByDescending(pair => pair.Key.Time)
            .Select(pair =>
            {
                var (date, time) = pair.Key;
                var id = FormattableString.Invariant($"life-{date:yyyyMMdd}{time:HHmm}");
                return new DiaryEntry(id, date, "life", "Posted", pair.Value[0], null, null,
                    string.Join("\n", pair.Value.Skip(1)), LocalTime: time);
            }).ToArray();
    }
}
