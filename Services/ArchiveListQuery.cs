using System.Globalization;

namespace personal_website_blazor.Services;

public enum ListOrder { Default, TitleAsc, TitleDesc, Newest, Oldest, Recent, Earliest, Shortest, Longest }

public sealed record LibraryItem(ArchiveList List, ListEntry Entry);

public static class ArchiveListQuery
{
    public static LibraryItem[] Apply(IEnumerable<LibraryItem> items, string query, string? year, string? genre, ListOrder order)
    {
        var term = query.Trim();
        var matches = items.Where(i =>
            (string.IsNullOrEmpty(year) || i.Entry.Year == year) &&
            (string.IsNullOrEmpty(genre) || i.Entry.GenreNames().Contains(genre, StringComparer.OrdinalIgnoreCase)) &&
            (term.Length == 0 || Matches(i.Entry, term)));

        var comparer = StringComparer.CurrentCultureIgnoreCase;
        // Stable ordering retains the archive sequence for ties. Unknown values always go last.
        return (order switch
        {
            ListOrder.TitleAsc => matches.OrderBy(i => i.Entry.Title, comparer),
            ListOrder.TitleDesc => matches.OrderByDescending(i => i.Entry.Title, comparer),
            ListOrder.Newest => matches.OrderByDescending(i => i.Entry.Year),
            ListOrder.Oldest => matches.OrderBy(i => i.Entry.Year == null).ThenBy(i => i.Entry.Year),
            ListOrder.Recent => matches.OrderByDescending(i => i.Entry.Added),
            ListOrder.Earliest => matches.OrderBy(i => i.Entry.Added == null).ThenBy(i => i.Entry.Added),
            ListOrder.Shortest => matches.OrderBy(i => i.Entry.Minutes ?? int.MaxValue),
            ListOrder.Longest => matches.OrderByDescending(i => i.Entry.Minutes),
            _ => matches
        }).ToArray();
    }

    private static bool Matches(ListEntry entry, string term)
    {
        bool Has(string? text) => text != null && CultureInfo.InvariantCulture.CompareInfo.IndexOf(text,
            term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        return Has(entry.Title) || Has(entry.Info) || Has(entry.Year) || Has(entry.Genres)
            || Has(entry.Cast) || Has(entry.Country);
    }
}
