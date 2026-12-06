from __future__ import annotations

import fnmatch
import json
import os
import re
import sqlite3
from collections.abc import Iterator
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path

from .config import Paths


MAX_BYTES = 2_000_000
SKIP_DIRS = {
    "node_modules", "site-packages", "__pycache__", "qa", "before", "browser-profile",
    "cache", "sources", "runs", "venv", "vendor", "security", "credentials", "login",
}
STUDY_WORDS = re.compile(
    "学习|课程|练习|复习|考研|数学|高数|四六级|408|CET.?6|面试|求职|实习|竞赛|传智杯|"
    "CareerProof|FastAPI|Pydantic|招聘|数据清洗|数据挖掘|数据分析|数据开发|数据工程|"
    "大数据|知识库|RFM|K.?Means|Pandas|SQL|SQLite|Kafka|Hive|Sqoop|RAG|LangGraph|"
    "智能体开发|Agent 开发|算法|项目验收|模型部署|训练实验|读取原理|Python 后端|Axure",
    re.IGNORECASE,
)


@dataclass(frozen=True)
class Document:
    source: str
    kind: str
    path: str
    title: str
    body: str
    time: str
    locator: str = ""
    first_line: int = 1


@dataclass
class SourceAudit:
    name: str
    kind: str
    scope: str
    roots: list[str] = field(default_factory=list)
    available: bool = False
    seen: int = 0
    relevant: int = 0
    too_large: int = 0
    errors: int = 0
    excerpts: int = 0
    indexed_files: int = 0
    duplicate_excerpts: int = 0


def time_for(path: Path) -> str:
    return datetime.fromtimestamp(path.stat().st_mtime, timezone.utc).isoformat(timespec="seconds")


def walk(root: Path, patterns: tuple[str, ...]) -> Iterator[Path]:
    if root.is_symlink():
        return
    if root.is_file():
        yield root
        return
    if not root.is_dir():
        return
    for directory, folders, files in os.walk(root, followlinks=False):
        parent = Path(directory)
        folders[:] = sorted(
            name for name in folders
            if not name.startswith(".") and name.lower() not in SKIP_DIRS and not (parent / name).is_symlink()
        )
        for name in sorted(files):
            if any(fnmatch.fnmatchcase(name.lower(), pattern.lower()) for pattern in patterns):
                path = parent / name
                if not path.is_symlink() and path.is_file():
                    yield path


def markdown_titles(body: str, default: str) -> str:
    match = re.search(r"(?m)^#\s+(.{2,140})$", body)
    return match[1].strip() if match else default


def collect_text(
    audit: SourceAudit,
    roots: list[tuple[Path, tuple[str, ...]]],
    *,
    learning_only: bool,
) -> Iterator[Document]:
    used: set[Path] = set()
    for root, patterns in roots:
        audit.roots.append(str(root))
        audit.available |= root.exists()
        for path in walk(root, patterns):
            real = path.resolve()
            if real in used or not real.is_relative_to(root.resolve()):
                continue
            used.add(real)
            audit.seen += 1
            try:
                if path.stat().st_size > MAX_BYTES:
                    audit.too_large += 1
                    continue
                updated = time_for(path)
                raw = path.read_text("utf-8-sig")
            except (OSError, UnicodeError):
                audit.errors += 1
                continue
            if path.suffix.lower() == ".jsonl":
                accepted = False
                for number, line in enumerate(raw.splitlines(), 1):
                    try:
                        record = json.loads(line)
                        values = [record.get(key) for key in ("intent", "actions", "outcome", "learned")]
                    except (ValueError, AttributeError):
                        audit.errors += 1
                        continue
                    fields = []
                    for value in values:
                        if isinstance(value, str):
                            fields.append(value[:1800])
                        elif isinstance(value, list):
                            fields.extend(x[:1000] for x in value[:12] if isinstance(x, str))
                    excerpt = "\n".join(fields)
                    if not STUDY_WORDS.search(excerpt):
                        continue
                    accepted = True
                    title = str(record.get("intent") or "会话学习摘要").splitlines()[0][:100]
                    timestamp = record.get("message_summary_time", "")
                    yield Document(audit.name, audit.kind, str(path), title, excerpt, str(timestamp or updated), f"JSONL 第 {number} 行")
                audit.relevant += int(accepted)
                continue
            if learning_only and not STUDY_WORDS.search(path.stem + "\n" + raw):
                continue
            audit.relevant += 1
            yield Document(audit.name, audit.kind, str(path), markdown_titles(raw, path.stem), raw, updated)


def read_db(audit: SourceAudit, path: Path, statement: str, locator_label: str) -> Iterator[Document]:
    audit.roots.append(str(path))
    if not path.is_file() or path.is_symlink():
        return
    audit.available = True
    try:
        with sqlite3.connect(path.resolve().as_uri() + "?mode=ro", uri=True, timeout=1.0) as conn:
            conn.execute("PRAGMA query_only=ON")
            updated = time_for(path)
            for row_id, title, body in conn.execute(statement):
                audit.seen += 1
                if not isinstance(title, str):
                    title = "学习摘要"
                if not isinstance(body, str) or not body.strip() or not STUDY_WORDS.search(title + "\n" + body):
                    continue
                audit.relevant += 1
                yield Document(audit.name, audit.kind, str(path), title[:140], body[:12_000], updated, f"{locator_label} {row_id}")
    except (sqlite3.Error, OSError):
        audit.errors += 1


def study_sources(paths: Paths) -> Iterator[tuple[SourceAudit, Iterator[Document]]]:
    home = paths.user_home
    kb = paths.knowledge
    categories = [kb / directory for directory in (
        "00-知识库治理", "01-学习管理", "02-考研", "03-计算机技术与AI", "04-项目与职业发展",
        "05-运动科学", "90-独立工具与模板",
    )]
    docs = [(kb / "README.md", ("*.md",)), (paths.master_memory, ("*.md",))]
    docs += [(root, ("*.md", "*.txt")) for root in categories]
    audit = SourceAudit("个人知识库", "knowledge", "知识库正文、学习管理、考研、技术、职业专题与实验笔记")
    yield audit, collect_text(audit, docs, learning_only=False)

    audit = SourceAudit("知识库历史版本", "memory", "归档资料作为历史参考")
    yield audit, collect_text(audit, [(kb / "_archive", ("*.md",))], learning_only=True)

    codex_roots = []
    for folder in ("memories_v2", "memories"):
        base = home / ".codex" / folder
        codex_roots.extend((base / relative, ("*.md",)) for relative in (
            "memory_summary.md", "MEMORY.md", "rollout_summaries", "extensions/ad_hoc/notes",
        ))
    memory_specs = [
        ("Codex", "记忆主档、接续摘要与手动笔记", codex_roots),
        ("WorkBuddy", "用户与工作区记忆笔记", [(root / ".workbuddy" / "memory", ("*.md",)) for root in (home, kb)]),
        ("Trae", "两个本地配置的项目记忆和结构化摘要", [(home / name / "memory", ("*.md", "session_memory_*.jsonl")) for name in (".trae", ".trae-cn")]),
        ("ZCode", "项目记忆目录中的 Markdown", [(home / ".zcode/cli/memories", ("*.md",))]),
        ("Hermes", "本地长期记忆与用户学习偏好", [(home / rel, ("MEMORY.md", "USER.md")) for rel in ("AppData/Local/hermes/memories", ".hermes/memories")]),
        ("Gemini 本地笔记", "本地保存的 Gemini 学习说明与交接", [
            (home / ".gemini/GEMINI.md", ("*.md",)),
            (home / "HANDOFF.md", ("*.md",)),
        ]),
        ("用户导入记忆", "手动放到索引目录下的 Markdown 或文本笔记", [
            (paths.library / "用户导入", ("*.md", "*.txt")),
        ]),
        ("Cursor", "显式记忆目录中的可读文件", [(home / ".cursor/memory", ("*.md",)), (home / ".cursor/memories", ("*.md",))]),
        ("CodeBuddy", "显式记忆目录中的可读文件", [(home / ".codebuddy/memory", ("*.md",)), (home / ".codebuddy/memories", ("*.md",))]),
        ("其他本地助手", "常见本地助手的显式记忆目录", [(home / rel, ("*.md",)) for rel in (
            ".claude/projects", ".opencode/memory", ".openclaw/workspace/memory", "WorkBuddy/Claw/memory",
        )]),
    ]
    for name, scope, roots in memory_specs:
        audit = SourceAudit(name, "memory", scope)
        yield audit, collect_text(audit, roots, learning_only=True)

    audit = SourceAudit("Qoder", "memory", "持久记忆 Markdown 与本地长期记忆表")
    yield audit, qoder_read(audit, home)
    audit = SourceAudit("Antigravity", "memory", "桌面和 CLI 的本地摘要表与顶层交接笔记")
    yield audit, antigravity_read(audit, home)


def qoder_read(audit: SourceAudit, home: Path) -> Iterator[Document]:
    yield from collect_text(audit, [(home / name / "memory", ("*.md",)) for name in (".qoder", ".qoder-cn")], learning_only=True)
    yield from read_db(audit, home / ".qoder-cn/memories/db/memory.db",
        "SELECT id, title, content FROM long_term_memory ORDER BY updated_at DESC", "long_term_memory 行")


def antigravity_read(audit: SourceAudit, home: Path) -> Iterator[Document]:
    for path in (home / ".gemini/antigravity", home / ".gemini/antigravity-cli"):
        yield from read_db(audit, path / "conversation_summaries.db",
            "SELECT conversation_id, title, preview FROM conversation_summaries ORDER BY last_modified_time DESC",
            "conversation_summaries 行")
        notes = [(file, ("*.md",)) for file in sorted((path / "brain").glob("*/*.md"))
                 if file.name.lower() in ("handoff.md", "briefing.md", "progress.md", "implementation_plan.md")]
        yield from collect_text(audit, notes, learning_only=True)


def pdf_read(audit: SourceAudit, files: list[Path]) -> Iterator[Document]:
    from pypdf import PdfReader

    for path in files:
        audit.roots.append(str(path))
        if not path.is_file() or path.is_symlink():
            continue
        audit.available = True
        audit.seen += 1
        try:
            reader = PdfReader(path)
            for i, page in enumerate(reader.pages, 1):
                text = page.extract_text() or ""
                if text.strip():
                    yield Document(audit.name, audit.kind, str(path), path.stem, text, time_for(path), f"第 {i} 页")
            audit.relevant += 1
        except (OSError, ValueError, KeyError, RuntimeError):
            audit.errors += 1


def code_read(audit: SourceAudit, items: list[tuple[Path, tuple[str, ...]]]) -> Iterator[Document]:
    import ast

    for path, symbols in items:
        audit.roots.append(str(path))
        if not path.is_file() or path.is_symlink():
            continue
        audit.available = True
        audit.seen += 1
        try:
            body = path.read_text("utf-8-sig")
            lines = body.splitlines()
            for node in ast.parse(body).body:
                if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)) and node.name in symbols:
                    yield Document(audit.name, audit.kind, str(path), f"{path.stem}.{node.name}",
                                   "\n".join(lines[node.lineno - 1:node.end_lineno]), time_for(path), first_line=node.lineno)
            audit.relevant += 1
        except (OSError, UnicodeError, SyntaxError):
            audit.errors += 1
