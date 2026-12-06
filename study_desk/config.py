from __future__ import annotations

import json
import os
import tempfile
from dataclasses import dataclass
from pathlib import Path


PROJECT = Path(__file__).resolve().parents[1]


@dataclass(frozen=True)
class Paths:
    workspace: Path
    knowledge: Path
    user_home: Path
    data: Path
    credentials: Path

    @classmethod
    def local(cls) -> Paths:
        workspace = Path(os.environ.get("STUDY_WORKSPACE", PROJECT.parent)).resolve()
        return cls(
            workspace=workspace,
            knowledge=Path(os.environ.get("STUDY_KNOWLEDGE", PROJECT / "examples" / "knowledge")).resolve(),
            user_home=Path(os.environ.get("STUDY_MEMORY_HOME", PROJECT / "data" / "memory")).resolve(),
            data=Path(os.environ.get("STUDY_DATA_DIR", PROJECT / "data")).resolve(),
            credentials=PROJECT / ".env.local",
        )

    @property
    def library(self) -> Path:
        return self.data / "学习资料索引"

    @property
    def master_memory(self) -> Path:
        return self.knowledge / "Game Theory.md"

    @property
    def index_db(self) -> Path:
        return self.library / "检索索引.sqlite3"

    @property
    def state_db(self) -> Path:
        return self.data / "练习记录.sqlite3"

    @property
    def guide(self) -> Path:
        return self.knowledge / "01-学习管理" / "代码解读导师交接指南.md"

    @property
    def archive(self) -> Path:
        return self.knowledge / "01-学习管理" / "代码解读能力成长档案.md"


def atomic_write(path: Path, data: bytes) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as file:
        temporary = Path(file.name)
        try:
            file.write(data)
            file.flush()
            os.fsync(file.fileno())
        except BaseException:
            file.close()
            temporary.unlink(missing_ok=True)
            raise
    try:
        os.replace(temporary, path)
    finally:
        temporary.unlink(missing_ok=True)


def write_json(path: Path, value: object) -> None:
    atomic_write(path, (json.dumps(value, ensure_ascii=False, indent=2) + "\n").encode("utf-8"))
