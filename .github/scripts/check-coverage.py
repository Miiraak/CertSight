#!/usr/bin/env python3
"""Merges the Cobertura reports of every test project and enforces a minimum line coverage per assembly.

Usage: check-coverage.py <results-directory> <assembly>=<minimum-percent> [...]
A line counts as covered when any test project covers it. Writes a Markdown summary to $GITHUB_STEP_SUMMARY.
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET


def main() -> int:
    if len(sys.argv) < 3:
        print(__doc__)
        return 2

    reports = glob.glob(os.path.join(sys.argv[1], "**", "*.cobertura.xml"), recursive=True)
    if not reports:
        print(f"::error title=Couverture::Aucun rapport Cobertura dans {sys.argv[1]}.")
        return 1

    # (assembly, file, line) -> covered by at least one test project
    lines: dict[tuple[str, str, int], bool] = {}
    for report in reports:
        for package in ET.parse(report).getroot().iter("package"):
            assembly = package.get("name", "")
            for cls in package.iter("class"):
                filename = cls.get("filename", "")
                for line in cls.iter("line"):
                    key = (assembly, filename, int(line.get("number", "0")))
                    lines[key] = lines.get(key, False) or int(line.get("hits", "0")) > 0

    failed = False
    summary = ["| Assembly | Lignes couvertes | Couverture | Minimum |", "|---|---|---|---|"]
    for requirement in sys.argv[2:]:
        assembly, minimum = requirement.split("=")
        own = [covered for (name, _, _), covered in lines.items() if name == assembly]
        if not own:
            print(f"::error title=Couverture::Assembly {assembly} absente des rapports.")
            failed = True
            continue
        percent = 100.0 * sum(own) / len(own)
        ok = percent >= float(minimum)
        failed |= not ok
        summary.append(f"| {assembly} | {sum(own)} / {len(own)} | {percent:.1f} % {'✅' if ok else '❌'} | {minimum} % |")
        if not ok:
            print(f"::error title=Couverture::{assembly} : {percent:.1f} % de lignes couvertes, minimum {minimum} %.")

    text = "\n".join(["## Couverture de code", "", *summary, ""])
    print(text)
    if summary_path := os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(summary_path, "a", encoding="utf-8") as summary_file:
            summary_file.write(text)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
