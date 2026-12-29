namespace Rtfm.Core.Confluence;

/// <summary>How far and how wide a crawl may reach (§2.17 leash).</summary>
/// <param name="MaxDepth">In-body link-follow depth beyond the resolved scope; 0 = scope only.</param>
/// <param name="MaxPages">Hard ceiling on pages fetched/indexed per crawl.</param>
public sealed record ConfluenceCrawlOptions(int MaxDepth, int MaxPages);

/// <summary>One crawled page: its BFS depth (0 = in-scope), the pulled page, and its rendered document.</summary>
public sealed record ConfluenceCrawlNode(string PageId, int Depth, ConfluencePage Page, RenderedConfluenceDocument Rendered);

/// <summary>The outcome of a crawl: what to index, and what the leash/scoping cut.</summary>
/// <param name="Warnings">
/// Non-fatal degradations, de-duplicated — chiefly a scope enumeration that
/// ended early, which makes <see cref="ScopeCount"/> a floor rather than the
/// truth. The crawl succeeded; the caller must surface these so an incomplete
/// index is never mistaken for a complete one (§5).
/// </param>
public sealed record ConfluenceCrawlResult(
    IReadOnlyList<ConfluenceCrawlNode> Nodes,
    int ScopeCount,
    int Discovered,
    int Dropped,
    bool BudgetHit,
    IReadOnlyList<string> Skipped,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Traverses a Confluence seed's neighbourhood (§2.17 Phase 26 step 2). The
/// <b>scope</b> — a page + its subtree, a folder's subtree, or a whole space —
/// is resolved in one shot via CQL (<c>ancestor</c>/<c>space</c>, which flattens
/// sub-folders), so the page *tree* needs no level-walking. From those in-scope
/// pages the crawl then follows <b>in-body page links</b> breadth-first up to
/// <see cref="ConfluenceCrawlOptions.MaxDepth"/> hops. A visited-set keys cycles,
/// the <see cref="ConfluenceCrawlOptions.MaxPages"/> budget stops the walk (the
/// remainder reported as <see cref="ConfluenceCrawlResult.Dropped"/>, §5), and
/// non-page content (a folder reached as a seed self, a link to a folder) is
/// skipped, not indexed.
/// </summary>
public sealed class ConfluenceCrawler(ConfluenceClient client, ConfluenceDocumentRenderer renderer)
{
    /// <summary>
    /// Resolves a seed to its in-scope page id + title summaries via CQL,
    /// budget-capped. Used both for <c>--dry-run</c> preview and as the crawl's
    /// depth-0 set.
    /// </summary>
    public Task<IReadOnlyList<(string Id, string Title)>> ResolveScopeAsync(
        ConfluenceSeed seed,
        int budget,
        Action<string>? warn = null,
        CancellationToken cancellationToken = default)
    {
        var cql = seed.Kind switch
        {
            // The page itself plus everything beneath it.
            ConfluenceSeedKind.Page => $"(id = {seed.Value} OR ancestor = {seed.Value}) AND type = page",
            // A folder's descendant pages (the folder itself is not a page).
            ConfluenceSeedKind.Folder => $"ancestor = {seed.Value} AND type = page",
            // Every page in the space.
            _ => $"space = \"{seed.Value}\" AND type = page",
        };

        // Explicit ordering: CQL's default order is unspecified, so without this
        // a budget-truncated scope would cut a different arbitrary subset each
        // run. Oldest-first at least makes "the first N" mean something stable.
        return client.SearchPagesAsync(cql + " ORDER BY created asc", budget, warn, cancellationToken);
    }

    /// <summary>Convenience overload for the single-seed case.</summary>
    public Task<ConfluenceCrawlResult> CrawlAsync(
        ConfluenceSeed seed,
        string baseUrl,
        DateTimeOffset pulledAt,
        ConfluenceCrawlOptions options,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
        => CrawlAsync([seed], baseUrl, pulledAt, options, log, cancellationToken);

    /// <summary>
    /// Crawls one or more seeds as a <b>single</b> run: their scopes are resolved
    /// in turn but share one visited-set, one budget, and one result. That
    /// sharing is the point of taking a list rather than looping outside — a page
    /// reachable from two seeds is fetched once, and
    /// <see cref="ConfluenceCrawlOptions.MaxPages"/> stays a ceiling on the run
    /// instead of silently becoming "per seed" (N spaces × the budget).
    /// </summary>
    public async Task<ConfluenceCrawlResult> CrawlAsync(
        IReadOnlyList<ConfluenceSeed> seeds,
        string baseUrl,
        DateTimeOffset pulledAt,
        ConfluenceCrawlOptions options,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var maxDepth = Math.Max(0, options.MaxDepth);
        var budget = Math.Max(1, options.MaxPages);

        var warnings = new List<string>();
        void Warn(string message)
        {
            if (!warnings.Contains(message, StringComparer.Ordinal))
            {
                warnings.Add(message);
            }

            log?.Invoke(message);
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(string Id, int Depth)>();
        var scopeCount = 0;

        // Resolve each seed's *full* scope (CQL returns only ids/titles, so this
        // is cheap even for hundreds of pages), not just `budget` of it —
        // otherwise a 60-page folder with --max-pages 8 would index 8 and
        // silently drop 52. Everything past the budget stays queued and is
        // reported as Dropped (§5). Seeds share the visited-set, so a page in two
        // scopes is counted and fetched once.
        foreach (var seed in seeds)
        {
            var scope = await ResolveScopeAsync(seed, ConfluenceConfig.MaxPagesCeiling, Warn, cancellationToken).ConfigureAwait(false);
            log?.Invoke($"resolved {seed.Kind.ToString().ToLowerInvariant()} {seed.Value}: {scope.Count} page(s)");

            foreach (var (id, _) in scope)
            {
                if (visited.Add(id))
                {
                    queue.Enqueue((id, 0));
                    scopeCount++;
                }
            }
        }

        if (seeds.Count > 1)
        {
            log?.Invoke($"resolved scope: {scopeCount} unique page(s) across {seeds.Count} seeds");
        }

        var nodes = new List<ConfluenceCrawlNode>();
        var skipped = new List<string>();
        var commentFailures = new List<(string PageId, string Reason)>();
        var budgetHit = false;

        while (queue.Count > 0)
        {
            var (id, depth) = queue.Dequeue();

            if (nodes.Count >= budget)
            {
                budgetHit = true;
                break;
            }

            ConfluencePage page;
            try
            {
                page = await client.FetchPageAsync(id, cancellationToken).ConfigureAwait(false);
            }
            catch (ConfluenceException ex)
            {
                skipped.Add(id);
                log?.Invoke($"skipped {id}: {ex.Message}");
                continue;
            }

            // Folders/whiteboards reached as a seed self or a stray link have no
            // indexable body — count them as skipped, not dropped.
            if (!page.IsPage)
            {
                skipped.Add(id);
                continue;
            }

            var comments = await client.FetchCommentsAsync(
                page.Id,
                reason =>
                {
                    commentFailures.Add((page.Id, reason));
                    log?.Invoke(reason);
                },
                cancellationToken).ConfigureAwait(false);
            var rendered = renderer.Render(page, comments, baseUrl, pulledAt);
            nodes.Add(new ConfluenceCrawlNode(page.Id, depth, page, rendered));
            log?.Invoke($"pulled {page.Id} \"{page.Title}\" (depth {depth}, {comments.Count} comment(s))");

            if (depth < maxDepth)
            {
                foreach (var linkedId in page.LinkedPageIds)
                {
                    if (visited.Add(linkedId))
                    {
                        queue.Enqueue((linkedId, depth + 1));
                    }
                }
            }
        }

        // One warning for the run, not one per page: when the comment read breaks
        // it breaks for every page, and a 400-page crawl would bury the summary.
        if (commentFailures.Count > 0)
        {
            var ids = commentFailures.Select(f => f.PageId).Distinct(StringComparer.Ordinal).ToList();
            Warn($"comments are missing or incomplete on {ids.Count} page(s) "
                + $"({string.Join(", ", ids.Take(5))}{(ids.Count > 5 ? ", …" : "")}). First failure: {commentFailures[0].Reason}");
        }

        var dropped = Math.Max(0, visited.Count - nodes.Count - skipped.Count);
        return new ConfluenceCrawlResult(nodes, scopeCount, visited.Count, dropped, budgetHit, skipped, warnings);
    }
}
