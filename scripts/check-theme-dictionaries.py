#!/usr/bin/env python3
"""Checks that every theme WinUI can report has a theme dictionary, and that each one
can satisfy every themed resource the host asks for.

WinUI resolves a `{ThemeResource X}` against the ThemeDictionaries entry for the theme
that is active when the element loads. A key that entry does not define is not a missing
colour: the load fails with

    XamlParseException: XAML parsing failed. (0x802B000A)

which reaches the operator as a startup crash. That is how a host that only carried Dark
and Light shipped: it started on a dark desktop and died on every launch for anyone
running a contrast theme. Code that asks for a brush by name through `ThemeLookup` fails
the same way. So both halves have to hold: every theme present, and every requested key
in each of them.

`Default` is WinUI's fallback entry, so it carries the light palette as well; keeping it
means an unknown future theme starts with the light colours instead of failing to load.

Internal colour keys (WindowBgColor and friends) are only read by the brushes in the same
dictionary, so HighContrast is free to use the system colours instead of redefining the
palette. This is a structural check: key names, not brush types.
"""
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
HOST = ROOT / "hosts/win32"
THEME = HOST / "Themes/Theme.xaml"

REQUIRED_THEMES = ("Default", "Light", "Dark", "HighContrast")
THEME_KEY = re.compile(r'<ResourceDictionary\s+x:Key="([^"]+)"')
KEY = re.compile(r'x:Key="([^"]+)"')
THEME_RESOURCE = re.compile(r"\{ThemeResource\s+([^}\s]+)\}")
CODE_LOOKUP = re.compile(r'ThemeLookup\.(?:Brush|Resource)\("([^"]+)"\)')


def dictionaries(text: str) -> dict:
    """The keys each theme dictionary defines."""
    start = text.find("<ResourceDictionary.ThemeDictionaries>")
    end = text.find("</ResourceDictionary.ThemeDictionaries>")
    if start < 0 or end < 0:
        return {}
    found = {}
    current = None
    for line in text[start:end].splitlines():
        opened = THEME_KEY.search(line)
        if opened:
            current = opened.group(1)
            found[current] = []
            continue
        if current is None:
            continue
        if "</ResourceDictionary>" in line:
            current = None
            continue
        found[current].extend(KEY.findall(line))
    return found


def requested_keys() -> dict:
    """Every themed key a XAML or C# file asks for, with the files that ask for it."""
    keys = {}
    for path in HOST.rglob("*"):
        if path.suffix not in (".xaml", ".cs") or "obj" in path.parts or "bin" in path.parts:
            continue
        # The theme file defines the keys; comments there explain them and are not
        # requests for them.
        if path == THEME:
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        text = re.sub(r"<!--.*?-->", "", text, flags=re.S)
        for key in THEME_RESOURCE.findall(text) + CODE_LOOKUP.findall(text):
            keys.setdefault(key, set()).add(path.relative_to(ROOT).as_posix())
    return keys


def main() -> int:
    found = dictionaries(THEME.read_text(encoding="utf-8"))
    if not found:
        print(f"{THEME}: no ThemeDictionaries found", file=sys.stderr)
        return 1
    requested = requested_keys()
    failures = 0
    for theme in REQUIRED_THEMES:
        if theme not in found:
            print(f"MISSING theme dictionary '{theme}'", file=sys.stderr)
            failures += 1
    for theme, keys in found.items():
        missing = sorted(key for key in requested if key not in keys)
        print(f"{theme}: {len(keys)} entries, {len(requested) - len(missing)} of {len(requested)} requested keys")
        for key in missing:
            where = ", ".join(sorted(requested[key]))
            print(f"  MISSING {key} (requested by {where})", file=sys.stderr)
            failures += 1
    if failures:
        print(
            f"\n{failures} theme gap(s). A window whose theme dictionary lacks a requested"
            "\nkey fails to load with 'XAML parsing failed.'",
            file=sys.stderr,
        )
        return 1
    print("every theme is present and can satisfy every themed resource")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
