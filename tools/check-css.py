#!/usr/bin/env python3
"""Fail when a panel stylesheet has unbalanced braces: one unclosed rule makes the WebView drop every rule after it,
and the whole panel shows as unstyled text (it happened once, from a rule cut in half)."""
import pathlib, re, sys

bad = 0
for css in sorted(pathlib.Path("android/app/src/main/assets/www").glob("*.css")):
    text = re.sub(r"/\*.*?\*/", "", css.read_text(encoding="utf-8"), flags=re.S)
    depth = 0
    for n, line in enumerate(text.splitlines(), 1):
        for c in line:
            depth += c == "{"
            depth -= c == "}"
            if depth < 0:
                print(f"{css}:{n}: '}}' without an open rule"); bad += 1; depth = 0
    if depth:
        print(f"{css}: {depth} rule(s) never closed"); bad += 1
if bad:
    sys.exit(1)
print("PASS: panel CSS braces balanced")
