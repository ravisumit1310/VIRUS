"""Check that repeat packaging is safe and reproducible."""

import hashlib
from pathlib import Path
import tempfile
import tarfile

from package_release import package_release


with tempfile.TemporaryDirectory(prefix="jarvis-package-check-") as temporary:
    folder = Path(temporary)
    gateway = folder / "gateway"
    mcp = folder / "mcp"
    gateway.mkdir()
    mcp.mkdir()
    (gateway / "Jarvis.Middleware.dll").write_bytes(b"gateway")
    (mcp / "Jarvis.Mcp.dll").write_bytes(b"mcp")

    archive = package_release(folder)
    first = hashlib.sha256(archive.read_bytes()).hexdigest()
    (gateway / "Jarvis.Middleware.dll").touch()
    (mcp / "Jarvis.Mcp.dll").touch()
    package_release(folder)
    assert hashlib.sha256(archive.read_bytes()).hexdigest() == first
    assert archive.with_name(archive.name + ".sha256").read_text().strip() == first
    with tarfile.open(archive, "r:gz") as tar:
        assert all(member.mtime == 0 and member.uid == 0 for member in tar)

    (gateway / "escape").symlink_to("/tmp")
    try:
        package_release(folder)
    except ValueError as error:
        assert "Unsupported release entry" in str(error)
    else:
        raise AssertionError("Symlink was packaged")

print("Release packaging is reproducible and rejects symlinks.")
