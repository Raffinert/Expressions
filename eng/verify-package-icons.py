"""Ensure each NuGet package declares and embeds the repository icon."""
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZipFile
import argparse

ROOT = Path(__file__).resolve().parents[1]
ICON = "raffinert-expressions-icon.png"
EXPECTED_IDS = {
    "Raffinert.Expressions",
    "Raffinert.Expressions.EntityFrameworkCore",
    "Raffinert.Expressions.QuerySyntax",
}


def verify(package_dir: Path) -> None:
    expected_icon = (ROOT / "assets" / ICON).read_bytes()
    seen = set()
    for path in sorted(package_dir.glob("*.nupkg")):
        with ZipFile(path) as package:
            manifests = [
                name for name in package.namelist()
                if name.endswith(".nuspec") and "/" not in name
            ]
            if len(manifests) != 1:
                raise ValueError(f"{path.name}: expected exactly one root .nuspec")
            manifest = ElementTree.fromstring(package.read(manifests[0]))
            package_id = manifest.findtext("{*}metadata/{*}id")
            if package_id not in EXPECTED_IDS or package_id in seen:
                raise ValueError(f"{path.name}: unexpected or duplicate package ID {package_id}")
            if manifest.findtext("{*}metadata/{*}icon") != ICON:
                raise ValueError(f"{path.name}: missing or incorrect icon metadata")
            if ICON not in package.namelist() or package.read(ICON) != expected_icon:
                raise ValueError(f"{path.name}: missing or incorrect embedded PNG")
        seen.add(package_id)
        print(f"Verified {path.name}: {ICON}")
    if seen != EXPECTED_IDS:
        raise ValueError(f"Missing packages: {', '.join(sorted(EXPECTED_IDS - seen))}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package_dir", type=Path)
    args = parser.parse_args()
    try:
        verify(args.package_dir)
    except ValueError as error:
        parser.exit(1, f"{error}\n")
