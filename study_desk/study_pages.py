"""Refresh the local, root-scoped PDF page cache."""

import argparse
from collections import Counter
import os
from pathlib import Path
import re
import sqlite3
import stat
import unicodedata
from contextlib import closing


PDF_FOLDERS = {
    "00-知识库治理", "01-学习管理", "02-考研", "03-计算机技术与ai",
    "04-项目与职业发展", "05-运动科学", "90-独立工具与模板",
    "考研数学课程资料", "rag与agent", "pdf",
}
PRIVATE = re.compile(
    r"resume|curriculumvitae|coverletter|candidate|recruit|jobapplication|"
    r"简历|簡歷|履历|履歷|候选人|候选者|应聘者|投递记录|人才库|个人资料|求职信|求职材料"
)
SENSITIVE = re.compile(
    r"凭据|密码|密钥|令牌|身份证|聊天记录|对话历史|credential|"
    r"apikey|password|passwd|privatekey|secrets?|chathistory|chatlog|"
    r"accesstoken|refreshtoken|authtoken|bearertoken|workbenchsettings"
)
CV = re.compile(r"(?:^|[^\w]|_)(?:c[\W_]*vs?\d*|curriculum vitae)(?:$|[^\w]|_)")
ARCHIVE = re.compile(r"^archives?(?:\d|[_. -]|$)")
TEMP = re.compile(
    r"^(?:temps?|tmp|temporary|caches?|backups?)(?:\d|[_. -]|$)|"
    r"(?:[_. -](?:archive|temp|tmp|cache|backup)|临时|备份)$"
)
ROLE = re.compile(
    r"工程师|分析师|设计师|开发岗|实习生|求职|应聘|招聘|投递|"
    r"(?:developer|engineer)\d*$|internship|jobseeker|"
    r"(?:算法|前端|后端|测试|数据分析|产品|运营|运维|java|python|开发)实习"
)
NAMED_ROLE = re.compile(
    r"(?:[_. -](?:前端开发|后端开发|全栈开发|软件开发|数据分析|前端|后端|"
    r"frontend|backend)(?:$|[_. -]|\d)|数据科学家|产品经理|应届生|"
    r"^[\u3400-\u9fff]{2,4}(?:前端开发|后端开发|全栈开发|软件开发)$)"
)
TEACHING = re.compile(
    r"技术岗求职学习文档careerproof版(?:修订版|修订稿|v[0-9]+)?|"
    r"(?:如何|怎么|怎样|教你)(?:写|撰写|优化|修改|制作)(?:技术岗|个人|求职)?简历"
    r"(?:教程|指南|讲义|课程|练习)?|"
    r"^(?:技术岗|求职|个人|校招|计算机|程序员|英文|中文)?简历"
    r"(?:项目描述|项目经历)?(?:写作|撰写|编写|制作|修改|优化|写法|训练|教学|教程|指南|模板)"
    r"(?:教程|指南|手册|文档|讲义|练习|训练|模板|示范|课程|入门|教学|v[0-9]+|[0-9]+)*$|"
    r"^(?:技术岗|求职|校招|程序员|前端|后端|算法|数据分析|开发|测试|java|python|"
    r"工程师|软件工程师|面试|编程|技术|计算机){0,3}"
    r"面试(?:指南|教程|讲义|题库|手册|训练|学习文档|复习资料|八股文)"
    r"(?:v[0-9]+|[0-9]+|版)*$"
)
TEACHING_DIRECTORY = re.compile(
    r"(?:技术岗|校招|个人|程序员|计算机)?(?:求职(?:与?面试)?|简历(?:写作|撰写|优化|与面试)|面试与求职)"
    r"(?:学习文档|学习资料|学习指南|指南|指导|教程|讲义|课程)|"
    r"(?:resume(?:writing)?|jobsearch|jobapplication|interview)guides?"
)
JUNK = re.compile(
    r"^(?:第\s*)?\d+(?:\s*[/／-]\s*\d+)?\s*(?:页|of\s*\d+)?$|"
    r"^(?:(?:page|chapter|section|unit)\s+\d+|扫描全能王|仅供学习交流|仅供学习使用)"
    r"[\s,，。!！]*$|^[\W\d_]+$", re.IGNORECASE
)
SEARCHABLE = re.compile(r"[a-zA-Z\u3400-\u9fff]")
BETWEEN_HAN = re.compile(r"(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])")
MAX_PAGE = 3600
SCHEMA_VERSION = 1
SCHEMA = """
CREATE TABLE documents (
    source_root TEXT NOT NULL,
    relative_path TEXT NOT NULL,
    source_length INTEGER NOT NULL,
    mtime_ms INTEGER NOT NULL,
    PRIMARY KEY (source_root, relative_path)
) WITHOUT ROWID;
CREATE TABLE pages (
    source_root TEXT NOT NULL,
    relative_path TEXT NOT NULL,
    page_number INTEGER NOT NULL CHECK (page_number >= 1),
    page_text TEXT NOT NULL CHECK (length(page_text) BETWEEN 1 AND 3600),
    search_text TEXT NOT NULL,
    PRIMARY KEY (source_root, relative_path, page_number),
    FOREIGN KEY (source_root, relative_path)
        REFERENCES documents (source_root, relative_path) ON DELETE CASCADE
) WITHOUT ROWID;
PRAGMA user_version = 1;
"""


def excluded(name, *, directory, top_level=False, ancestor=False):
    name = unicodedata.normalize("NFKC", name).lower()
    if not ancestor and name.startswith((".", "~", "$")):
        return True
    stem = name if directory else os.path.splitext(name)[0]
    compact = re.sub(r"[\W_]+", "", stem)
    if ((top_level and compact == "机器学习") or CV.search(stem) or SENSITIVE.search(compact)
            or compact in {"auth", "token", "tokens", "key", "keys", "cookies", "appsettings"}):
        return True
    if (ARCHIVE.search(stem.lstrip("_- ")) or compact in {"归档", "存档"}
            or (not ancestor and (compact in {"temp", "tmp", "backup", "cache", "备份", "临时"}
                                  or TEMP.search(stem.lstrip("_- "))))):
        return True
    if TEACHING.fullmatch(compact) and not (directory and compact.endswith("简历模板")):
        return False
    if directory and TEACHING_DIRECTORY.fullmatch(compact):
        return False
    return bool(PRIVATE.search(compact) or ROLE.search(compact) or NAMED_ROLE.search(stem))


def plain_stat(path, *, directory, visible=True):
    attrs = path.lstat()
    flags = getattr(attrs, "st_file_attributes", 0)
    if (stat.S_ISLNK(attrs.st_mode) or flags & (stat.FILE_ATTRIBUTE_REPARSE_POINT | stat.FILE_ATTRIBUTE_TEMPORARY)
            or (visible and (path.name.startswith(".") or flags & stat.FILE_ATTRIBUTE_HIDDEN))
            or not (stat.S_ISDIR(attrs.st_mode) if directory else stat.S_ISREG(attrs.st_mode))):
        raise OSError("Path is hidden, redirected, or has the wrong type.")
    return attrs


def check_root(root):
    if os.name == "nt" and not re.fullmatch(r"[A-Za-z]:", root.drive):
        raise OSError("The source root must be on a local drive.")
    for part in (*reversed(root.parents), root):
        if part.name and excluded(part.name, directory=True, top_level=True, ancestor=part != root):
            raise OSError("The source root is in an excluded directory.")
        plain_stat(part, directory=True, visible=part == root)


def source_stat(root, path, *, directory=False):
    check_root(root)
    parent = root
    parts = path.relative_to(root).parts
    for index, name in enumerate(parts):
        is_directory = directory or index < len(parts) - 1
        if excluded(name, directory=is_directory, top_level=index == 0):
            raise OSError("Excluded source.")
        parent /= name
        attrs = plain_stat(parent, directory=is_directory)
    return attrs


def pdfs(root, directory=None):
    top = directory is None
    directory = root if top else directory
    try:
        if not top:
            source_stat(root, directory, directory=True)
        with os.scandir(directory) as entries:
            for entry in entries:
                path = Path(entry.path)
                try:
                    if entry.is_dir(follow_symlinks=False):
                        if excluded(entry.name, directory=True, top_level=top):
                            continue
                        if top and unicodedata.normalize("NFKC", entry.name).lower() not in PDF_FOLDERS:
                            continue
                        yield from pdfs(root, path)
                    elif path.suffix.lower() == ".pdf" and not excluded(entry.name, directory=False):
                        plain_stat(path, directory=False)
                        yield path
                except OSError:
                    continue
    except OSError:
        if top:
            raise


def page_text(page):
    lines = []
    seen = set()
    remaining = MAX_PAGE
    for raw in page.get_text(sort=True).splitlines():
        line = " ".join(raw.split())
        hits = SEARCHABLE.findall(line)
        # Numeric headings, replacement characters, and repeated OCR fragments add no evidence.
        if (line in seen or JUNK.fullmatch(line) or len(hits) < 2
                or len(hits) < len(line) / 5
                or sum(unicodedata.category(c) in {"Co", "Cc"} or c == "\ufffd" for c in line)
                or (len(hits) >= 8 and len(set(hits)) <= 2)
                or re.fullmatch(r"(?:\S{1,2}\s+){5,}\S{1,2}", line)):
            continue
        seen.add(line)
        lines.append(line[:remaining])
        remaining -= len(line) + 1
        if remaining <= 0:
            break
    text = "\n".join(lines)
    words = SEARCHABLE.findall(text)
    if len(words) < 6 or len(set(words)) < 4:
        return ""
    return text


def search_text(text):
    return BETWEEN_HAN.sub("", unicodedata.normalize("NFKC", text).lower())


def stamp(attrs):
    return attrs.st_size, attrs.st_mtime_ns // 1_000_000


def same_snapshot(before, after):
    return (before.st_size, before.st_mtime_ns, before.st_dev, before.st_ino, before.st_ctime_ns) == (
        after.st_size, after.st_mtime_ns, after.st_dev, after.st_ino, after.st_ctime_ns)


def refresh(root, output):
    import fitz

    check_root(root)
    root_key = os.path.normcase(str(root))
    for part in (*reversed(output.parent.parents), output.parent):
        if not os.path.lexists(part):
            part.mkdir(exist_ok=True)
        plain_stat(part, directory=True, visible=False)
    if os.path.lexists(output):
        plain_stat(output, directory=False, visible=False)

    counts = Counter()
    with closing(sqlite3.connect(output, timeout=30)) as db:
        db.execute("PRAGMA foreign_keys = ON")
        # Serialize writers. Existing readers see the previous committed cache during extraction.
        db.execute("BEGIN IMMEDIATE")
        version = db.execute("PRAGMA user_version").fetchone()[0]
        if version == 0 and not db.execute("SELECT 1 FROM sqlite_master LIMIT 1").fetchone():
            for statement in SCHEMA.strip().split(";"):
                if statement.strip():
                    db.execute(statement)
        elif version != SCHEMA_VERSION:
            raise ValueError("Unsupported study page cache schema.")
        previous = {
            relative: (length, mtime)
            for relative, length, mtime in db.execute(
                "SELECT relative_path, source_length, mtime_ms FROM documents WHERE source_root = ?",
                (root_key,))
        }
        for path in pdfs(root):
            relative = path.relative_to(root).as_posix()
            key = (root_key, relative)
            old = previous.pop(relative, None)
            try:
                before = source_stat(root, path)
                if old == stamp(before):
                    counts["unchanged"] += 1
                    continue
                db.execute("DELETE FROM documents WHERE source_root = ? AND relative_path = ?", key)
                db.execute("INSERT INTO documents VALUES (?, ?, ?, ?)", (*key, *stamp(before)))
                pages = 0
                try:
                    # Read through Python so filesystem failures stay distinct from parser failures.
                    with fitz.open(stream=path.read_bytes(), filetype="pdf") as document:
                        catalog_only = not document.is_pdf or document.needs_pass
                        if not catalog_only:
                            for number, page in enumerate(document, 1):
                                text = page_text(page)
                                if text:
                                    db.execute("INSERT INTO pages VALUES (?, ?, ?, ?, ?)",
                                               (*key, number, text, search_text(text)))
                                    pages += 1
                except (fitz.FileDataError, fitz.EmptyFileError):
                    catalog_only = True
                if not same_snapshot(before, source_stat(root, path)):
                    raise OSError("Source changed during extraction.")
                if catalog_only:
                    db.execute("DELETE FROM pages WHERE source_root = ? AND relative_path = ?", key)
                    counts["unreadable_or_changed"] += 1
                    continue
                counts["indexed"] += 1
                counts["pages"] += pages
            except (OSError, RuntimeError, ValueError):
                db.execute("DELETE FROM documents WHERE source_root = ? AND relative_path = ?", key)
                counts["unreadable_or_changed"] += 1
        for relative in previous:
            db.execute("DELETE FROM documents WHERE source_root = ? AND relative_path = ?",
                       (root_key, relative))
        counts["removed"] = len(previous)
        check_root(root)
        db.commit()
    return counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", required=True, help="Selected learning library directory")
    parser.add_argument("--output", required=True, help="Path to study-pages.sqlite3")
    args = parser.parse_args()
    root, output = (Path(os.path.abspath(value)) for value in (args.root, args.output))
    try:
        counts = refresh(root, output)
    except (OSError, ImportError, ValueError, sqlite3.Error) as error:
        parser.exit(1, f"Study page refresh failed: {error}\n")
    print(" ".join(f"{name}={counts[name]}" for name in
                   ("indexed", "unchanged", "removed", "unreadable_or_changed", "pages")))


if __name__ == "__main__":
    main()
