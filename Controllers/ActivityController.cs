using System.Net;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using personal_website_blazor.Services;
using personal_website_blazor.Utilities;

namespace personal_website_blazor.Controllers;

[ApiController]
public sealed class ActivityController(ActivityService activity) : ControllerBase
{
    [HttpGet("/rss/{category:regex(^(activity|films|series|games)$)}.xml")]
    public async Task<IActionResult> Feed(string category)
    {
        category = category.ToLowerInvariant();
        var entries = await activity.EntriesAsync(category);
        if (entries == null) return StatusCode(StatusCodes.Status503ServiceUnavailable);

        var page = ProfileUrls.SiteOrigin + "/activity";
        var channel = new XElement("channel",
            new XElement("title", $"{ProfileUrls.AuthorName} · {char.ToUpperInvariant(category[0])}{category[1..]}"),
            new XElement("link", page),
            new XElement("description", "My film, TV and game diary."),
            entries.Take(50).Select(entry => Item(entry, page)));
        var xml = new XElement("rss", new XAttribute("version", "2.0"), channel);
        Response.Headers.CacheControl = "public, max-age=300";
        return Content(xml.ToString(SaveOptions.DisableFormatting), "application/rss+xml");
    }

    private static XElement Item(DiaryEntry entry, string page)
    {
        var rating = entry.Rating == null ? "" : $" · {entry.Rating}/5";
        // Diaries have calendar dates only. Keep those dates in the text instead of inventing a publication time.
        return new XElement("item",
            new XElement("title", $"{entry.Action} {entry.Title}{rating}"),
            new XElement("link", entry.Url ?? page + "#entry-" + entry.Id),
            new XElement("guid", new XAttribute("isPermaLink", false), "urn:sametcc:activity:" + entry.Id),
            new XElement("category", entry.Category),
            new XElement("description", $"{entry.Date:yyyy-MM-dd} · {entry.Action}{rating} " +
                WebUtility.HtmlEncode(entry.Description)));
    }
}
