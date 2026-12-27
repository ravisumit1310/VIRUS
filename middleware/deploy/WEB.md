# Read-only internet tools

JARVIS can propose two MCP tools in **Agent task** mode:

| Tool | Input | Result |
| --- | --- | --- |
| `web.fetch` | One public HTTPS URL | Title, source URL, and up to 3,000 characters of page text. Large HTML pages use a 300 KB excerpt and set `truncated: true`. |
| `web.search` | Query of at most 200 characters | Up to five titles, source URLs, and short snippets from SearXNG. |

The gateway validates the tool name and argument shape. The MCP host accepts only public HTTPS page URLs on port 443 for `web.fetch`. It checks DNS addresses at connection time and blocks loopback, private, link-local, and tailnet addresses. It does not follow redirects or execute scripts. It rejects non-text pages and reads at most 300 KB of a page, even when the page is larger. Web content is untrusted data in the next Gemma prompt. The existing approval path remains required for write actions.

Some sites reject requests without a User-Agent. The reader identifies itself as `JarvisReader` in its User-Agent. A site can still deny automated access. The MCP tool returns a short error code such as `WEB_HTTP_403`; MI logs the tool name and code and shows a clear task error. Inspect MI logs with `sudo journalctl -u jarvis-gateway@staging -n 100 --no-pager`. Do not treat a site's HTTP 403 as a gateway connection failure.

## Search service requirement

`web.search` needs a SearXNG instance reachable **from MI**, preferably bound only to `127.0.0.1`. Enable `json` in SearXNG's `search.formats`; many public instances disable it. Its supported API is `GET /search?q=...&format=json`. See the [SearXNG search API](https://docs.searxng.org/dev/search_api) and [search formats setting](https://docs.searxng.org/admin/settings/settings_search.html).

Before adding MI configuration, verify the service with:

```sh
curl --fail --silent --show-error 'http://127.0.0.1:8080/search?q=weather&format=json'
```

The result must contain a JSON `results` array. Then set this in MI's protected `/etc/jarvis/staging.env` and restart the staging gateway:

```text
JARVIS_SEARCH_URL=http://127.0.0.1:8080/search
```

The gateway does not advertise `web.search` to Gemma until this value is set. `web.fetch` needs no search service, but MI must be able to make outbound HTTPS requests. No inbound public port is needed for either tool. Ollama remains tailnet only on Lenovo.

## Test after deployment

In BEN, select **Agent task** and ask: “Read https://example.com and tell me the page title and source URL.” Confirm the answer cites the URL. Then ask for a current topic and confirm a search result URL appears. Test a URL that resolves to a private address and verify the task fails without fetching it. Normal Chat mode does not call MCP tools. No claim about live internet access should be made until these MI tests pass.
