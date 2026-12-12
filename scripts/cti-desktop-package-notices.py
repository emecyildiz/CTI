"""Validate a self-contained desktop payload and collect its dependency notices."""

import json
import pathlib
import re
import shutil
import sys


platform = sys.argv[1]
app, project_assets, output = map(pathlib.Path, sys.argv[2:])
native_library = {
    "linux-x64": r"[^/]+\.so(?:\.[0-9.]+)?",
    "osx-arm64": r"[^/]+\.dylib",
}[platform]
allowed = re.compile(
    rf"(?:[^/]+\.(?:dll|pdb)|{native_library}|Cti(?:Core|Desktop)\.(?:deps|runtimeconfig|staticwebassets\.endpoints)\.json)"
)
top_level = {"CtiDesktop", "createdump"}
for item in app.rglob("*"):
    if item.is_symlink() or (not item.is_dir() and not (
        allowed.fullmatch(item.name) or (item.parent == app and item.name in top_level)
    )):
        sys.exit(f"Unexpected published file: {item.relative_to(app)}")

assets = json.loads(project_assets.read_text(encoding="utf-8-sig"))
libraries = json.loads((app / "CtiDesktop.deps.json").read_text(encoding="utf-8-sig"))["libraries"]
packages = sorted(name for name, metadata in libraries.items() if metadata["type"] == "package")
runtime_packs = sorted(
    name.removeprefix("runtimepack.") for name, metadata in libraries.items()
    if metadata["type"] == "runtimepack" and name.startswith("runtimepack.Microsoft.")
)
for package in packages + runtime_packs:
    if not re.fullmatch(r"[a-zA-Z0-9._-]+/[a-zA-Z0-9.+-]+", package):
        sys.exit("Invalid dependency identifier")
    rel = assets["libraries"].get(package, {}).get("path") or package.lower()
    if not re.fullmatch(r"[a-zA-Z0-9._-]+/[a-zA-Z0-9.+-]+", rel):
        sys.exit("Invalid dependency path")
    root = next((pathlib.Path(base) / rel for base in assets["packageFolders"] if (pathlib.Path(base) / rel).is_dir()), None)
    if root is None:
        sys.exit(f"Missing dependency notices directory: {package}")
    for item in root.iterdir():
        if item.is_file() and re.match(r"^(license|licence|copying|notice|third[-_. ]?party[-_. ]?notices)(\.|$)", item.name, re.I):
            shutil.copyfile(item, output / f"{package.replace('/', '-')}-{item.name}")
(output / "Runtime packages.txt").write_text("\n".join(sorted(packages + runtime_packs)) + "\n", encoding="utf-8")
