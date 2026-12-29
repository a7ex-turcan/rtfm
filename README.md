# RTFM

<p align="center">
  <img src="assets/rtfm.gif" alt="RTFM — Retrieval Tool For Manuals" width="480">
</p>

<p align="center">
  <a href="https://github.com/a7ex-turcan/rtfm/actions/workflows/ci.yml"><img src="https://github.com/a7ex-turcan/rtfm/actions/workflows/ci.yml/badge.svg" alt="CI status"></a>
  <a href="https://www.nuget.org/packages/Rtfm.Cli"><img src="https://img.shields.io/nuget/v/Rtfm.Cli?logo=nuget&label=Rtfm.Cli" alt="Rtfm.Cli on NuGet"></a>
  <a href="https://www.nuget.org/packages/Rtfm.Mcp"><img src="https://img.shields.io/nuget/v/Rtfm.Mcp?logo=nuget&label=Rtfm.Mcp" alt="Rtfm.Mcp on NuGet"></a>
  <img src="https://img.shields.io/badge/version-1.14.1-FF8C00" alt="version 1.14.1">
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-informational" alt="cross-platform">
  <img src="https://img.shields.io/badge/license-MIT-green" alt="MIT license">
</p>

**R**etrieval **T**ool **F**or **M**anuals — a local, per-developer documentation
search tool for your LLM.

RTFM indexes a folder of documentation — Confluence exports, Word, Markdown,
PDF, Excel, CSV, draw.io diagrams — into a local
[OpenSearch](https://opensearch.org/) instance and exposes it to any MCP-capable
LLM client (Claude Code, Cursor, VS Code, Zed, Windsurf, Claude Desktop, …) over a stdio
[Model Context Protocol](https://modelcontextprotocol.io/) server. Instead of
manually attaching docs to a chat, you ask your LLM a question and it retrieves
the relevant passages itself.

It's built to answer two kinds of question:

- **Technical lookup** — *"What's the endpoint to GET this resource?"*
  The answer's words are in the docs verbatim (lexical search).
- **Conceptual** — *"What does Bundle mean?"*
  The answer may never repeat your phrasing (semantic search).

Everything runs locally. No external APIs, no per-developer cloud accounts, no
documents leaving your machine.

## How it works

```
docs/          ──►  rtfm (CLI)  ──►  OpenSearch  ──►  rtfm-mcp  ──►  your LLM
(.doc .docx .md     convert · chunk     rtfm-docs      search_docs       client
 .pdf .xlsx .csv    · index               index          + 12 more (MCP)
 .drawio .png .jpg                                            │
 .sql .rtfmdb)                                                │ query_database
                                                              ▼  (read-only, live)
                                                        your database
```

Three independent processes, each with its own lifecycle:

| Component  | What it is                     | Role                                              |
|------------|--------------------------------|---------------------------------------------------|
| `rtfm`     | Console CLI                    | Converts documents → markdown, chunks, indexes    |
| OpenSearch | Single-node container (Docker) | Persistent search store (`rtfm-docs` index)       |
| `rtfm-mcp` | stdio MCP server               | Exposes `search_docs` & friends to the LLM client |

The CLI converts each document to markdown, splits it into
heading-aware chunks with breadcrumb context, and bulk-indexes them. Retrieval
is **hybrid + reranked**: a tuned BM25 lexical search (excellent for technical
lookups) fused with local in-process semantic embeddings, then the shortlist is
reordered by a local cross-encoder for precision. Both models (all-MiniLM +
ms-marco-MiniLM via ONNX Runtime, ~90 MB each) auto-download once and cache per
user; without them search degrades gracefully tier by tier. See
[`CLAUDE.md`](./CLAUDE.md) for the full design and rationale.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Docker](https://www.docker.com/) (Docker Desktop on macOS/Windows; on native
  Linux also set `vm.max_map_count=262144` so OpenSearch will start)
- An MCP-capable LLM client (e.g. Claude Code)

Runs on Windows, macOS, and Linux.

## Getting started

The 60-second tour below works from the repo root on any OS. For a full
per-machine setup — commands on PATH, persistent env vars, Claude Code wiring —
follow [Windows local setup](#windows-local-setup) or
[macOS local setup](#macos-local-setup).

```bash
# 1. Start the local search store
docker compose up -d

# 2. Build
dotnet build -c Release

# 3. Confirm the CLI can reach OpenSearch
dotnet run --project src/Rtfm.Cli -- ping

# 4. Index your documentation (first run downloads the embedding model, ~90 MB)
dotnet run --project src/Rtfm.Cli -- index ./docs

# 5. Search it from the CLI
dotnet run --project src/Rtfm.Cli -- search "how are roles mapped to functions"

# 6. (optional) Keep the index fresh as docs change
dotnet run --project src/Rtfm.Cli -- watch ./docs
```

## Install as a .NET global tool

RTFM ships as two [.NET global tools](https://learn.microsoft.com/dotnet/core/tools/global-tools):
`rtfm` (the CLI — package `Rtfm.Cli`) and `rtfm-mcp` (the MCP server — package
`Rtfm.Mcp`). **Install both** — they're separate packages (.NET tools don't
chain-install), and you need each: `rtfm` to `init`/`index` your local corpus,
`rtfm-mcp` for the LLM client to spawn.

```bash
dotnet tool install -g Rtfm.Cli
dotnet tool install -g Rtfm.Mcp
```

Both commands install to the .NET global-tools directory (`~/.dotnet/tools`, or
`%USERPROFILE%\.dotnet\tools` on Windows) — no cloning, no manual `RTFM_HOME`.

> **Make sure that directory is on your PATH.** On **Windows** the .NET SDK
> installer adds it automatically (open a fresh terminal after installing).
> On **macOS/Linux** it often isn't — `dotnet tool install` prints a warning
> when it's missing; add it once to your shell profile and re-open the shell:
>
> ```bash
> echo 'export PATH="$PATH:$HOME/.dotnet/tools"' >> ~/.zshrc   # or ~/.bashrc
> ```
>
> (GUI-launched apps like Claude Desktop don't read your shell profile — see
> [that section](#using-rtfm-from-claude-desktop) for the absolute-path form.)

You still need Docker + OpenSearch (`rtfm init` bootstraps the container) and the
.NET 10 runtime. The
OCR models and every platform's native runtime (ONNX Runtime, SkiaSharp,
SqlClient) are bundled inside each package, so an installed tool is
self-contained — only the embedding/reranker models auto-download on first
`index`/`search` (~90 MB each, cached per user). Update with `dotnet tool update
-g Rtfm.Cli`; remove with `dotnet tool uninstall -g Rtfm.Cli` (same for
`Rtfm.Mcp`).

<details>
<summary><b>Install from source instead</b> (while iterating on RTFM itself)</summary>

```bash
dotnet pack src/Rtfm.Cli -c Release
dotnet pack src/Rtfm.Mcp -c Release       # stop any running rtfm-mcp first — it locks the DLL
# → artifacts/nupkg/*.nupkg
dotnet tool install -g Rtfm.Cli --add-source ./artifacts/nupkg
dotnet tool install -g Rtfm.Mcp --add-source ./artifacts/nupkg
```

</details>

**Then bootstrap and use it from anywhere:**

```bash
rtfm init                       # start OpenSearch + create the index
rtfm index ~/docs/myproject --project myproject
rtfm search "something you know is in the docs" --project myproject
```

With the tools installed, each consuming repo's `.mcp.json` collapses to the
bare command — no `RTFM_HOME`, no DLL path:

```json
{
  "mcpServers": {
    "rtfm": {
      "command": "rtfm-mcp",
      "env": {
        "RTFM_OPENSEARCH_URL": "http://localhost:9200",
        "RTFM_PROJECT": "myproject"
      }
    }
  }
}
```

The clone-and-build setup below still works and is the path while iterating on
RTFM itself.

## Windows local setup

Step-by-step for a fresh machine (clone-and-build; for the packaged install see
[Install as a .NET global tool](#install-as-a-net-global-tool) above).
Everything below is PowerShell.

**1. Install prerequisites** (skip what you have):

```powershell
winget install Microsoft.DotNet.SDK.10
winget install Docker.DockerDesktop     # start it once so the engine is running
winget install Git.Git
```

**2. Clone and build** (Release — the MCP config points at the Release output):

```powershell
git clone <repo-url> D:\Projects\rtfm    # any path works; used as RTFM_HOME below
cd D:\Projects\rtfm
dotnet build Rtfm.slnx -c Release
```

**3. Start OpenSearch** (one container + a persistent volume; survives reboots
with Docker Desktop's autostart):

```powershell
docker compose up -d      # or, once step 4 is done: `rtfm init` from anywhere
```

**4. Put `rtfm` and `rtfm-mcp` on your PATH and set `RTFM_HOME`** (persistent,
user-scoped — new terminals only; already-open ones won't see it):

```powershell
$rtfmHome = 'D:\Projects\rtfm'           # wherever you cloned
[Environment]::SetEnvironmentVariable('RTFM_HOME', $rtfmHome, 'User')
$bins = ";$rtfmHome\src\Rtfm.Cli\bin\Release\net10.0;$rtfmHome\src\Rtfm.Mcp\bin\Release\net10.0"
[Environment]::SetEnvironmentVariable('Path', ([Environment]::GetEnvironmentVariable('Path','User').TrimEnd(';') + $bins), 'User')
```

**5. Verify and index** (open a new terminal first; the first index downloads
the embedding model, ~90 MB, once per machine):

```powershell
rtfm ping
rtfm index C:\path\to\your\docs --project myproject
rtfm status
rtfm search "something you know is in the docs" --project myproject
```

**6. Wire your LLM client** — see
[Wiring into Claude Code](#wiring-into-claude-code) and
[Using RTFM from your other repos](#using-rtfm-from-your-other-repos). With
step 4 done, other repos can use the short form:
`{ "command": "rtfm-mcp", "env": { "RTFM_PROJECT": "myproject" } }`.

> **Rebuild gotcha:** any running MCP server (i.e. an open Claude Code session
> using rtfm) holds a file lock on the built DLLs — disconnect via `/mcp` or
> close the session before `dotnet build`, then reconnect.

## macOS local setup

Same shape as Windows; the differences are the package manager and how env vars
persist (shell profile instead of the registry). Commands assume zsh (the
default) and Apple Silicon or Intel — both work; the OpenSearch image and ONNX
runtime are multi-arch.

**1. Install prerequisites** (skip what you have):

```bash
brew install --cask dotnet-sdk          # .NET 10 SDK
brew install --cask docker              # Docker Desktop; launch it once
brew install git
```

**2. Clone and build:**

```bash
git clone <repo-url> ~/src/rtfm         # any path works; used as RTFM_HOME below
cd ~/src/rtfm
dotnet build Rtfm.slnx -c Release
```

**3. Start OpenSearch** (Docker Desktop's VM already sets `vm.max_map_count`;
only *native Linux* hosts need to do that by hand):

```bash
docker compose up -d      # or, once step 4 is done: `rtfm init` from anywhere
```

**4. Put `rtfm` and `rtfm-mcp` on your PATH and set `RTFM_HOME`** — append to
your shell profile (the built executables are named plain `rtfm` and
`rtfm-mcp`, no extension):

```bash
cat >> ~/.zshrc <<'EOF'
export RTFM_HOME="$HOME/src/rtfm"
export PATH="$PATH:$RTFM_HOME/src/Rtfm.Cli/bin/Release/net10.0:$RTFM_HOME/src/Rtfm.Mcp/bin/Release/net10.0"
EOF
source ~/.zshrc
```

**5. Verify and index** (first index downloads the embedding model, ~90 MB,
once per machine):

```bash
rtfm ping
rtfm index ~/docs/myproject --project myproject
rtfm status
rtfm search "something you know is in the docs" --project myproject
```

**6. Wire your LLM client** — see
[Wiring into Claude Code](#wiring-into-claude-code) and
[Using RTFM from your other repos](#using-rtfm-from-your-other-repos).
macOS caveat: GUI-launched apps don't read `~/.zshrc`, so a Dock-launched
Claude Code sees neither your PATH additions nor `RTFM_HOME`. Launch Claude
Code from a terminal (it inherits your shell env), or put an absolute path in
that repo's `.mcp.json` instead of relying on either variable.

> **Rebuild gotcha:** same as Windows — a running MCP server locks the built
> DLLs; disconnect sessions before rebuilding.

## CLI reference

`rtfm` with no arguments (or `--help`) prints this overview in the terminal.

| Command               | Arguments                                                                                           | What it does                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
|-----------------------|-----------------------------------------------------------------------------------------------------|---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `rtfm init`           | `[--with-model]`                                                                                    | One-shot bootstrap: starts the OpenSearch container (`docker compose up -d --wait`), verifies connectivity, creates the index + search pipeline. `--with-model` also pre-downloads the embedding model. Works from any directory — the compose file resolves from the current dir, then `RTFM_HOME`, then a copy embedded in the tool itself. Idempotent.                                                                                                                                                                                                                                                           |
| `rtfm ping`           | —                                                                                                   | Health-checks the OpenSearch cluster; color-coded status panel.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `rtfm index`          | `<folder> [--project <name>]`                                                                       | One-shot (re)index of every supported document under `<folder>` — convert → chunk → embed → bulk upsert. Idempotent: re-running replaces each doc's chunks in place. Writes the watch manifest so `watch` starts from a correct baseline. Default project: `default`.                                                                                                                                                                                                                                                                                                                                               |
| `rtfm watch`          | `<folder...> [--project <name>]` &nbsp;or&nbsp; `--all [--project <name>]`                          | Long-running incremental indexer. Watches **one or more folders** (all under one `--project`), or **`--all`** — every folder you have previously indexed, resolved from the watch manifests (optionally filtered by `--project`). All folders share one embedding model and one ingestor in a single process. On start it *reconciles*: anything added/changed/deleted while the watcher was off is caught up. Then edits, adds, renames, and deletes are reflected in the index within seconds (debounced, editor-lock tolerant). Live dashboard on a terminal; plain log lines when redirected. `Ctrl+C` to stop. |
| `rtfm search`         | `<query...> [--project <name> \| --all]`                                                            | Hybrid search (BM25 + semantic kNN, fused). Top 5 hits as ranked cards with score bar, heading breadcrumb, source file, project, and last-modified date. No flag or `--all` spans all projects.                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `rtfm status`         | `[--project <name>] [--stale <days>]`                                                               | Index health: environment (OpenSearch, embedding model cache, watch manifests) and per-project rollups — docs, chunks, vector coverage, source-date span, last index time. `--stale N` lists documents whose source date is older than N days (manual exports drift; age is the signal).                                                                                                                                                                                                                                                                                                                            |
| `rtfm describe`       | `project [<name>] [--all]`                                                                          | Everything RTFM holds for **one** project, laid out `kubectl describe` style: counts and vector coverage, a breakdown by source type (`md`, `pdf`, `jira`, `confluence`, …), watched folders, Jira/Confluence connectors and their monitored sets, `.rtfmdb` connectors, open contradictions, override notes, and the document listing (top 20 by chunk count; `--all` for every one). The name defaults to `RTFM_PROJECT`. Where `status` is one row per project, this is the detail view for one.                                                                                                                  |
| `rtfm contradictions` | `[--project <name>]`                                                                                | Nominated disagreements between documents of the same project: semantically-similar passages with different source dates and differing text (e.g. an old page says the default role is `admin`, a newer one `super-admin`). Nominations, not verdicts — read both sides before trusting either.                                                                                                                                                                                                                                                                                                                     |
| `rtfm note`           | `add <text> [--project] [--doc <path>] \| list \| rm <id>`                                          | Override notes: user-confirmed corrections that live outside the document index and **survive every re-index**. They surface in search as attributed ⚠ overrides and annotate the documents they correct — the original text stays retrievable.                                                                                                                                                                                                                                                                                                                                                                     |
| `rtfm db`             | `list [--project <name>]` &nbsp;or&nbsp; `query <name> "<sql>" [--project <name>] [--max-rows <n>]` | The live-data gateway. `list` shows the `.rtfmdb` connectors found in your indexed folders and each one's access (schema-only / read-only / read+write); `query` runs SQL against one and prints the rows. Only descriptors carrying a `query` block are queryable, and they're read-only unless the block sets `allowWrites`. Results are capped (default 500 rows) and say so when truncated.                                                                                                                                                                                                                     |
| `rtfm jira`           | `config --url <ws> --email <you> [--token-env <VAR>] [--project <name>]` &nbsp;·&nbsp; `index <ISSUE-KEY> [--project <name>] [--depth <n>] [--max-tickets <n>] [--follow-mentions] [--dry-run]` &nbsp;·&nbsp; `watch [--project <name>] [--interval <s>] [--once]` &nbsp;·&nbsp; `purge <ISSUE-KEY>\|--all [--project <name>] [--yes]` &nbsp;·&nbsp; `list`                   | Pull Jira tickets over the Cloud REST API and index them (**read-only** — `rtfm` never writes to Jira). `config` stores a per-project workspace descriptor (URL + email + a `${ENV}` reference to your API token, expanded at call time — the token itself lives only in the environment) and verifies auth. `index <KEY>` pulls the ticket **and follows its links** — issue links, parent, subtasks, and epic children — breadth-first to `--depth` (default 2), bounded by a `--max-tickets` budget (dropped links are reported), and indexes each into `--project` as thread-granular chunks (description + one chunk per comment, breadcrumb `KEY: summary > Comment by author, date`), under source keys `jira://KEY`. Each ticket's **Development panel** — linked branches, pull requests, and commit messages — is pulled too, as its own `> Development > …` chunks (best-effort: if that endpoint is unavailable you get a warning and the ticket still indexes). `--follow-mentions` also chases `KEY-123` mentions in the seed's text; `--dry-run` previews the crawl plan without indexing. Every indexed ticket joins the project's **monitored set**. `watch` polls Jira on an interval (`--interval <s>`, default from config; `--once` for a single pass) and re-indexes any monitored ticket whose `updated` changed — the first poll after a restart catches up on anything changed while it was off. `purge` drops one ticket (or `--all`) from the index and the monitored set. `list` shows configured workspaces. |
| `rtfm confluence`     | `config --url <ws> --email <you> [--token-env <VAR>] [--project <name>]` &nbsp;·&nbsp; `index <PAGE\|FOLDER\|SPACE-URL\|id> [--project <name>] [--space <KEY>] [--depth <n>] [--max-pages <n>] [--dry-run]` &nbsp;·&nbsp; `watch [--project <name>] [--interval <s>] [--once]` &nbsp;·&nbsp; `purge <PAGE-URL\|id>\|--all [--project <name>] [--yes]` &nbsp;·&nbsp; `list`                   | Pull Confluence pages over the Cloud REST API and index them (**read-only**). `config` stores a per-project workspace descriptor (URL + email + a `${ENV}` reference to your API token; default env var `CONFLUENCE_TOKEN`) and verifies auth. `index <URL>` accepts a **page URL** (indexes the page + its whole subtree), a **folder URL** (its subtree), a **space URL** or `--space <KEY>` (the whole space), or a bare page id. `--space` is **repeatable** and combines with a URL/id, so several spaces index in one run (`--space PR --space PH`) — sharing one visited-set and one `--max-pages` budget, so overlapping pages are fetched once and the budget is a ceiling on the run, not per space. RTFM resolves the scope via CQL and then following **in-body page links** breadth-first to `--depth` (default 2), bounded by `--max-pages` (dropped pages reported). Each page renders — headings and all, plus its footer and inline comments — into heading-breadcrumbed chunks under `confluence://{id}`, carrying its version author and date. `--dry-run` previews the scope. Every indexed page joins the project's **monitored set**. `watch` polls Confluence on an interval (`--interval <s>`; `--once` for a single pass) and re-indexes any monitored page whose `version.number` increased — the first poll after a restart catches up on anything changed while it was off. `purge` drops one page (or `--all`) from the index and the monitored set. `list` shows configured workspaces. |
| `rtfm ado`            | `config --url <org URL> [--project <name>] [--token-env <VAR>] [--tenant <id>]` &nbsp;·&nbsp; `index <ID\|URL>... [--project <name>] [--depth <n>] [--max-items <n>] [--follow-mentions] [--dry-run]` &nbsp;·&nbsp; `watch [--project <name>] [--interval <s>] [--once]` &nbsp;·&nbsp; `purge <ID\|URL>\|--all [--project <name>] [--yes]` &nbsp;·&nbsp; `list` | Pull Azure DevOps work items over the REST API and index them (**read-only**, `GET` only). Auth defaults to your **Azure CLI** login (a short-lived token from `az account get-access-token`, never stored); `--token-env` uses a PAT from that environment variable instead. `index` takes ids or work item URLs and **follows every work-item link** (parent, children, related, dependencies) breadth-first to `--depth` (default 2), bounded by `--max-items` (dropped links are reported). Each item becomes thread-granular chunks under `ado://{org}/{id}`: description, acceptance criteria, repro steps, custom rich-text fields, one chunk per comment, and **one chunk per linked pull request** (with its description), plus the linked commits' messages. Every indexed item joins the project's **monitored set**; `watch` re-indexes any whose `System.Rev` moved, which includes new comments and newly linked PRs. `purge` drops one item (or `--all`). `list` shows configured organizations. |
| `rtfm purge`          | `<project> [--yes]`                                                                                 | Removes **everything** for one project: its chunks in OpenSearch, its watch manifests, its contradiction pairs, and its override notes. Shows what's on the block and asks first; `--yes` skips the prompt (and is required when output is redirected). Other projects are untouched.                                                                                                                                                                                                                                                                                                                               |
| `rtfm convert`        | `<path>`                                                                                            | Dev aid: converts one document to markdown on stdout (pipe-friendly, no styling).                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `rtfm chunk`          | `<path>`                                                                                            | Dev aid: converts, then prints the heading-aware chunks with their breadcrumbs.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `rtfm mcp-config`     | `--client <name> [--project <name>] [--dll <path>] [--write [--file <path>] [--force]]`             | Prints a ready-to-paste MCP server config snippet for a client (`cursor`, `vscode`, `zed`, `windsurf`, `cline`, `continue`, `claude-code`, `claude-desktop`). Snippet → stdout (pipeable); target file + caveats → stderr. Defaults to the installed `rtfm-mcp` command; `--dll` emits the from-a-clone form. `--write` merges into a JSON config in place (idempotent, `.bak` backup, refuses commented files; `--force` rewrites them anyway, dropping comments). Run with no `--client` to list them.                                                                                                            |
| `rtfm --version`      | `(-v)`                                                                                              | Prints the installed `rtfm` version.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                |

**Supported document formats**: `.doc` (Confluence MHTML), `.docx`, `.md`,
`.pdf`, `.xlsx`, `.csv`, `.drawio`, `.png`/`.jpg`, `.sql`, `.rtfmdb` (live DB
schema connector) — each with a format-aware extractor, not a dumb text dump.
See [Supported formats & how they're read](#supported-formats--how-theyre-read).

**Projects.** Every chunk is tagged with the `--project` it was indexed under
(default `default`); search and the MCP server filter on it. A file belongs to
one project at a time — re-indexing it under a new name moves it.

**Output conventions.** Results go to stdout, diagnostics and progress to
stderr — so piping or redirecting a command yields only the machine-usable
part, plain and colorless. Exit codes: `0` success, `1` failure, `2` usage
error.

**Semantic tiers.** The first `index`/`search`/`watch` run downloads the local
models (embedder + reranker, ~90 MB each, once per machine, cached under
`LocalApplicationData/rtfm/models`; `rtfm init --with-model` prefetches both).
If a model can't be fetched (offline), commands warn and degrade tier by tier —
no reranker keeps the fused order, no embedder falls back to lexical-only;
nothing breaks.

| Environment variable  | Meaning                                                                                                                                                              |
|-----------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `RTFM_OPENSEARCH_URL` | OpenSearch endpoint (default `http://localhost:9200`)                                                                                                                |
| `RTFM_PROJECT`        | Default project scope for the MCP server (per-call `project` argument overrides; `*` = all)                                                                          |
| `RTFM_MODEL_DIR`      | Embedding-model cache override (e.g. an offline pre-provisioned copy)                                                                                                |
| `RTFM_GENERATED_DIR`  | Where `save_document` stores agent-generated docs (default `LocalApplicationData/rtfm/generated`; point it at a committed folder to get generated analyses reviewed) |

## Indexing Jira tickets

Besides files in a folder, RTFM can pull tickets straight from a Jira Cloud
workspace over its REST API and index them like any other document. This is
**read-only** — RTFM only ever issues `GET`, and has no code path that writes to
your tracker.

**1. Create a Jira API token.** At
[id.atlassian.com/manage-profile/security/api-tokens](https://id.atlassian.com/manage-profile/security/api-tokens),
click *Create API token*, and copy it.

**2. Put the token in an environment variable.** RTFM never stores the token —
its config keeps only a *reference* to an env var (default `JIRA_TOKEN`), which
it expands at call time. Set it so every shell that runs `rtfm` can see it:

```bash
# macOS / Linux — add to ~/.zshrc or ~/.bashrc to persist:
export JIRA_TOKEN='paste-your-token-here'
```

```powershell
# Windows PowerShell — persist for future sessions:
setx JIRA_TOKEN "paste-your-token-here"
# (reopen the terminal so the new value is picked up)
```

**3. Configure the workspace** (once per project). Point RTFM at your
workspace URL and the email of the account the token belongs to. The tickets
you index will belong to the `--project` you name here (the same projects used
everywhere else):

```bash
rtfm jira config \
  --url https://your-company.atlassian.net \
  --email you@your-company.com \
  --project myproject
```

This verifies the credentials immediately (a read-only `GET /myself`) and saves
the descriptor under `LocalApplicationData/rtfm/jira/`. Optional flags set the
defaults for later `index`/`watch` runs: `--max-depth <n>` (link-follow depth,
default 2), `--max-tickets <n>` (crawl budget, default 150), `--poll <seconds>`
(watch interval, default 300), `--follow-mentions`, and `--token-env <VAR>` if
you'd rather name a different environment variable than `JIRA_TOKEN`.

**4. Index a ticket — and everything it links to.**

```bash
# One ticket:
rtfm jira index PROJ-123 --project myproject

# Several at once — one crawl, one shared --max-tickets budget:
rtfm jira index PROJ-123 PROJ-456 PROJ-789 --project myproject

# An epic pulls its stories too — follow links breadth-first, but preview first:
rtfm jira index PROJ-100 --project myproject --dry-run       # show the crawl plan
rtfm jira index PROJ-100 --project myproject --depth 2       # then actually index
```

The crawl follows issue links, parent, subtasks, and epic children, bounded by
the depth and ticket-budget caps (anything the budget cuts is reported, not
silently dropped). Each ticket becomes thread-granular chunks — the description
plus one chunk per comment — carrying the ticket's real author and `updated`
date. They're now searchable exactly like your other docs, including from your
LLM client via `search_docs`.

The ticket's **Development panel** comes along too: linked branches, pull
requests (title, state, source → target branch, repository, author, reviewers
and who approved, URL) and commits, each as its own chunk. That makes
"which PR implemented PROJ-123?" directly answerable — and, more usefully,
puts your **commit messages** in the index, so the reasoning written into a
good one becomes retrievable alongside the docs.

> Two caveats worth knowing. This data comes from the endpoint behind Jira's
> own Development panel, which Atlassian does not publish as a supported API —
> so RTFM treats it as best-effort: if it ever stops answering, you get a
> warning and tickets index without it, never a failed run. And because opening
> or merging a PR doesn't change the ticket's `updated` timestamp, `rtfm jira
> watch` won't notice PR activity on its own; the panel refreshes when the
> ticket itself changes, or on the next `rtfm jira index`.

**5. Keep them fresh.** Every indexed ticket joins the project's *monitored
set*. `watch` polls Jira on an interval and re-indexes any ticket whose
`updated` changed:

```bash
rtfm jira watch --project myproject            # runs until Ctrl+C
rtfm jira watch --project myproject --once     # a single poll (e.g. from cron)
```

**6. Stop monitoring / clean up.**

```bash
rtfm jira purge PROJ-123 --project myproject   # drop one ticket
rtfm jira purge --all --project myproject       # drop every Jira ticket in the project
```

> **Tip.** Because `.mcp.json` sets `RTFM_PROJECT` per repo, an agent working in
> that repo searches its Jira tickets alongside its docs automatically — ask it
> "what was decided on PROJ-123?" and the answer comes from the indexed thread.

## Indexing Confluence pages

RTFM can also pull pages straight from a Confluence Cloud workspace over its
REST API and index them like any other document — a page and its whole subtree,
a folder, or an entire space. Like the Jira integration this is **read-only**:
RTFM only ever issues `GET` and has no code path that writes to your wiki.

**1. Create an API token.** Same as Jira — at
[id.atlassian.com/manage-profile/security/api-tokens](https://id.atlassian.com/manage-profile/security/api-tokens),
click *Create API token*, and copy it. (One Atlassian token works for both
products, but RTFM keeps the configs separate so you *can* use different ones.)

**2. Put the token in an environment variable.** RTFM stores only a *reference*
to an env var (default `CONFLUENCE_TOKEN`), expanded at call time. Set it so
every shell that runs `rtfm` can see it:

```bash
# macOS / Linux — add to ~/.zshrc or ~/.bashrc to persist:
export CONFLUENCE_TOKEN='paste-your-token-here'
```

```powershell
# Windows PowerShell — persist for future sessions:
setx CONFLUENCE_TOKEN "paste-your-token-here"
# (reopen the terminal so the new value is picked up)
```

**3. Configure the workspace** (once per project):

```bash
rtfm confluence config \
  --url https://your-company.atlassian.net \
  --email you@your-company.com \
  --project myproject
```

This verifies the credentials immediately (a read-only `GET /user/current`) and
saves the descriptor under `LocalApplicationData/rtfm/confluence/`. Optional
flags set the defaults for later `index`/`watch` runs: `--max-depth <n>`
(in-body-link follow depth, default 2), `--max-pages <n>` (crawl budget, default
200), `--poll <seconds>` (watch interval, default 300), and `--token-env <VAR>`
to name a different environment variable than `CONFLUENCE_TOKEN`.

**4. Index a page — and everything under it.** `index` accepts whatever you
copy from your browser's address bar:

```bash
# A page and its whole subtree of child pages:
rtfm confluence index "https://your-company.atlassian.net/wiki/spaces/PR/pages/6491078666/Current+PAM+overview" --project myproject

# A folder — everything filed under it (through sub-folders):
rtfm confluence index "https://your-company.atlassian.net/wiki/spaces/PR/folder/6416695310" --project myproject

# A whole space — by its URL, or with --space:
rtfm confluence index "https://your-company.atlassian.net/wiki/spaces/PR/overview" --project myproject
rtfm confluence index --space PR --project myproject

# Several spaces in one run — --space is repeatable (and combines with a URL/id):
rtfm confluence index --space PR --space PH --project myproject

# Preview first (no indexing), and widen/narrow the crawl:
rtfm confluence index --space PR --project myproject --dry-run
rtfm confluence index --space PR --project myproject --max-pages 500 --depth 1
```

Multiple seeds crawl as **one run**, not several: they share a visited-set, so a
page reachable from two of them is fetched once, and `--max-pages` stays a
ceiling on the whole run rather than becoming a per-space allowance. The preview
shows each seed's own count plus the union.

When the run finishes, RTFM draws what it indexed as a tree — Confluence's own
page hierarchy, or Jira's epic → story → subtask chain — so you can see the
shape of what you pulled and spot anything that arrived only because a link
pointed at it:

```
14 page(s) indexed into myproject
├── PPEG Homepage  20 chunks   ← seed
│   ├── P1 Retrospective Template  2 chunks
│   └── Product Development - Technical  1 chunk
│       └── Technical Scrum of Scrums Home Page  1 chunk
│           ├── TSOS - Wednesday September 9, 2020  2 chunks
│           └── TSOS - Wednesday September 23, 2020  6 chunks
```

The scope (subtree / folder / space) is resolved in one query, then in-body
links to other pages are followed breadth-first up to `--depth`, bounded by
`--max-pages` (anything the budget cuts is reported, not silently dropped). Each
page keeps its own headings, so it chunks with sensible breadcrumbs and carries
its version author and date. **Page comments are indexed too** — both footer
(general) and inline; an inline comment carries the highlighted passage it
annotates, so searching for that passage's topic finds the discussion. Replies
are included. The pages
are now searchable like your other docs, including from your LLM client via
`search_docs`.

**5. Keep them fresh.** Every indexed page joins the project's *monitored set*.
`watch` polls Confluence and re-indexes any page whose version changed:

```bash
rtfm confluence watch --project myproject            # runs until Ctrl+C
rtfm confluence watch --project myproject --once     # a single poll (e.g. from cron)
```

`--once` exits with code 1 if anything could not be brought up to date, so a
scheduled job can tell.

> **Note.** `watch` detects **page edits** (it polls each page's version number).
> Adding a *comment* doesn't change the page version, so a comment-only change
> isn't picked up until the page body next changes — re-run `index` to refresh
> comments on demand.

**6. Stop monitoring / clean up.**

```bash
rtfm confluence purge 6491078666 --project myproject   # drop one page
rtfm confluence purge --all --project myproject         # drop every Confluence page in the project
```

> **Tip.** As with Jira, an agent scoped to `myproject` (via `RTFM_PROJECT` in
> `.mcp.json`) searches these wiki pages alongside the project's other docs —
> ask it about a topic and the answer can come straight from the indexed page.

## Indexing Azure DevOps work items

RTFM can pull work items from an Azure DevOps Services organization (Boards) and
index them the way it indexes Jira tickets: a work item, plus everything it links
to, plus the pull requests and commits that implemented it. Like the Atlassian
integrations this is **read-only**: RTFM only ever issues `GET`. It never edits a
work item, posts a comment, or changes a state.

**1. Sign in.** By default RTFM borrows your **Azure CLI** login, so there's no
token to create and nothing secret is stored:

```bash
az login          # once; add --tenant <id> if the organization lives in another tenant
```

RTFM asks `az account get-access-token` for a short-lived token when it needs
one, keeps it in memory only, and refreshes it when it expires. No `az`, or would
rather not use it? Create a **Personal Access Token** with *Work Items: Read* (add
*Code: Read* so pull requests and commits come along) and put it in an
environment variable. The default is `AZURE_DEVOPS_EXT_PAT`, the same variable the
`azure-devops` CLI extension reads.

**2. Configure the organization** (once per project). Paste any URL from the
organization (the org, a project, or a work item). RTFM keeps just the
organization:

```bash
rtfm ado config --url https://dev.azure.com/your-org --project myproject

# or with a PAT instead of the Azure CLI:
rtfm ado config --url https://dev.azure.com/your-org --project myproject --token-env AZURE_DEVOPS_EXT_PAT
```

This verifies the credential right away (a read-only `GET _apis/connectionData`)
and saves the descriptor under `LocalApplicationData/rtfm/ado/`. Optional flags
set defaults for later runs: `--max-depth <n>` (default 2), `--max-items <n>`
(crawl budget, default 150), `--poll <seconds>` (default 300, minimum 60),
`--follow-mentions`, and, for `az` auth, `--tenant <id>` and
`--resource <id>`. You only need `--resource` if your tenant rejects both of the
identifiers RTFM tries for Azure DevOps.

**3. Index work items, and everything they link to.** Pass ids or paste work
item URLs straight from the browser:

```bash
rtfm ado index 4512 --project myproject
rtfm ado index 4512 4513 4600 --project myproject                     # one crawl, one shared budget
rtfm ado index https://dev.azure.com/your-org/Proj/_workitems/edit/4512 --project myproject
rtfm ado index 4000 --project myproject --dry-run                     # preview an epic's crawl first
```

> Use bare ids on the command line. An unquoted `#4512` is a comment in most
> shells, so the argument never arrives.

The crawl follows every work-item link (parent, children, related,
predecessor/successor, duplicates, tests) breadth-first, within the depth and
budget caps. Anything the budget cuts is reported. Each work item becomes
thread-granular chunks: the description, acceptance criteria, repro steps and any
custom rich-text fields, plus one chunk per comment. Chunks carry the item's real
authors and its `ChangedDate`.

**Pull requests and commits come along too.** Each linked pull request becomes its
own chunk (`… > Development > Pull requests > PR 812: …`), including its
**description**. In Azure DevOps that is usually where the reasoning behind a
change is written. Commits are indexed with their full messages. RTFM resolves up
to 20 pull requests and 20 commits per work item, newest first, and states how
many more there are. If your credential can't read one project's code, you get
one warning and that project's items index without the development details.

**4. Keep them fresh.** Every indexed work item joins the project's *monitored
set*. `watch` polls each item's revision number (`System.Rev`) and re-indexes the
ones that moved:

```bash
rtfm ado watch --project myproject            # runs until Ctrl+C
rtfm ado watch --project myproject --once     # a single poll (e.g. from cron)
```

Unlike Jira's `updated` stamp, an Azure DevOps revision also moves when someone
adds a comment or links a pull request. So `watch` picks up new discussion and
new PRs as well as field edits.

**5. Stop monitoring / clean up.**

```bash
rtfm ado purge 4512 --project myproject      # drop one work item
rtfm ado purge --all --project myproject     # drop every work item in the project
```

## Supported formats & how they're read

Every format gets a dedicated extractor whose job is to surface the *knowledge*
in the file, not just its bytes. Two rules apply across the board:

- **Detection is by content, not extension.** Files are sniffed (magic bytes,
  MIME headers, container inspection) because extensions lie — the flagship
  example being Confluence's `.doc` exports, which aren't Word files at all.
- **Everything converges on markdown**, which is then split into heading-aware
  chunks carrying a breadcrumb (`Doc > Section > Subsection`), the source
  path, and the document's own modified date where the format embeds one
  (file mtime otherwise). Chunking, embedding, and search are identical for
  all formats — only the front end differs.

**`.doc` — Confluence "Export to Word" (actually MHTML).** Despite the
extension these are MIME `multipart/related` containers holding
quoted-printable HTML. MimeKit unpacks the container, the HTML part is
decoded, Confluence chrome (page footers, Jira macro tables, layout wrappers)
is stripped in a DOM pass, and the result renders to markdown with the real
`h1–h3` hierarchy intact. The MIME `Date:` header supplies the modified date.

**`.docx` — genuine Word.** Mammoth maps the document's *paragraph styles* to
semantic HTML — a paragraph styled `Heading 1` becomes `<h1>` — then the same
strip-and-render tail as MHTML. The embedded `dcterms:modified` property
supplies the date. Caveat: headings that were manually bolded instead of
styled flatten to plain paragraphs (Word can't tell us they were headings).

**`.md` — Markdown.** Already the target format: a passthrough with light
normalization; the first heading becomes the title.

**`.pdf`.** PDFs carry no real heading semantics, so structure is inferred:
the dominant font size is taken as body text, and short lines set noticeably
larger (or bold) become headings — larger size, higher level. Paragraphs are
rebuilt from line spacing. **Embedded raster images are OCR'd** (see images
below), so a diagram pasted into a PDF still contributes its labels as
`[Image text]` paragraphs. PDF `D:` date strings supply the modified date.
Expect flatter structure than Word exports; tables are extracted as text in
reading order, not reconstructed.

**`.xlsx` — Excel.** Each visible sheet becomes a section (breadcrumb
`workbook > sheet`) with its used range as a pipe table — first row as header,
formulas contributing their *computed* values. Oversized sheets are split by
rows with the header row repeated, so every chunk stays self-describing. The
workbook's modified property supplies the date.

**`.csv`.** A small built-in RFC 4180-ish parser (quoted fields, doubled-quote
escapes, newlines inside quotes) with a delimiter sniff (comma / semicolon /
tab — European exports welcome). One pipe table, filename as title, header
preserved across chunk splits.

**`.drawio` — diagrams as graphs, not pictures.** The mxfile XML is parsed
per page, handling both modern plain pages and the classic compressed
encoding (base64 → raw DEFLATE → URI-decode). Each page becomes a section
listing its **Shapes** — containers inline their children, so an ER table
reads `accounts — PK account_id; tenant_name` — and its **Connections** as
`A → B: label` lines with edge endpoints resolved to the nearest labeled
shape. "Which tables reference X?" is answerable from a diagram. Labels that
are HTML fragments are stripped; metadata-wrapped shapes (e.g. Mermaid
imports) resolve their names through the wrapper.

**`.png` / `.jpg` — OCR.** Standalone images run through a local OCR engine
(PaddleOCR PP-OCRv5 on ONNX Runtime — the models ship inside the tool, no
download, nothing leaves the machine). Screenshots, exported diagram bitmaps,
and whiteboard photos become searchable documents; text extraction is
accurate down to CLI commands with flags. The same engine handles images
embedded in PDFs.

**`.rtfmdb` — live database schemas.** A small JSON connector descriptor —
not a document, a *window*: at every index run RTFM connects to the database
it names (`"provider": "sqlserver"` or `"postgres"`), pulls the schema from
`INFORMATION_SCHEMA`, and renders it exactly like a parsed `.sql` dump (below)
— per-table sections, FK annotations, Referenced-by reverse index — plus
table/column descriptions from the database's own comment catalogs, and a
provenance line with the pull time. Unlike a dump, it can never go stale.
Connection strings support `${ENV_VAR}` placeholders — **use them; never put
credentials in the file** (docs folders get shared and committed):

```json
{ "provider": "postgres", "name": "Billing reference DB",
  "connectionString": "Host=db.internal;Username=readonly;Password=${BILLING_DB_PW};Database=billing" }
```

Add an optional **`query` block** and the same descriptor also becomes a **data
gateway** — your agent can then query the actual rows, not just the schema
(`query_database` over MCP, or `rtfm db query`):

```json
{ "provider": "postgres", "name": "Billing reference DB",
  "connectionString": "Host=db.internal;Username=readonly;Password=${BILLING_DB_PW};Database=billing",
  "query": {
    "connectionString": "Host=db.internal;Username=rtfm_ro;Password=${BILLING_DB_RO_PW};Database=billing",
    "maxRows": 500,
    "timeoutSeconds": 10
  } }
```

This is the point of indexing the schema in the first place: an agent that can
query a database but doesn't know its shape writes garbage SQL. RTFM already
has the schema, so the agent looks it up, *then* writes the query. How the
gateway behaves:

- **Opt-in.** No `query` block, no querying — the descriptor stays
  schema-only. Existing `.rtfmdb` files do not become query endpoints by upgrading.
- **Its own credential (optional).** Schema pull needs catalog read; querying
  needs table read. The `query` block can carry a separate login rather than
  reusing whatever user the schema pull uses. Omit it and it falls back to the
  schema-pull string.
- **Reads by default; writes are a second opt-in.** Add `"allowWrites": true`
  to the query block for a database the agent may modify — handy for seeding a
  local test DB. Without it, a write is rejected (Postgres: `25006` from the
  engine) or rolled back (SQL Server, whose DDL and DML are both transactional)
  and **reported as an error, never as a silent success**. The guard is the
  transaction, not the login, so it holds even if you connect as a superuser.
- **Capped, and honest about it.** Results stop at `maxRows` (default 500, hard
  ceiling 5000) and are flagged `truncated` so the agent narrows its query
  instead of assuming the table ended there.

> **Scope, plainly.** The read guard stops an agent from *accidentally* writing;
> it is not a security boundary, and RTFM does not try to filter your SQL for
> dangerous keywords (CTEs, `SELECT INTO`, and side-effecting functions walk
> straight past that — it would be false comfort). RTFM is a per-dev local tool
> and a `.rtfmdb` points wherever you point it. Point it at local/test databases;
> if you aim it at production, that's your call to make deliberately.

**`.sql` — schemas, parsed structurally.** Not treated as plain text: a
dialect-tolerant DDL scanner (tested against Postgres and T-SQL dumps)
extracts tables with columns, types, and PK / NOT NULL / UNIQUE / DEFAULT
flags; foreign keys both inline and from `ALTER TABLE`; `COMMENT ON`
descriptions; and secondary objects (views, indexes, enums with their
values). Each table renders as **its own section — its own chunk** — with FK
targets on columns and a computed **"Referenced by"** reverse index, so
"which tables reference X" answers from either side; a Relationships overview
maps the whole graph. Seed `INSERT`s are tallied, not indexed. A file with no
recognizable DDL falls back to a fenced `sql` block — still searchable, never
an error.

### Inspecting the index (optional)

For a visual look at the index while debugging, start OpenSearch Dashboards via
the `debug` compose profile (kept out of the default `up` so the core stack
stays lean):

```bash
docker compose --profile debug up -d      # → http://localhost:5601
```

### Wiring into Claude Code

The MCP server is registered as a project-scoped server via a committed
[`.mcp.json`](./.mcp.json), so every developer on a repo gets it on clone. With
the tool installed (above), the config is just the bare `rtfm-mcp` command —
see [Using RTFM from your other repos](#using-rtfm-from-your-other-repos) for the
copy-paste template. It exposes fifteen tools:

| Tool                                                            | Purpose                                                                                                                                                                                                                                 |
|-----------------------------------------------------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `search_docs(query, top_k, project?)`                           | Ranked passages (hybrid lexical + semantic) with project, source, path, breadcrumb, chunk ordinal, last-modified date, text                                                                                                             |
| `get_document(path, project?, around_ordinal?, radius?)`        | One document as markdown, reassembled from its chunks — whole, or just the section around a search hit's ordinal                                                                                                                        |
| `list_sources(project?, full?)`                                 | Indexed docs with title, project, date, chunk count — corpus awareness ("do the docs even cover this?"); unscoped calls across several projects return a per-project summary instead of the full dump                                   |
| `list_projects()`                                               | Every indexed project with doc/chunk counts, recency, and vector coverage — find the right `project` value before scoping                                                                                                               |
| `ping()`                                                        | Fast liveness probe (~5s worst case) — check the stack is up before an expensive call, or verify a restart                                                                                                                              |
| `find_similar(path, top_k, project?)`                           | Semantically related documents, with the best-matching section as the "why"                                                                                                                                                             |
| `list_contradictions(project?, top_k)`                          | Nominated doc-vs-doc disagreements within a project (newer vs older side, dates, excerpts) — the agent verifies and surfaces conflicts                                                                                                  |
| `dismiss_contradiction(id)` / `resolve_contradiction(id, note)` | Close a nomination — dismiss it, or resolve it into an override note anchored to the older side (both require explicit user confirmation)                                                                                               |
| `add_note(text, project?, path?, author?)`                      | Record a **user-confirmed** correction as an override note (the agent must get an explicit yes first); omit `path` for project-level decisions; retry-safe (same text = same note)                                                      |
| `list_notes(project?)` / `remove_note(id)`                      | Review / delete override notes (removal only on explicit user request)                                                                                                                                                                  |
| `save_document(title, markdown, project?, author?)`             | Persist an LLM-produced analysis/report into the corpus ("remember this via rtfm") — written as a real `.md` under `RTFM_GENERATED_DIR`, indexed immediately, provenance line added, same title replaces                                |
| `list_databases(project?)`                                      | The `.rtfmdb` connectors available to query, whether each opted in, and whether it's `writable` — see [`.rtfmdb`](#supported-formats--how-theyre-read)                                                                                  |
| `query_database(database, sql, max_rows?, project?)`            | Run SQL against a live database and get rows back as a markdown table. Opt-in per descriptor, capped, `truncated` flagged, **read-only unless the descriptor allows writes**. The agent reads the indexed schema first, then writes SQL |

Scope for all tools is set by the `RTFM_PROJECT` env var in `.mcp.json` (omit or
pass `project="*"` to search across all projects). Path arguments accept the
full `path` from other tools' results or a bare filename.

If you installed the tools globally, `.mcp.json` uses `"command": "rtfm-mcp"`
and needs nothing built. The committed file in *this* repo instead points at the
built DLL so contributors working from a clone can run the server they're
editing — for that path, build in Release first (`dotnet run` would emit build
output onto stdout and corrupt the stdio transport). Either way, use `/mcp` in
Claude Code to confirm `rtfm` connected and see its tools; editing `.mcp.json`
needs a Claude Code restart to take effect.

### Using RTFM from your other repos

RTFM is designed to serve **many codebases at once**: OpenSearch and its index
are shared, each Claude Code instance spawns its own `rtfm-mcp` process, and the
per-chunk `project` field keeps corpora from blurring together.

One-time, per machine — [install the tools](#install-as-a-net-global-tool),
then index each project's docs under its own name:

```bash
rtfm index ~/docs/payments --project payments
rtfm index ~/docs/pam      --project pam
```

Then drop this `.mcp.json` into each consuming repo — it is the same template
everywhere; only `RTFM_PROJECT` changes:

```json
{
  "mcpServers": {
    "rtfm": {
      "command": "rtfm-mcp",
      "env": {
        "RTFM_OPENSEARCH_URL": "http://localhost:9200",
        "RTFM_PROJECT": "payments"
      }
    }
  }
}
```

Notes:

- `rtfm-mcp` resolves off your PATH (the `dotnet tool` shim in `~/.dotnet/tools`),
  so the template is identical on every machine and repo — no per-dev paths to
  commit. Committing this file is safe.
- Claude Code prompts for approval the first time each repo uses the server —
  expected, not a bug.
- Sessions auto-scope to their repo's `RTFM_PROJECT`; the agent can still pass
  `project="*"` to compare across projects, and every hit carries its `project`
  for attribution.
- Alternatively, `claude mcp add --scope user rtfm …` registers the server once
  for your user across all repos — but then there's no per-repo scoping; you
  trade the committed template for "all projects unless the agent filters".
- Each running instance loads its own embedding model (~100–200 MB RAM) on
  first search.

<details>
<summary><b>Running the MCP server from a clone instead</b> (contributors editing RTFM)</summary>

If you didn't install the tool and want Claude Code to run the server *you're
building*, point at the built DLL via a per-dev `RTFM_HOME`:

```jsonc
{
  "mcpServers": {
    "rtfm": {
      "command": "dotnet",
      "args": ["${RTFM_HOME:-.}/src/Rtfm.Mcp/bin/Release/net10.0/rtfm-mcp.dll"],
      "env": { "RTFM_OPENSEARCH_URL": "http://localhost:9200", "RTFM_PROJECT": "payments" }
    }
  }
}
```

Set `RTFM_HOME` to your clone (PowerShell:
`[Environment]::SetEnvironmentVariable('RTFM_HOME', 'D:\Projects\rtfm', 'User')`;
bash/zsh: `export RTFM_HOME=~/src/rtfm`). Claude Code expands `${RTFM_HOME:-.}`
at launch, and the `.-` fallback makes the same file work inside the rtfm repo
itself. Build in Release first, and note a running server holds a lock on the
built DLL — disconnect instances before rebuilding.
</details>

### Using RTFM from Claude Desktop

Claude Desktop shares the same index, notes, and generated documents — a
document you saved from a Claude Code session is retrievable from a Desktop
chat. Two wiring differences from Claude Code: Desktop has its own config file,
and it's **GUI-launched, so it doesn't read your shell profile** — a bare
`rtfm-mcp` may not be on its PATH (especially a Dock-launched app on macOS). The
robust choice is the **absolute path to the installed tool shim**:

Edit the config (Settings → Developer → Edit Config, or open it directly):

| OS      | Config file                                                       | Tool shim (`command`)                                  |
|---------|-------------------------------------------------------------------|--------------------------------------------------------|
| Windows | `%APPDATA%\Claude\claude_desktop_config.json`                     | `%USERPROFILE%\.dotnet\tools\rtfm-mcp.exe`             |
| macOS   | `~/Library/Application Support/Claude/claude_desktop_config.json` | `~/.dotnet/tools/rtfm-mcp` (expand `~` to a full path) |

Add an `mcpServers` block (keep whatever else is in the file), with the absolute
shim path as `command`:

```json
{
  "mcpServers": {
    "rtfm": {
      "command": "C:\\Users\\you\\.dotnet\\tools\\rtfm-mcp.exe",
      "env": {
        "RTFM_OPENSEARCH_URL": "http://localhost:9200"
      }
    }
  }
}
```

(macOS: `"command": "/Users/you/.dotnet/tools/rtfm-mcp"`. If you didn't install
the tool and want to run from a clone, use the built DLL instead:
`"command": "dotnet", "args": ["/absolute/path/to/rtfm-mcp.dll"]` — and an
absolute `dotnet` too if the Dock launch can't find it, e.g.
`/usr/local/share/dotnet/dotnet`.)

Notes:

- **Restart means full quit** — Claude Desktop stays resident; quit it from
  the tray/menu-bar icon, then relaunch. The `rtfm` tools appear under the
  chat input's tools/connectors icon.
- **Project scope:** Desktop isn't bound to a repo, so omitting `RTFM_PROJECT`
  (= search all projects, every hit attributed) is the sensible default. Add
  `"RTFM_PROJECT": "yourproject"` to the `env` block to pin it.
- OpenSearch must be running (`rtfm init`, or Docker Desktop autostart).

### Wiring into other MCP clients

RTFM's server is a **standard stdio [MCP](https://modelcontextprotocol.io/)
server** — nothing about it is Claude-specific. Any MCP-capable coding agent can
use it; only each client's *config file format* differs. The tools, and the
guidance baked into their descriptions, work with any capable model.

The easy button is to let RTFM print the right snippet for your client:

```bash
rtfm mcp-config --client cursor  --project payments   # Cursor
rtfm mcp-config --client vscode  --project payments   # VS Code (Copilot agent mode)
rtfm mcp-config --client zed                          # Zed
rtfm mcp-config                                        # list all supported clients
```

The snippet prints to **stdout** (pipe it straight into a config file); the
target path and any caveats print to **stderr**. It assumes the `rtfm-mcp`
global tool is on your PATH ([install it](#install-as-a-net-global-tool)); pass
`--dll <path>` to emit the from-a-clone form (`dotnet <rtfm-mcp.dll>`) instead.

Add `--write` to **merge it into a config file for you** instead of printing:

```bash
rtfm mcp-config --client claude-code --write            # merge into ./.mcp.json
rtfm mcp-config --client cursor --write --project pam    # merge into ./.cursor/mcp.json
rtfm mcp-config --client zed --write --file ~/.config/zed/settings.json
```

`--write` is idempotent (replaces the `rtfm` entry, keeps every other server and
top-level key), backs the file up (`.bak`) first, and — importantly — **refuses
to rewrite a file that contains comments** (JSONC), printing the snippet to paste
instead so it never eats your comments. Add `--force` to rewrite a commented file
anyway (comments are dropped — System.Text.Json can't preserve them — but the
`.bak` is your safety net). Claude Code / Cursor / VS Code default to their
project-local file; other clients need an explicit `--file`. Continue's YAML
config is print-only.

| Client                  | Config file                                         | Shape                                   |
|-------------------------|-----------------------------------------------------|-----------------------------------------|
| Claude Code             | `.mcp.json` (repo root)                             | `mcpServers`                            |
| Claude Desktop          | `claude_desktop_config.json`                        | `mcpServers` (absolute command path)    |
| Cursor                  | `.cursor/mcp.json` or `~/.cursor/mcp.json`          | `mcpServers`                            |
| Windsurf                | `~/.codeium/windsurf/mcp_config.json`               | `mcpServers`                            |
| Cline                   | `cline_mcp_settings.json` (extension → MCP Servers) | `mcpServers`                            |
| VS Code (Copilot agent) | `.vscode/mcp.json`                                  | `servers` + `"type": "stdio"`           |
| Zed                     | `settings.json`                                     | `context_servers`                       |
| Continue                | `~/.continue/config.yaml`                           | `mcpServers:` (YAML) — *verify version* |

Two portability notes:

- **Prefer the installed `rtfm-mcp` command** on non-Claude clients. The
  `${RTFM_HOME:-.}` env-expansion trick in this repo's `.mcp.json` is a *Claude
  Code* convenience — not every client expands `${...}`. The global tool is a
  bare command on PATH, so there's nothing to expand.
- **Per-project scope** (`RTFM_PROJECT`) is just an env var in whichever config
  file your client uses, so it works everywhere; omit it to search all projects.

Config file locations move between client versions — if a path above is stale,
check that client's current MCP docs. The *shape* (the JSON/YAML key) is the
stable part.

## Documentation

- [`CLAUDE.md`](./CLAUDE.md) — architecture, locked design decisions, tech stack,
  and the phased development plan.

## Releasing

Publishing to [nuget.org](https://www.nuget.org/) is automated
([`.github/workflows/release.yml`](.github/workflows/release.yml)): pushing a
`v*.*.*` tag runs the full cross-OS test matrix, then packs and pushes both
tools. Both `Rtfm.Cli` and `Rtfm.Mcp` version off `<Version>` in
[`Directory.Build.props`](./Directory.Build.props) — the single source of
truth — and the pipeline fails loudly if the tag doesn't match it.

One-time setup: add a repo secret **`NUGET_API_KEY`** (nuget.org → Account →
API Keys; scope *Push*, glob `Rtfm.*`). To cut a release:

```bash
# 1. Bump <Version> in Directory.Build.props and the version badge in README.md
# 2. Commit, then tag and push:
git tag v1.0.0
git push origin v1.0.0        # → tests → pack → publish to nuget.org
```

The push uses `--skip-duplicate`, so re-running a tag that's already published
is a no-op rather than an error. nuget.org package IDs are permanent and
versions can be unlisted but never overwritten — bump deliberately.

## License

[MIT](./LICENSE)
