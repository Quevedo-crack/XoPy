#!/usr/bin/env python3
"""Check source version declarations before Windows binaries are published."""

from __future__ import annotations

import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / "XoPy" / "XoPy.csproj"
INSTALLER = ROOT / "installer" / "XoPy.iss"
README = ROOT / "README.md"


def fail(message: str) -> None:
    print(f"::error title=Build metadata::{message}")
    raise SystemExit(1)


def main() -> None:
    try:
        project = ET.parse(PROJECT).getroot()
    except (ET.ParseError, OSError) as exc:
        fail(f"Cannot read {PROJECT.relative_to(ROOT)}: {exc}")

    properties = project.find("PropertyGroup")
    if properties is None:
        fail("XoPy.csproj has no PropertyGroup")

    version = (properties.findtext("Version") or "").strip()
    if not version:
        fail("XoPy.csproj does not declare Version")
    file_version = f"{version}.0"

    for property_name in ("AssemblyVersion", "FileVersion"):
        declared = (properties.findtext(property_name) or "").strip()
        if declared != file_version:
            fail(f"{property_name} in XoPy.csproj is {declared!r}; expected {file_version}")

    try:
        installer = INSTALLER.read_text(encoding="utf-8")
        readme_lines = README.read_text(encoding="utf-8-sig").splitlines()
    except OSError as exc:
        fail(f"Cannot read release metadata: {exc}")

    installer_entries = (
        f"AppVersion={version}",
        f"AppVerName=XoPy {version}",
        f"UninstallDisplayName=XoPy {version}",
        f"VersionInfoVersion={file_version}",
        f"VersionInfoProductVersion={file_version}",
    )
    for entry in installer_entries:
        if entry not in installer:
            fail(f"Missing from installer/XoPy.iss: {entry}")

    notes_heading = f"## Novedades de la versión {version}"
    if notes_heading not in readme_lines:
        fail(f"README.md does not contain the release-notes heading {notes_heading!r}")

    print(
        "::notice title=Build source metadata::"
        f"project={version}; installer={version}; README={version}; file_version={file_version}"
    )
    print(f"Source metadata OK: XoPy {version} ({file_version})")


if __name__ == "__main__":
    main()
