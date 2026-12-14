"""Package the gateway and MCP host with stable archive metadata."""

import gzip
import hashlib
from pathlib import Path
import stat
import sys
import tarfile


def package_release(output_dir: Path) -> Path:
    archive = output_dir / "release.tar.gz"
    paths = []
    for component in ("gateway", "mcp"):
        root = output_dir / component
        if root.is_symlink() or not root.is_dir():
            raise ValueError(f"Missing release component: {root}")
        paths.extend((root, *sorted(root.rglob("*"))))
    for path in paths:
        if path.is_symlink() or not (path.is_dir() or path.is_file()):
            raise ValueError(f"Unsupported release entry: {path}")

    with archive.open("wb") as raw:
        with gzip.GzipFile(fileobj=raw, mode="wb", filename="", mtime=0) as compressed:
            with tarfile.open(fileobj=compressed, mode="w", format=tarfile.PAX_FORMAT) as tar:
                for path in paths:
                    name = path.relative_to(output_dir).as_posix()
                    info = tarfile.TarInfo(name)
                    info.uid = info.gid = info.mtime = 0
                    info.uname = info.gname = ""
                    mode = path.stat().st_mode
                    info.mode = 0o755 if path.is_dir() or mode & stat.S_IXUSR else 0o644
                    if path.is_dir():
                        info.type = tarfile.DIRTYPE
                        tar.addfile(info)
                    else:
                        info.size = path.stat().st_size
                        with path.open("rb") as source:
                            tar.addfile(info, source)

    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    archive.with_name(archive.name + ".sha256").write_text(digest + "\n")
    return archive


if __name__ == "__main__":
    package_release(Path(sys.argv[1]))
