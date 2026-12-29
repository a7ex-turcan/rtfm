using System.Net;
using System.Web;
using Rtfm.Core.Confluence;

namespace Rtfm.Core.Tests.Confluence;

/// <summary>
/// Confluence Cloud removed <c>/rest/api/content/{id}</c> and its children: they
/// answer <c>410 Gone</c>, while <c>/rest/api/content/search</c> still returns the
/// same shape. The stub answers 410 on every path but search, as the live server
/// does, so a return to the old endpoints fails here instead of leaving a stale
/// index behind.
/// </summary>
public class ConfluenceRemovedEndpointsTests
{
    private static ConfluenceClient NewClient(HttpMessageHandler handler)
        => new(new ConfluenceConfig("https://x.atlassian.net", "me@x.com", "tok"), handler);

    [Fact]
    public async Task A_page_is_read_through_search_with_its_body_version_and_hierarchy()
    {
        using var client = NewClient(new SearchOnlyHandler());

        var page = await client.FetchPageAsync(" 42 ");

        Assert.Equal("42", page.Id);
        Assert.Equal("The page", page.Title);
        Assert.True(page.IsPage);
        Assert.Equal(7, page.VersionNumber);
        Assert.Equal(["Root"], page.Ancestors);
        Assert.Equal(["43"], page.ChildPageIds);
        Assert.Equal(["44"], page.LinkedPageIds);
    }

    [Fact]
    public async Task A_page_that_search_does_not_return_is_reported_as_not_found()
    {
        using var client = NewClient(new SearchOnlyHandler());

        var ex = await Assert.ThrowsAsync<ConfluenceException>(() => client.FetchPageAsync("404"));

        Assert.Contains("404 not found", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Comments_are_read_through_search_with_their_anchor_and_resolution()
    {
        using var client = NewClient(new SearchOnlyHandler());
        var warnings = new List<string>();

        var comments = await client.FetchCommentsAsync("42", warnings.Add);

        Assert.Equal(["Ann", "Bob"], comments.Select(c => c.Author));
        Assert.Equal("the passage", comments[0].AnchorText);
        Assert.Equal("resolved", comments[0].Resolution);
        Assert.False(comments[1].IsInline);
        Assert.Empty(warnings);
    }

    [Fact]
    public async Task Comments_that_cannot_be_read_are_reported_not_dropped_in_silence()
    {
        using var client = NewClient(new SearchOnlyHandler { SearchGoneToo = true });
        var warnings = new List<string>();

        var comments = await client.FetchCommentsAsync("42", warnings.Add);

        Assert.Empty(comments);
        var warning = Assert.Single(warnings);
        Assert.Contains("comments of page 42", warning, StringComparison.Ordinal);
        Assert.Contains("410", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_crawl_reports_missing_comments_in_its_result_once_for_the_run()
    {
        using var client = NewClient(new SearchOnlyHandler { CommentsGone = true });
        var crawler = new ConfluenceCrawler(client, new ConfluenceDocumentRenderer());

        var result = await crawler.CrawlAsync(
            new ConfluenceSeed(ConfluenceSeedKind.Space, "PR"),
            "https://x.atlassian.net",
            DateTimeOffset.UnixEpoch,
            new ConfluenceCrawlOptions(MaxDepth: 0, MaxPages: 10));

        // The pages still index; the gap is in the result, not only in the progress log.
        Assert.Equal(["42", "43"], result.Nodes.Select(n => n.PageId));
        var warning = Assert.Single(result.Warnings);
        Assert.Contains("2 page(s) (42, 43)", warning, StringComparison.Ordinal);
        Assert.Contains("410", warning, StringComparison.Ordinal);
    }

    private sealed class SearchOnlyHandler : HttpMessageHandler
    {
        public bool SearchGoneToo { get; init; }

        public bool CommentsGone { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (SearchGoneToo || !uri.AbsolutePath.EndsWith("/wiki/rest/api/content/search", StringComparison.Ordinal))
            {
                return Answer(HttpStatusCode.Gone, "{\"statusCode\":410}");
            }

            var cql = HttpUtility.ParseQueryString(uri.Query)["cql"] ?? string.Empty;
            if (CommentsGone && cql.StartsWith("type = comment", StringComparison.Ordinal))
            {
                return Answer(HttpStatusCode.Gone, "{\"statusCode\":410}");
            }

            return Answer(HttpStatusCode.OK, cql switch
            {
                _ when cql.Contains("space = ", StringComparison.Ordinal) =>
                    """{"results":[{"id":"42","title":"The page"},{"id":"43","title":"Child"}]}""",
                "id = 43" => """{"results":[{"id":"43","title":"Child","type":"page","body":{"view":{"value":"<p>x</p>"}}}]}""",
                "id = 42" => """
                    {"results":[{"id":"42","title":"The page","type":"page","space":{"key":"PR"},
                     "version":{"number":7,"when":"2026-12-28T10:00:00.000Z"},
                     "ancestors":[{"id":"1","title":"Root"}],
                     "children":{"page":{"results":[{"id":"43"}]}},
                     "body":{"view":{"value":"<a href='/wiki/spaces/PR/pages/44/x'>x</a>"}}}]}
                    """,
                "type = comment AND container = 42 ORDER BY created asc" => """
                    {"results":[
                     {"id":"c1","history":{"createdBy":{"displayName":"Ann"},"createdDate":"2026-12-01T10:00:00.000Z"},
                      "extensions":{"location":"inline","inlineProperties":{"originalSelection":"the passage"},"resolution":{"status":"resolved"}},
                      "body":{"view":{"value":"<p>one</p>"}}},
                     {"id":"c2","history":{"createdBy":{"displayName":"Bob"},"createdDate":"2026-12-02T10:00:00.000Z"},
                      "extensions":{"location":"footer"},"body":{"view":{"value":"<p>two</p>"}}}]}
                    """,
                _ => "{\"results\":[]}",
            });
        }

        private static Task<HttpResponseMessage> Answer(HttpStatusCode status, string body)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
