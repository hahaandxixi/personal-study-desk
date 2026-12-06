from __future__ import annotations

import hashlib
import json
import re
import sqlite3
import threading
from collections import defaultdict
from contextlib import contextmanager
from dataclasses import asdict
from datetime import datetime, timezone
from os.path import relpath
from pathlib import Path
from urllib.parse import quote

from .config import Paths, atomic_write, write_json
from .sanitize import HIDDEN, sanitize
from .sources import Document, SourceAudit, STUDY_WORDS, study_sources


INDEX_LOCK = threading.Lock()
HEADING = re.compile(r"^#{1,6}\s+(.+)$")
WORD = re.compile(r"[a-zA-Z0-9]+|[\u3400-\u9fff]+")
NOISE = {"what", "is", "how", "to", "the", "如何", "什么", "我想", "怎么", "一下", "帮我", "有没有", "的", "是", "吗"}
KIND_ORDER = {"knowledge": 0, "project": 1, "memory": 2}


@contextmanager
def database(path: Path):
    conn = sqlite3.connect(path, timeout=10.0)
    conn.row_factory = sqlite3.Row
    try:
        yield conn
    finally:
        conn.close()


def tokens(text: str) -> list[str]:
    output: list[str] = []
    for word in WORD.findall(text.lower()):
        if word.isascii():
            output.append(word)
        elif len(word) == 1:
            output.append(word)
        else:
            output.extend(word[i:i + 2] for i in range(len(word) - 1))
    return output


def query_tokens(text: str) -> list[str]:
    return list(dict.fromkeys(word for word in tokens(text) if word not in NOISE))[:22]


def chunks(doc: Document):
    body = sanitize(doc.body)
    heading = sanitize(doc.title).splitlines()[0] if doc.title.strip() else "资料摘要"
    pending: list[str] = []
    start = doc.first_line
    length = 0
    fence = False

    def pack(end: int):
        text = "\n".join(pending).strip()
        clean = text.replace(HIDDEN, "").strip()
        if len(clean) < 22:
            return None
        if doc.kind == "memory" and not STUDY_WORDS.search(heading + "\n" + text):
            return None
        return {
            "source": doc.source, "kind": doc.kind, "title": sanitize(doc.title)[:150],
            "heading": heading[:150], "text": text,
            "path": doc.path, "line_start": None if doc.locator else start,
            "line_end": None if doc.locator else end, "locator": doc.locator, "time": doc.time,
        }

    for i, line in enumerate(body.splitlines(), doc.first_line):
        found = HEADING.match(line) if not fence else None
        if line.lstrip().startswith(("```", "~~~")):
            fence = not fence
        if found or (pending and (length >= 1150 or (length >= 630 and not line.strip()))):
            chunk = pack(i - 1)
            if chunk:
                yield chunk
            pending = []
            length = 0
        if found:
            heading = found[1]
        if not pending and not line.strip():
            continue
        if not pending:
            start = i
        pending.append(line[:1900])
        length += len(pending[-1])
    if pending:
        chunk = pack(start + len(pending) - 1)
        if chunk:
            yield chunk


def provenance(entry: dict) -> dict:
    return {key: entry[key] for key in ("source", "kind", "path", "line_start", "line_end", "locator", "time")}


def data_schema(conn: sqlite3.Connection) -> None:
    conn.executescript("""
        CREATE TABLE IF NOT EXISTS excerpts (
            id TEXT PRIMARY KEY, source TEXT NOT NULL, kind TEXT NOT NULL,
            title TEXT NOT NULL, heading TEXT NOT NULL, body TEXT NOT NULL,
            path TEXT NOT NULL, line_start INTEGER, line_end INTEGER,
            locator TEXT NOT NULL, modified_at TEXT NOT NULL, aliases TEXT NOT NULL
        );
        CREATE VIRTUAL TABLE IF NOT EXISTS search_fts USING fts5(
            id UNINDEXED, title, body, tokenize='unicode61'
        );
        CREATE TABLE IF NOT EXISTS index_metadata (id INTEGER PRIMARY KEY CHECK(id=1), report TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS excerpt_source ON excerpts(source);
    """)


def rebuild(paths: Paths) -> dict:
    with INDEX_LOCK:
        return _rebuild(paths)


def _rebuild(paths: Paths) -> dict:
    paths.library.mkdir(parents=True, exist_ok=True)
    unique = {}
    audit_reports: list[SourceAudit] = []
    for audit, docs in study_sources(paths):
        indexed_files = set()
        for doc in docs:
            for entry in chunks(doc):
                flattened = re.sub(r"\s+", " ", entry["text"]).strip().lower()
                digest = hashlib.sha256(flattened.encode("utf-8")).hexdigest()[:24]
                indexed_files.add(doc.path)
                if digest in unique:
                    source_data = provenance(entry)
                    if source_data != provenance(unique[digest]) and source_data not in unique[digest]["aliases"]:
                        unique[digest]["aliases"].append(source_data)
                    audit.duplicate_excerpts += 1
                    continue
                unique[digest] = {"id": digest, **entry, "aliases": []}
                audit.excerpts += 1
        audit.indexed_files = len(indexed_files)
        audit_reports.append(audit)

    entries = list(unique.values())
    if not entries:
        raise ValueError("没有找到可索引的学习资料，请检查本地目录。")
    report = {
        "generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "revision": hashlib.sha256("\n".join(unique).encode("ascii")).hexdigest()[:12],
        "excerpt_count": len(entries),
        "source_files": len({p["path"] for e in entries for p in [e, *e["aliases"]]}),
        "memory_sources": sum(a.kind == "memory" and a.indexed_files > 0 and a.name != "知识库历史版本" for a in audit_reports),
        "sources": [asdict(a) for a in audit_reports],
        "scope_note": "收录能读到的学习相关持久记忆和资料。数据库只读取已知的摘要或记忆字段。聊天原始日志、认证文件、缓存和其他人的简历不纳入。",
    }
    with database(paths.index_db) as conn:
        conn.execute("PRAGMA journal_mode=WAL")
        data_schema(conn)
        with conn:
            conn.execute("DELETE FROM search_fts")
            conn.execute("DELETE FROM excerpts")
            conn.executemany("INSERT INTO excerpts VALUES (?,?,?,?,?,?,?,?,?,?,?,?)", (
                (r["id"], r["source"], r["kind"], r["title"], r["heading"], r["text"], r["path"],
                 r["line_start"], r["line_end"], r["locator"], r["time"], json.dumps(r["aliases"], ensure_ascii=False)) for r in entries
            ))
            conn.executemany("INSERT INTO search_fts VALUES (?,?,?)", (
                (r["id"], " ".join(tokens(r["title"] + " " + r["heading"] + " " + Path(r["path"]).stem)),
                 " ".join(tokens(r["text"]))) for r in entries
            ))
            write_exports(paths, report, entries)
            conn.execute("INSERT OR REPLACE INTO index_metadata VALUES (1,?)", (json.dumps(report, ensure_ascii=False),))
    return report


def location(row: dict) -> str:
    if row["locator"]:
        return row["locator"]
    return f"第 {row['line_start']}–{row['line_end']} 行"


def write_exports(paths: Paths, report: dict, rows: list[dict]) -> None:
    grouped = defaultdict(list)
    aliases: dict[str, list[tuple[str, dict]]] = defaultdict(list)
    for row in rows:
        grouped[row["source"]].append(row)
        for alias in row["aliases"]:
            aliases[alias["source"]].append((row["id"], alias))

    names = {
        "个人知识库": "Personal knowledge base", "知识库历史版本": "Knowledge-base archives",
        "学习方案 PDF": "Study plans (PDF)", "课程与项目源码": "Selected project source code",
        "Gemini 本地笔记": "Gemini local notes", "用户导入记忆": "User-imported notes",
        "其他本地助手": "Other local assistants",
    }
    inventory_file = paths.library / "Game Theory.md"
    overview = ["# Study memory source inventory", ""]
    master = paths.master_memory
    if master.is_file():
        if master.anchor.casefold() == paths.library.anchor.casefold():
            master_link = quote(Path(relpath(master, paths.library)).as_posix())
        else:
            master_link = master.as_uri()
        overview.extend((f"Shared master memory: [Game Theory.md]({master_link}).", ""))
    overview.extend((
        f"Last indexed (UTC): {report['generated_at']}", "",
        f"{report['source_files']} files contributed {report['excerpt_count']} unique excerpts. Repeated excerpts retain their additional source locations.", "",
        "| Collection | Files indexed | Unique excerpts | Duplicate locations | Read errors |",
        "|---|---:|---:|---:|---:|",
    ))
    for source in report["sources"]:
        name = source["name"]
        name_en = names.get(name, name)
        label = f"[{name_en}]({name.replace(' ', '%20')}.md)" if source["available"] else f"{name_en} (no readable memory source found)"
        overview.append(f"| {label} | {source['indexed_files']} | {source['excerpts']} | {source['duplicate_excerpts']} | {source['errors']} |")
        page = [f"# {name}", "", source["scope"], "", "扫描位置", ""]
        page.extend(f"- `{root}`" for root in source["roots"])
        if not grouped[name] and not aliases[name]:
            page.extend(("", "本次未收录与学习相关的独立片段。"))
        for row in grouped[name]:
            page.extend(("", f"## {row['heading']}", "", f"- 片段 `{row['id']}`", f"- 原文 `{row['path']}`，{location(row)}", f"- 资料时间（源记录或本机文件时间）{row['time']}", "", row["text"]))
        if aliases[name]:
            page.extend(("", "## 去重后的其他出处", ""))
            page.extend(f"- `{identifier}` · `{row['path']}` · {location(row)}" for identifier, row in aliases[name])
        atomic_write(paths.library / f"{name}.md", ("\n".join(page) + "\n").encode("utf-8"))
    atomic_write(inventory_file, ("\n".join(overview) + "\n").encode("utf-8"))
    memory_link = f"# Study memory index\n\nOpen the [source inventory]({quote(inventory_file.name)}) to browse the indexed collections.\n"
    atomic_write(paths.library / "README.md", memory_link.encode("utf-8"))
    write_json(paths.library / "来源清单.json", report)


def summary(paths: Paths) -> dict:
    if not paths.index_db.is_file():
        return {"source_files": 0, "excerpt_count": 0, "memory_sources": 0, "sources": [], "scope_note": "等待建立索引。"}
    with database(paths.index_db) as conn:
        row = conn.execute("SELECT report FROM index_metadata WHERE id=1").fetchone()
    return json.loads(row["report"]) if row else {"source_files": 0, "excerpt_count": 0, "memory_sources": 0, "sources": []}


def to_reference(row: sqlite3.Row) -> dict:
    entry = dict(row)
    return {
        "id": entry["id"], "source": entry["source"], "kind": entry["kind"], "title": entry["title"],
        "heading": entry["heading"], "text": entry["body"], "path": entry["path"],
        "line_start": entry["line_start"], "line_end": entry["line_end"], "locator": entry["locator"],
        "location": location(entry), "time": entry["modified_at"], "aliases": json.loads(entry["aliases"]),
    }


def reference(paths: Paths, identifier: str) -> dict | None:
    if not paths.index_db.is_file():
        return None
    with database(paths.index_db) as conn:
        row = conn.execute("SELECT * FROM excerpts WHERE id=?", (identifier,)).fetchone()
    return to_reference(row) if row else None


def snippets_for(paths: Paths, source_paths: list[Path], limit: int = 5) -> list[dict]:
    if not paths.index_db.is_file():
        return []
    selected = []
    with database(paths.index_db) as conn:
        for path in source_paths:
            entries = conn.execute("SELECT * FROM excerpts WHERE path=? ORDER BY line_start LIMIT 3", (str(path),)).fetchall()
            selected.extend(to_reference(row) for row in entries)
    return selected[:limit]


def search(paths: Paths, query: str, *, kind: str = "", source: str = "", limit: int = 16) -> list[dict]:
    if not paths.index_db.is_file():
        return []
    terms = query_tokens(query)
    phrase = re.sub(r"\s+", " ", query.strip().lower())
    args: list[str] = []
    clauses = []
    if kind:
        clauses.append("e.kind=?")
        args.append(kind)
    if source:
        clauses.append("(e.source=? OR EXISTS (SELECT 1 FROM json_each(e.aliases) WHERE json_extract(value,'$.source')=?))")
        args.extend((source, source))
    with database(paths.index_db) as conn:
        if terms:
            conditions = " AND ".join(["search_fts MATCH ?", *clauses])
            expression = " OR ".join(f'"{term}"' for term in terms)
            rows = conn.execute(f"""
                SELECT e.*, bm25(search_fts, 0, 4.0, 1.0) AS rank
                FROM search_fts JOIN excerpts e ON e.id=search_fts.id
                WHERE {conditions} ORDER BY rank LIMIT 180
            """, (expression, *args)).fetchall()
        else:
            conditions = " WHERE " + " AND ".join(clauses) if clauses else ""
            rows = conn.execute(f"SELECT e.*, 0 AS rank FROM excerpts e{conditions} ORDER BY modified_at DESC LIMIT 140", args).fetchall()
        if phrase and not rows:
            conditions = " AND ".join(["instr(lower(e.title || e.heading || e.body), ?) > 0", *clauses])
            rows = conn.execute(f"SELECT e.*, 0 AS rank FROM excerpts e WHERE {conditions} LIMIT 120", (phrase, *args)).fetchall()

    def rank(row):
        heading = (row["heading"] + " " + row["title"]).lower()
        body = row["body"].lower()
        exact = (12 if phrase and phrase in heading else 0) + (6 if phrase and phrase in body else 0)
        coverage = sum(term in heading or term in body for term in terms)
        return (-exact - coverage * 2 + row["rank"], KIND_ORDER.get(row["kind"], 3), row["heading"])

    counts: dict[str, int] = defaultdict(int)
    results = []
    for row in sorted(rows, key=rank):
        if counts[row["path"]] >= 3:
            continue
        counts[row["path"]] += 1
        data = to_reference(row)
        data["text"] = data["text"][:330]
        results.append(data)
        if len(results) >= limit:
            break
    return results


if __name__ == "__main__":
    result = rebuild(Paths.local())
    print(f"Indexed {result['source_files']} files and {result['excerpt_count']} unique excerpts.")
    for item in result["sources"]:
        print(f"{item['name']}: files={item['indexed_files']} unique={item['excerpts']} duplicate={item['duplicate_excerpts']} read_errors={item['errors']}")
