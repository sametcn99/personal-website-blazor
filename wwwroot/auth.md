# Public agent access

The public website API and the read-only MCP server at /mcp require no authentication.
The site does not issue access tokens, register clients or provide an OAuth server.
Do not send credentials or private information in URLs, headers, search queries or tool inputs.

Use [OpenAPI](/openapi.json) for the HTTP interface and the [MCP server card](/.well-known/mcp/server-card.json)
for tool discovery. Browser requests to MCP must come from this website. Non-browser clients may omit Origin.
Respect HTTP 429 and Retry-After responses.
