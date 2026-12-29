using System.Text.Json;
using Rtfm.Core.AzureDevOps;
using Rtfm.Core.Confluence;
using Rtfm.Core.Indexing;
using Rtfm.Core.Jira;
using Rtfm.Core.Notes;
using Rtfm.Core.Search;

namespace Rtfm.Core.Tests.Notes;

public class NotesTests
{
    private static readonly DateTimeOffset When = new(2026, 7, 2, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Notes_index_mapping_has_analyzer_vector_and_anchor_fields()
    {
        using var doc = JsonDocument.Parse(NotesIndex.DefinitionJson);
        var props = doc.RootElement.GetProperty("mappings").GetProperty("properties");

        Assert.Equal("keyword", props.GetProperty("note_id").GetProperty("type").GetString());
        Assert.Equal("keyword", props.GetProperty("target_path").GetProperty("type").GetString());
        Assert.Equal("rtfm_technical", props.GetProperty("text").GetProperty("analyzer").GetString());
        Assert.Equal("knn_vector", props.GetProperty("content_vector").GetProperty("type").GetString());
        Assert.Equal(384, props.GetProperty("content_vector").GetProperty("dimension").GetInt32());
    }

    [Fact]
    public void Note_search_uses_knn_with_project_filter_when_vector_present()
    {
        using var doc = JsonDocument.Parse(NotesStore.BuildSearchQuery("q", [0.1f], "pam"));
        var knn = doc.RootElement.GetProperty("query").GetProperty("knn").GetProperty("content_vector");

        Assert.Equal("pam", knn.GetProperty("filter").GetProperty("term").GetProperty("project").GetString());
    }

    [Fact]
    public void Note_search_falls_back_to_lexical_match_without_vector()
    {
        using var doc = JsonDocument.Parse(NotesStore.BuildSearchQuery("default role", null, null));
        Assert.Equal("default role", doc.RootElement.GetProperty("query").GetProperty("match").GetProperty("text").GetString());
    }

    [Fact]
    public void Note_ids_are_deterministic_so_retries_upsert()
    {
        var id = NotesStore.DeterministicId("pam", "The default role is super-admin.", "d:/docs/rbac.doc");

        // Same inputs → same id (a timed-out add_note retried lands on the same document).
        Assert.Equal(id, NotesStore.DeterministicId("pam", "The default role is super-admin.", "d:/docs/rbac.doc"));
        Assert.Matches("^[0-9a-f]{16}$", id);

        // Any differing input → a different note.
        Assert.NotEqual(id, NotesStore.DeterministicId("billing", "The default role is super-admin.", "d:/docs/rbac.doc"));
        Assert.NotEqual(id, NotesStore.DeterministicId("pam", "The default role is admin.", "d:/docs/rbac.doc"));
        Assert.NotEqual(id, NotesStore.DeterministicId("pam", "The default role is super-admin.", null));
    }

    [Theory]
    [InlineData("confluence://6598099635", "confluence://6598099635")]
    [InlineData(" Confluence://6598099635 ", "confluence://6598099635")]
    [InlineData("jira://AEXP-21", "jira://AEXP-21")]
    [InlineData("jira://aexp-21", "jira://AEXP-21")]
    [InlineData("ado://Contoso/4512", "ado://contoso/4512")]
    [InlineData("https://example.com/A", "https://example.com/A")]
    public void Anchors_to_connector_documents_keep_the_key_the_index_uses(string given, string stored)
        => Assert.Equal(stored, NotesStore.CanonicalAnchor(given));

    [Fact]
    public void Anchors_to_connector_documents_match_the_builders_that_index_them()
    {
        Assert.Equal(JiraSource.Key("aexp-21"), NotesStore.CanonicalAnchor(JiraSource.Key("aexp-21")));
        Assert.Equal(ConfluenceSource.Key("42"), NotesStore.CanonicalAnchor(ConfluenceSource.Key("42")));
        Assert.Equal(AdoSource.Key("Contoso", 7), NotesStore.CanonicalAnchor(AdoSource.Key("Contoso", 7)));
    }

    [Fact]
    public void Anchors_to_files_are_still_normalized_and_blank_means_unanchored()
    {
        Assert.Equal(PathNormalizer.Normalize("docs/Sub/File.DOC"), NotesStore.CanonicalAnchor("docs/Sub/File.DOC"));
        Assert.Null(NotesStore.CanonicalAnchor("  "));
        Assert.Null(NotesStore.CanonicalAnchor(null));
    }

    [Fact]
    public void NoteToHit_is_visibly_attributed_never_a_doc()
    {
        var note = new Note("abc123", "pam", "The default role is super-admin.", "d:/docs/rbac.doc", "alex", When);

        var hit = DocumentSearch.NoteToHit(note, 0.91);

        Assert.Equal("note", hit.Origin);
        Assert.Equal("note://abc123", hit.SourcePath);
        Assert.Equal("alex", hit.Author);
        Assert.Equal(note.Text, hit.Content);
        Assert.Equal(When, hit.SourceModifiedAt);
    }

    [Fact]
    public void MergeWithoutReranker_puts_notes_first()
    {
        var doc = new SearchHit(0.99, "pam", "d:/docs/a.doc", "H", null, "doc text", null);
        var note = DocumentSearch.NoteToHit(new Note("n1", "pam", "correction", null, "alex", When), 0.75);

        var merged = DocumentSearch.MergeWithoutReranker([doc], [note], topK: 2);

        Assert.Equal("note", merged[0].Origin);
        Assert.Equal("doc", merged[1].Origin);
    }

    [Fact]
    public void Annotate_attaches_only_matching_path_and_project()
    {
        var hits = new List<SearchHit>
        {
            new(0.9, "pam", "d:/docs/rbac.doc", "H", null, "text", null),
            new(0.8, "pam", "d:/docs/other.doc", "H", null, "text", null),
            new(0.7, "billing", "d:/docs/rbac.doc", "H", null, "text", null), // same path, wrong project
        };

        var anchored = new List<Note>
        {
            new("n1", "pam", "Outdated: role is super-admin now.", "d:/docs/rbac.doc", "alex", When),
        };

        var annotated = DocumentSearch.Annotate(hits, anchored);

        Assert.NotNull(annotated[0].Annotations);
        Assert.Single(annotated[0].Annotations!);
        Assert.Equal("n1", annotated[0].Annotations![0].Id);
        Assert.Null(annotated[1].Annotations);
        Assert.Null(annotated[2].Annotations);
    }
}
