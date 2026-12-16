"""Static checks for the built Start Launcher website. Run: npm run check
(or `npm run build` and then `python tools/check_site.py`).

Checks every *.html file in dist/:
  - tag balance (html.parser; void elements ignored), duplicate ids
  - every href/src/srcset/poster target exists; #fragments exist in the target page
  - no external URLs except the GitHub repo, site domain and author URL from src/site.config.ts
    (legal.html may also use mailto:/tel: and link to the WKO register and RIS; license.html
    and privacy.html may link to third-party licenses and GitHub's privacy statement)
  - every <img> has an alt attribute; every page has <title>, meta description, <main>
  - legal.html carries <meta name="robots" content="noindex"> (it must never be indexed)
  - styles.css / site.js reference no external resources
Exit code 0 = all good, 1 = problems found.
"""
from html.parser import HTMLParser
from pathlib import Path
import re
import sys

PROJECT = Path(__file__).resolve().parent.parent
ROOT = PROJECT / "dist"
VOID = {"area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"}


def config_value(key):
    m = re.search(rf"^\s*{key}:\s*'([^']*)'", (PROJECT / "src" / "site.config.ts").read_text(encoding="utf-8"), re.M)
    if not m:
        sys.exit(f"src/site.config.ts: no '{key}' found")
    return m.group(1)


# External URLs pages may link to: the GitHub repo, the site's own domain (Open Graph) and the
# author's website. The buy URL is allowed too once it is a real https:// checkout link.
ALLOWED_EXTERNAL = tuple(
    v.rstrip("/") + "/" if k == "domain" else v
    for k in ("github", "domain", "buyUrl", "authorUrl")
    if (v := config_value(k)).startswith("https://")
)
# The legal notice may also link to the trade register / law database and give contact links.
LEGAL_PAGE = "legal.html"
LEGAL_EXTERNAL = ("https://firmen.wko.at/", "https://www.ris.bka.gv.at")
LEGAL_SCHEMES = ("mailto:", "tel:")
# Pages that must never show up in search engines.
NOINDEX_PAGES = {LEGAL_PAGE}
# Other pages that cite outside sources: the license page links the third-party licenses, the
# privacy page the host's privacy statement.
PAGE_EXTERNAL = {
    "license.html": ("https://github.com/dotnet/", "https://github.com/CommunityToolkit/"),
    "privacy.html": ("https://docs.github.com/",),
}
PLACEHOLDER_FRAGMENTS = {"#TODO-buy-url"}
# The buy URL may be a mailto: link (purchase by e-mail).
BUY_URL = config_value("buyUrl")


class Page(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.stack, self.errors, self.ids, self.refs = [], [], [], []
        self.tags = set()
        self.has_desc = False
        self.robots = ""

    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        self.tags.add(tag)
        if tag not in VOID:
            self.stack.append((tag, self.getpos()))
        if "id" in a:
            self.ids.append(a["id"])
        if tag == "img" and "alt" not in a:
            self.errors.append(f"line {self.getpos()[0]}: <img> without alt")
        if tag == "meta" and a.get("name") == "description" and a.get("content"):
            self.has_desc = True
        if tag == "meta" and (a.get("name") or "").lower() == "robots":
            self.robots = (a.get("content") or "").lower()
        for attr in ("href", "src", "poster"):
            if a.get(attr):
                self.refs.append((tag, attr, a[attr], self.getpos()[0]))
        if a.get("srcset"):
            for part in a["srcset"].split(","):
                self.refs.append((tag, "srcset", part.strip().split(" ")[0], self.getpos()[0]))
        if tag == "meta" and (a.get("content") or "").startswith("http"):
            self.refs.append((tag, "content", a["content"], self.getpos()[0]))

    def handle_startendtag(self, tag, attrs):
        self.handle_starttag(tag, attrs)
        if tag not in VOID and self.stack and self.stack[-1][0] == tag:
            self.stack.pop()

    def handle_endtag(self, tag):
        if tag in VOID:
            return
        if not self.stack:
            self.errors.append(f"line {self.getpos()[0]}: stray </{tag}>")
            return
        if self.stack[-1][0] == tag:
            self.stack.pop()
            return
        open_tag, pos = self.stack[-1]
        self.errors.append(f"line {self.getpos()[0]}: </{tag}> closes <{open_tag}> opened at line {pos[0]}")
        # recover: pop up to the matching tag if present
        for i in range(len(self.stack) - 1, -1, -1):
            if self.stack[i][0] == tag:
                del self.stack[i:]
                break


def main():
    if not ROOT.is_dir():
        print("dist/ not found. Run `npm run build` first (or `npm run check`).")
        return 1
    problems = []
    pages = {}
    for f in sorted(ROOT.glob("*.html")):
        p = Page()
        p.feed(f.read_text(encoding="utf-8"))
        p.close()
        pages[f.name] = p
        for tag, pos in p.stack:
            p.errors.append(f"line {pos[0]}: <{tag}> never closed")
        dups = {i for i in p.ids if p.ids.count(i) > 1}
        if dups:
            p.errors.append(f"duplicate ids: {sorted(dups)}")
        for t in ("title", "main", "header", "footer", "nav"):
            if t not in p.tags:
                p.errors.append(f"missing <{t}>")
        if not p.has_desc:
            p.errors.append("missing meta description")
        if f.name in NOINDEX_PAGES and "noindex" not in p.robots:
            p.errors.append('missing <meta name="robots" content="noindex">')
        problems += [f"{f.name}: {e}" for e in p.errors]

    checked = 0
    for name, p in pages.items():
        for tag, attr, url, line in p.refs:
            checked += 1
            where = f"{name}:{line} {tag}[{attr}]={url}"
            if name == LEGAL_PAGE and url.startswith(LEGAL_SCHEMES + LEGAL_EXTERNAL):
                continue
            if url.startswith(PAGE_EXTERNAL.get(name, ("\0",))):
                continue
            if url == BUY_URL and url.startswith("mailto:"):
                continue
            if url.startswith(("http://", "https://", "//")):
                if not url.startswith(ALLOWED_EXTERNAL):
                    problems.append(f"{where}: external URL not allowed")
                continue
            if url.startswith(("mailto:", "tel:", "data:", "javascript:")):
                problems.append(f"{where}: unexpected scheme")
                continue
            if url in PLACEHOLDER_FRAGMENTS:
                continue
            path, _, frag = url.partition("#")
            target = name if path == "" else path
            if not (ROOT / target).is_file():
                problems.append(f"{where}: target file missing")
                continue
            if frag:
                tp = pages.get(target)
                if tp is None or frag not in tp.ids:
                    problems.append(f"{where}: fragment #{frag} not found in {target}")

    for asset in ("styles.css", "site.js"):
        text = (ROOT / asset).read_text(encoding="utf-8")
        if re.search(r"https?://|@import|url\(", text):
            problems.append(f"{asset}: contains an external reference, url() or @import")

    print(f"Checked {len(pages)} pages, {checked} references.")
    if problems:
        print("\n".join(problems))
        return 1
    print("OK: tags balanced, ids unique, all internal links/assets/fragments resolve, no disallowed external URLs.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
