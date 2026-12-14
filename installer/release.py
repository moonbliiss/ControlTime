"""Generate metadata beside the two finished installers before publishing downloads."""
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
output = root / "artifacts"
version = ET.parse(root / "src/Directory.Build.props").findtext(".//Version")
if not version or not all(n.isdigit() for n in version.split(".")):
    raise ValueError("Missing or invalid app version")
hashes = {}
for edition in ("Win7", "x64"):
    name = f"ControlTime-Setup-{edition}.exe"
    hashes[name] = hashlib.sha256((output / name).read_bytes()).hexdigest()
(output / "SHA256SUMS").write_text("".join(f"{h}  {n}\n" for n, h in hashes.items()), encoding="ascii")
(output / "update.json").write_text(json.dumps({"version": version, **hashes}, indent=2) + "\n", encoding="ascii")
