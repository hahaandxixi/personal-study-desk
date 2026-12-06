from __future__ import annotations

import re


HIDDEN = "[已隐去]"
SECRET_LINE = re.compile(
    r"(?i)(?:密码|口令|验证码|访问令牌|私钥|authorization|set-cookie|cookies?\s*:|"
    r"bearer\s+[\w.-]{8,}|(?:\b|_)(?:password|passwd|access_token|refresh_token|session_token|"
    r"api[_ -]?key|client_secret|secret_key|private_key)\b)"
)
SECRET_FOLLOWS = re.compile(
    r"(?i)(?:密码|口令|私钥|api[_ -]?key|password|passwd|client_secret)"
    r"\s*(?:如下|是|[:：=])?\s*[:：=]?\s*`?\s*$"
)
SENSITIVE = (
    (re.compile(r"(?i)\b(?:sk-(?:proj-)?[A-Za-z0-9_-]{12,}|AIza[\w-]{28,}|gh[pousr]_[A-Za-z0-9]{20,}|AKIA[A-Z0-9]{16})\b"), HIDDEN),
    (re.compile(r"\b[A-Za-z0-9_.+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b"), HIDDEN),
    (re.compile(r"(?<!\d)(?:\+?86[- ]?)?1[3-9]\d{9}(?!\d)"), HIDDEN),
    (re.compile(r"(?<!\d)\d{17}[0-9Xx](?!\d)"), HIDDEN),
    (re.compile(r"(?i)\b[\w+.-]+://[^\s/@]+:[^\s/@]+@[^\s]+"), HIDDEN),
    (re.compile(r"(?i)(?:https?://[^\s#?]+)\?[^\s<>\])]+"), HIDDEN),
    (re.compile(r"(?i)\b(?:eyJ[A-Za-z0-9_-]+\.){2}[A-Za-z0-9_-]+\b"), HIDDEN),
    (re.compile(r"(?i)\b[A-Z]:[\\/]Users[\\/][^\\/\s]+"), "[本机用户目录]"),
)


def sanitize(text: str) -> str:
    """Preserve line numbers while removing credentials and common identifiers."""
    lines = []
    private_block = False
    next_value = False
    secret_fence = False
    for line in text.splitlines():
        if re.search(r"-----BEGIN [A-Z ]*PRIVATE KEY-----", line):
            private_block = True
        if private_block:
            lines.append(HIDDEN)
            if re.search(r"-----END [A-Z ]*PRIVATE KEY-----", line):
                private_block = False
            continue
        line = line.replace("\x00", "").replace("\x1b", "")
        if secret_fence or (next_value and line.strip()):
            lines.append(HIDDEN)
            if line.lstrip().startswith(("```", "~~~")):
                secret_fence = not secret_fence
            next_value = False
            continue
        if SECRET_LINE.search(line):
            lines.append(HIDDEN)
            next_value = bool(SECRET_FOLLOWS.search(line))
            continue
        for pattern, replacement in SENSITIVE:
            line = pattern.sub(replacement, line)
        lines.append(line)
    return "\n".join(lines)


def outbound(text: str) -> str:
    """Drop absolute local paths as well as sensitive lines for provider requests."""
    text = sanitize(text)
    return re.sub(r"(?i)(?:[A-Z]:[\\/]|/home/|/mnt/[a-z]/)[^\n\r`\"'<>，。；|]+", "[本地路径]", text)
