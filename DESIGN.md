# Design System

## Direction

The site is a working field engineer's notebook for software writing. It should feel maintained, measured, and used rather than presented as a polished portfolio display. Writing leads every composition; projects, repositories, and credentials act as supporting records.

Avoid the previous dark developer-dashboard language: repeated cards, blue accents, generic hero/CTA arrangements, terminal decoration, glass panels, and technology-logo walls do not belong to this system.

## Visual World

Graphite Neutral 4 uses dark graphite surfaces, warm gray text and a light blue navigation accent. Keep the same range of grays in SloppyBird.

- Headings are slightly lighter than body text. Underline inline links so they remain easy to spot.
- Reserve blue for navigation, keyboard focus, selection and active controls. Keep semantic feedback independent.
- Fine rules and measured grid lines come from field notebooks and technical drawings. Use them to organize real records, never as arbitrary decoration.
- Surfaces remain mostly flat. Depth appears only where a physical loose sheet or floating control needs separation.

## Typography

- `Familjen Grotesk` is the reading and interface face. Its open shapes support long documents while retaining a practical character.
- `Azeret Mono` is reserved for dates, counts, code, measurements, language labels, and compact system state. It must not be used as a generic technical costume.
- Display headings use tight but readable tracking, never below `-0.04em`.
- Article copy targets a narrow 43rem reading surface, approximately 65-75 characters per line, with generous line height.
- Hierarchy comes from scale, placement, and whitespace rather than uppercase eyebrow labels.

## Color Tokens

The source of truth is `wwwroot/css/core.css`. Mirror the relevant values in `Services/SiteThemeSvg.cs` for icons, metadata and Open Graph images.

- Background and header: `#18191d`
- Surfaces, from base to elevated: `#1e1f24`, `#232429`, `#28292d`, `#303136`
- Body and secondary text: `#c2c1bd`, `#a4a5a3`
- Links and headings: `#c9c9c5`, `#d7d6d2`
- Navigation and focus: `#91c4ff`
- Dividers: `#38393d`, `#505157`
- Success: `#00ca50`

Semantic error, warning, info, and success values remain available for system feedback. Do not repurpose them as section colors.

## Layout

- The site shell owns navigation and footer width. Pages own their content container; never nest `.page-container` elements.
- General surfaces use the 74rem site container.
- Reading surfaces use the 49rem article measure.
- The homepage opens with the most recently published or updated article and its cover. The recent writing list starts with the next article. Lists and articles prioritize a clear vertical reading line.
- Section spacing is larger than spacing inside a content group. Headings always receive more space above than below.

## Components

### Header

The sticky header is a compact index strip, not a hero. The name remains visible, primary routes use plain text, and search is a small tool at the edge.

### Archive Ledger

The home archive links, counts and search share a single row between two rules. On small screens the links form two columns above search.

### Archive Search

Search is a focused, site-wide dialog opened from the header or homepage index row. Opening it moves focus directly to the input; Escape, the close control, and the backdrop return to the underlying page. Results remain open ledger rows rather than nested cards.

### Record Lists

Writing, gists, and projects use a compact numbered index with visible record counts, tags, dates, and open rows separated by rules. Titles lead; date and type metadata stay secondary. Repositories and search results inherit the same ledger behavior without forcing identical content density. Avoid enclosing every record in a rounded rectangle.

The `/content` route is the complete archive. It merges writing, gists, and projects into the same index and adds a content-type filter while preserving the shared search and sort behavior.

### Controls

Buttons and inputs use small radii. Primary actions use a light gray fill with graphite text. Keyboard focus uses a blue indicator. Pills are reserved for filters and compact state choices.

### Articles

Article headings create the document hierarchy. H2 headings begin a new measured section with a top rule. Code, tables, blockquotes, details, images, and Mermaid diagrams must retain readable overflow and keyboard behavior.

## Motion

Motion is restrained and causal. The system may extend a measurement mark, brighten an active record, or reveal search state. Avoid staggered section entrances and identical hover movement across every element. Respect `prefers-reduced-motion`.

## Responsive Rules

- At 900px, the writing and notes columns stack. At 760px, the featured cover moves above the headline.
- Below 880px, the header becomes two rows and navigation remains horizontally reachable.
- Below 720px, list metadata stacks and articles use the mobile reading gutter.
- Below 640px, filter controls stack, footer content becomes vertical, and download controls become full width.
- The article TOC rail appears only at 1366px and above; the inline TOC remains the fallback.

## Accessibility

- Preserve semantic landmarks, heading order, native details behavior, and full-row link targets.
- All interactive controls require visible keyboard focus and meaningful text labels.
- Do not encode state by color alone.
- Keep body and placeholder contrast readable on every surface.
- Reduced-motion and print modes are part of the shipped system, not optional polish.

## File Boundaries

- `wwwroot/css/core.css`: tokens, reset, type, and layout primitives.
- `wwwroot/css/components.css`: site shell, controls, feedback, and shared components.
- `wwwroot/css/home.css`: homepage composition only.
- `wwwroot/css/content.css`: lists, articles, rendered MDX, code, and TOC.
- Component-isolated CSS remains responsible for geometry intrinsic to that component, such as image and Mermaid viewers.
