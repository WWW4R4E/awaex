#!/usr/bin/env python3
"""Fetch Rex API docs (website Markdown + local `rex api list --json`) into a normalizable spec.

Usage:
  python scripts/fetch-rex-api.py                      # fetch website + connected local server
  python scripts/fetch-rex-api.py --no-cli              # website only
  python scripts/fetch-rex-api.py --docs-md api.md --cli-json methods.json --out docs/agents/rex-api.json
  python scripts/fetch-rex-api.py --diff docs/agents/rex-api.json   # compare with previous snapshot

The output is committed to docs/agents/rex-api.json and embedded into awaex.dll so
RexApiSpec can check method names / required fields without any runtime network access.
"""

import argparse
import html
import json
import re
import subprocess
import sys
import urllib.request
from datetime import datetime, timezone
from pathlib import Path

API_URL = "https://www.superlogical.com/rex/docs/reference/api"
EVENTS_URL = "https://www.superlogical.com/rex/docs/reference/events"
DEFAULT_OUT = Path(__file__).resolve().parents[1] / "docs" / "agents" / "rex-api.json"

METHOD_RE = re.compile(r"^### `([a-z0-9_]+\.[a-z0-9_]+)`\s*$")
TABLE_ROW_RE = re.compile(r"^\|(.+)\|\s*$")
TAG_RE = re.compile(r"<[^>]+>")


def fetch(url: str) -> str:
    req = urllib.request.Request(url, headers={"User-Agent": "awaex-api-sync/1.0"})
    with urllib.request.urlopen(req, timeout=30) as response:
        return response.read().decode("utf-8")


def clean(text: str) -> str:
    return TAG_RE.sub("", text).replace("\\|", "|").strip()


def parse_docs(md: str) -> dict:
    """Parse the official Server API Methods markdown into {method: entry}."""
    methods: dict = {}
    method = None
    in_fields = False
    for raw in md.splitlines():
        line = raw.strip()
        m = METHOD_RE.match(line)
        if m:
            method = m.group(1)
            methods[method] = {
                "required": [],
                "fields": {},
                "channel": "snapshot" if "api-tag channel" in line else "stable",
                "description": "",
                "cli": False,
            }
            in_fields = False
            continue
        if method is None:
            continue
        if line.startswith("## "):
            method = None
            in_fields = False
            continue
        row = TABLE_ROW_RE.match(line)
        if row:
            cols = [c.strip() for c in row.group(1).split("|")]
            if len(cols) >= 2 and cols[0].startswith("`") and cols[0].endswith("`"):
                field = cols[0][1:-1]
                required = cols[1].lower() == "yes"
                methods[method]["fields"][field] = clean(cols[2]) if len(cols) > 2 else ""
                if required:
                    methods[method]["required"].append(field)
                in_fields = True
            elif in_fields and set(cols[0]) <= set("-: "):
                in_fields = False
            continue
        if not methods[method]["description"] and line and not line.startswith("#") and not line.startswith("<"):
            methods[method]["description"] = clean(line)
    return methods


def parse_html_docs(page: str) -> dict:
    """Parse the official HTML page (same content as the Markdown reference)."""
    methods: dict = {}
    head_re = re.compile(
        r'<h3[^>]*><code>([a-z0-9_]+)\.<span class="fn">([a-z0-9_]+)</span></code>', re.S)
    row_re = re.compile(
        r"<tr><td><code>([a-z0-9_]+)</code></td><td>(Yes)?</td><td>(.*?)</td></tr>", re.S)
    for block in page.split('<details class="api"')[1:]:
        head = head_re.search(block)
        if not head:
            continue
        name = f"{head.group(1)}.{head.group(2)}"
        body = block.split('<div class="api-body">', 1)[1] if '<div class="api-body">' in block else block
        description = ""
        first_p = re.search(r"<p>(.*?)</p>", body, re.S)
        if first_p:
            description = clean(html.unescape(first_p.group(1)))
        entry = {
            "required": [],
            "fields": {},
            "channel": "snapshot" if "api-tag channel" in block else "stable",
            "description": description,
            "cli": False,
        }
        # 只取输入字段表，避免结果表/示例表把字段名混进来。
        first_table = body.split("</table>", 1)[0]
        for row in row_re.finditer(first_table):
            field = row.group(1)
            entry["fields"][field] = clean(html.unescape(row.group(3)))
            if row.group(2) and field not in entry["required"]:
                entry["required"].append(field)
        methods[name] = entry
    return methods


def parse_docs_text(text: str) -> dict:
    return parse_html_docs(text) if "<html" in text[:2000].lower() else parse_docs(text)


def parse_events(md: str) -> list:
    """Parse event names from the official Events reference tables (HTML or Markdown)."""
    names = []
    if "<html" in md[:2000].lower():
        for field in re.findall(r"<td><code>([a-z][a-z0-9_]+)</code></td>", md):
            if "_" in field and field not in names:
                names.append(field)
        return names
    for line in md.splitlines():
        row = TABLE_ROW_RE.match(line.strip())
        if not row:
            continue
        first = row.group(1).split("|")[0].strip().strip("`")
        if re.fullmatch(r"[a-z][a-z0-9_]+", first) and "_" in first:
            if first not in names:
                names.append(first)
    return names


def extract_list(raw: object) -> list:
    if isinstance(raw, list):
        return raw
    if isinstance(raw, dict):
        for key in ("methods", "api", "data", "result"):
            if isinstance(raw.get(key), list):
                return raw[key]
    return []


def run_cli(rex_exe: str, endpoint: str | None, timeout: int) -> dict:
    cmd = [rex_exe]
    if endpoint:
        cmd += ["-S", endpoint]
    cmd += ["api", "list", "--json"]
    proc = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout, check=True)
    return json.loads(proc.stdout)


def merge_cli(methods: dict, raw: object) -> dict:
    """Overlay the connected server's JSON Schema onto doc-parsed entries."""
    for item in extract_list(raw):
        if not isinstance(item, dict):
            continue
        name = item.get("name")
        if not isinstance(name, str) or "." not in name:
            continue
        entry = methods.setdefault(name, {
            "required": [], "fields": {}, "channel": "stable", "description": "", "cli": True,
        })
        entry["cli"] = True
        if isinstance(item.get("description"), str) and not entry["description"]:
            entry["description"] = item["description"].strip()
        schema = item.get("input_schema")
        if isinstance(schema, dict):
            if isinstance(schema.get("required"), list):
                entry["required"] = [str(f) for f in schema["required"]]
            props = schema.get("properties")
            if isinstance(props, dict):
                for field, info in props.items():
                    desc = ""
                    if isinstance(info, dict) and isinstance(info.get("description"), str):
                        desc = info["description"].strip()
                    entry["fields"].setdefault(str(field), desc)
    return methods


def diff_specs(old: dict, new: dict) -> str:
    om, nm = old.get("methods", {}), new.get("methods", {})
    added = sorted(set(nm) - set(om))
    removed = sorted(set(om) - set(nm))
    changed = []
    for name in sorted(set(om) & set(nm)):
        a, b = om[name], nm[name]
        if set(a.get("required", [])) != set(b.get("required", [])):
            changed.append(f"{name}: required {a.get('required', [])} -> {b.get('required', [])}")
        if set(a.get("fields", {})) != set(b.get("fields", {})):
            changed.append(f"{name}: fields changed")
        if a.get("channel") != b.get("channel"):
            changed.append(f"{name}: channel {a.get('channel')} -> {b.get('channel')}")
    lines = [f"diff: {len(added)} added, {len(removed)} removed, {len(changed)} changed"]
    lines += [f"  + {n}" for n in added]
    lines += [f"  - {n}" for n in removed]
    lines += [f"  ~ {c}" for c in changed]
    return "\n".join(lines)


def main() -> int:
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--docs-url", default=API_URL)
    p.add_argument("--events-url", default=EVENTS_URL)
    p.add_argument("--docs-md", help="Local copy of the Server API Methods markdown")
    p.add_argument("--events-md", help="Local copy of the Events markdown")
    p.add_argument("--cli-json", help="Local JSON captured from `rex api list --json`")
    p.add_argument("--rex-exe", default="rex")
    p.add_argument("--endpoint", help="Server endpoint passed to rex -S")
    p.add_argument("--no-cli", action="store_true", help="Skip `rex api list --json`")
    p.add_argument("--out", type=Path, default=DEFAULT_OUT)
    p.add_argument("--diff", type=Path, help="Compare generated spec with this file")
    args = p.parse_args()

    docs_md = Path(args.docs_md).read_text(encoding="utf-8") if args.docs_md else fetch(args.docs_url)
    events_md = Path(args.events_md).read_text(encoding="utf-8") if args.events_md else fetch(args.events_url)
    methods = parse_docs_text(docs_md)
    cli = json.loads(Path(args.cli_json).read_text(encoding="utf-8")) if args.cli_json else (
        None if args.no_cli else run_cli(args.rex_exe, args.endpoint, 20)
    )
    if cli is not None:
        methods = merge_cli(methods, cli)

    spec = {
        "schema": 1,
        "generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "sources": {
            "docs": args.docs_md or args.docs_url,
            "cli": args.cli_json or ("rex api list --json" if cli is not None else None),
        },
        "events": parse_events(events_md) if events_md else [],
        "methods": {k: methods[k] for k in sorted(methods)},
    }

    if args.diff and args.diff.exists():
        old = json.loads(args.diff.read_text(encoding="utf-8"))
        print(diff_specs(old, spec))

    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(spec, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"wrote {args.out} ({len(methods)} methods, {len(spec['events'])} events)")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as ex:
        print(f"fetch-rex-api: {ex}", file=sys.stderr)
        sys.exit(1)
