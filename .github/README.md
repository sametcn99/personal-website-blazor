# Personal Website - Blazor

A Blazor-based personal website built with .NET 10.0, featuring a flat feature-based architecture, server-side interactivity, and content-driven pages. This project is a Blazor reimplementation of my original Next.js-based site [github.com/sametcn99/personal-website](https://github.com/sametcn99/personal-website).

## Project Purpose

- Explore Blazor as a full-stack web framework for content-heavy sites
- Apply clean, maintainable architecture patterns within the .NET ecosystem
- Build a production-ready personal site with SSR, API endpoints, and real-time interactivity

## Architecture

The project uses a **flat feature-based architecture** — all layers live at the root. Instead of a traditional Clean Architecture solution with multiple `.csproj` files, the app is organized into feature folders and logical layers within a single web project:

### Design Decisions

- **Single project, flat layout** — No nested solution folders or multi-project references. All code lives under one `.csproj`, reducing build complexity and project reference overhead.
- **Feature-based component organization** — Components are grouped by domain feature (`Blog/`, `Gists/`, `Repositories/`) rather than by type. Shared components live under `Shared/`.
- **Interface-Service separation** — Service contracts in `Interfaces/`, implementations in `Services/`. Registered via DI in `Program.cs`.
- **MVC Controllers for APIs** — REST endpoints use attribute-routed `[ApiController]` classes rather than minimal APIs, providing clearer structure and testability.
- **InteractiveServer render mode** — All Blazor components run server-side via SignalR. No WebAssembly client project needed.
- **MDX content pipeline** — Posts, gists, and projects are authored as `.mdx` files with YAML frontmatter, parsed at runtime by `ContentService`.

## Tech Stack

| Category                | Technology                                        |
|-------------------------|---------------------------------------------------|
| **Framework**           | ASP.NET Core Blazor Server (.NET 10.0)            |
| **Render Mode**         | InteractiveServer (SignalR-based)                 |
| **API Layer**           | ASP.NET Core MVC Controllers (`[ApiController]`)  |
| **Markdown**            | Markdig (MDX/MD parsing, YAML frontmatter)        |
| **HTML Processing**     | HtmlAgilityPack (HTML-to-component mapping)       |
| **YAML**                | YamlDotNet (frontmatter parsing)                  |
| **GitHub API**          | Named HTTP clients with timeouts and snapshot caching |
| **Caching**             | `IMemoryCache` and a shared publication index    |
| **Analytics**           | Umami (self-hosted, privacy-friendly)             |
| **Diagrams**            | Mermaid.js (client-side rendering via JS interop) |
| **Syntax Highlighting** | Local highlight.js and optional Monaco editor         |
| **Deployment**          | Docker (multi-stage build, Kestrel)               |

## Features

- [x] **MDX Content Pipeline** — YAML frontmatter parsing, table of contents extraction, searchable text generation
- [x] **Blog, Gists, Projects** — Three content sections with list/detail views, tag filtering, and date sorting
- [x] **GitHub Repository Browser** — Live repo listing with sort (stars, updated, created), language filter, fork badges, and star counts
- [x] **Site-wide Search** — Global search across all content types, social links, and GitHub repositories with debounced input
- [x] **Random Article Navigation** — Random post/gist/project suggestions below article prev/next navigation
- [x] **HTML-to-Blazor Component Mapping** — Automatic conversion of markdown-rendered HTML to Blazor components (code blocks, blockquotes, details/summary, tables, mermaid diagrams)
- [x] **Monaco Editor Code Blocks** — Open the editor on demand from a highlighted code sample
- [x] **Mermaid.js Diagrams** — Client-side diagram rendering in markdown content
- [x] **RSS/Atom + JSON Feed** — `/rss.xml` and `/feed.json` endpoints for content syndication
- [x] **Dynamic Sitemap** — Auto-generated `/sitemap.xml` based on content structure
- [x] **Full SEO** — Meta tags, Open Graph, Twitter Cards, manifest, robots.txt
- [x] **Security Headers** — CSP, X-Frame-Options, X-Content-Type-Options, Referrer-Policy, Permissions-Policy
- [x] **API Rate Limiting** — Per-IP sliding window rate limiter (120 req/min) on `/api/*` routes
- [x] **Response Caching** — Configurable cache headers for static assets, feeds, and manifest
- [x] **Forwarded Headers** — Proxy-aware (X-Forwarded-For, X-Forwarded-Proto, X-Forwarded-Host)
- [x] **Antiforgery Protection** — Built-in CSRF validation for state-changing requests
- [x] **CV Page** — Markdown-rendered CV with English/Turkish download links
- [x] **Social Links** — Configurable social link provider with Umami event tracking
- [x] **Dark Theme** — Custom CSS with CSS custom properties, no component library dependency
- [x] **Docker Support** — Multi-stage Dockerfile with .NET SDK build and ASP.NET runtime

## Setup

### Requirements

- .NET 10 SDK and Bun 1.5.0

### Running Locally

```bash
cd personal-website-blazor
dotnet run --launch-profile http
```

Or with hot reload:

```bash
dotnet watch
```

Open `http://localhost:5117` in your browser.

### Publication and external data

The server loads posts, gists and projects once at startup. Each file needs a unique slug within its section, a title and an explicit published status. Keep drafts outside the release tree. Restart the server after editing content. The Docker build runs the publication check before packaging.

GitHub API access is optional. Configure GitHub__Token through the platform secret manager for higher quotas. Raw README and npm traffic never use that token. Project statistics refresh in the background every 45 minutes in production. Set GitHub__RefreshMetrics=false to disable the worker. API calls can reuse the last successful response for up to 24 hours. With no usable data they return 503 and Retry-After.

Activity caches successful film, series and game metadata for seven days. Each process shares one lookup per key. The first request after a week triggers a background refresh and can use the old result until it is 30 days old. Failed lookups back off for 15 minutes in memory. Mount a dedicated named volume at `/app/media-cache` (writable by the app user) to preserve results across container replacements. Override `Media__CachePath` to relocate it. The cache stores metadata and image URLs. Browsers still load images from the original provider.

The container stores the public Outline snapshots in a separate `activity` subdirectory of the same volume. Set `Activity__CachePath` separately if you move the volume. The diary, lists, Now and Life Updates keep their own 15-minute refresh interval.

GET /health checks liveness. GET /health/ready checks the content index, profiles and web assets independently of GitHub. The PersonalWebsite meter tracks disconnects, rejected requests, publication count and repository snapshot age in seconds (-1 before the first success). ASP.NET Core provides request duration metrics.

Use AllowedHosts for accepted host names and TrustedProxies for semicolon-separated IP addresses or DNS names of the immediate proxy. Only the last hop can forward the protocol and client IP. The container defaults to coolify-proxy. Restart it after a proxy address change. Public links use https://sametcc.me. The app runs as the app user. Keys require a writable /app/data-protection-keys directory. Without shared storage, replacing a container can invalidate open forms.

### Regression checks

Run dotnet test personal-website-blazor.slnx. To check real Blazor connections, publish the site and run scripts/verify-interactions.cjs with Node, passing the local origin as its argument. The script requires Playwright and Chromium. CHROMIUM_PATH can select a local Chromium executable.

## Running with Docker

```bash
docker build -t personal-website-blazor .
docker run -p 8080:8080 personal-website-blazor
```

## Project Structure Details

### Content Pipeline

Content files live in `content/{posts,gists,projects}/` as `.mdx` files. Each file has YAML frontmatter:

```yaml
---
title: "Post Title"
publishedAt: "2025-01-15"
summary: "Brief description"
tags: ["csharp", "blazor"]
---
```

`ContentService` parses these at startup, builds an in-memory index, and serves them via scoped methods. Search operates over the indexed `SearchableText` field.

### HTML Renderer

`HtmlRenderer` is a custom Blazor component that takes raw HTML (from Markdig output) and maps elements to Blazor components:

- `<pre><code>` → `CodeComponent` (highlight.js with Monaco on demand)
- `<blockquote>` → `HtmlBlockquote`
- `<details>` → `HtmlDetails`
- `<table>` → Styled table with responsive wrapper
- `<div class="mermaid">` → `MermaidDiagram` (client-side JS rendering)

### API Controllers

| Controller              | Routes                                        | Purpose                                         |
|-------------------------|-----------------------------------------------|-------------------------------------------------|
| `ContentController`     | `/api/content/*`, `/api/readme`, `/api/repos` | Published content, GitHub README, repository listing |
| `ProfileController`     | `/api/profile`, `/api/about`, `/api/timeline`, `/api/skills`, `/api/profile/github` | Structured author and GitHub profile data |
| `MetadataController`    | `/llms.txt`, `/llms-full.txt`, `/auth.md`, `/.well-known/*`, `/manifest.webmanifest`, `/opengraph-image` | Agent discovery, Auth.md/OAuth metadata, MCP Server Card, PWA manifest, Open Graph SVG image |
| `SyndicationController` | `/rss.xml`, `/sitemap.xml`, `/feed.json`      | RSS feed, sitemap, JSON feed                    |

### Middleware Pipeline (Program.cs)

1. Exception handler (production only)
2. Forwarded headers
3. Localization and rate limiting (120 requests per IP per minute, six simultaneous expensive requests)
4. HSTS + HTTPS redirect (production only)
5. Security headers (CSP, X-Frame-Options, etc.)
6. Response cache policy (static assets, feeds, manifest)
7. Antiforgery validation
8. MVC Controllers (`MapControllers()`)
9. Razor Components (`MapRazorComponents` + InteractiveServer)
