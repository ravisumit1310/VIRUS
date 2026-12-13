"""Small local check for release activation and rollback."""

import hashlib
import io
import os
from pathlib import Path
import stat
import subprocess
import tarfile
import tempfile


SCRIPT = Path(__file__).with_name("jarvis-release.sh")


def archive_for(folder: Path, sha: str) -> Path:
    archive = folder / f"{sha}.tar.gz"
    with tarfile.open(archive, "w:gz") as tar:
        for name in ("gateway/Jarvis.Middleware.dll", "mcp/Jarvis.Mcp.dll"):
            content = f"{sha}:{name}".encode()
            info = tarfile.TarInfo(name)
            info.size = len(content)
            tar.addfile(info, io.BytesIO(content))
    archive.with_name(archive.name + ".sha256").write_text(
        hashlib.sha256(archive.read_bytes()).hexdigest() + "\n"
    )
    return archive


with tempfile.TemporaryDirectory(prefix="jarvis-release-check-") as temporary:
    folder = Path(temporary)
    binary = folder / "bin"
    binary.mkdir()
    (binary / "systemctl").write_text("#!/bin/sh\nexit 0\n")
    (binary / "curl").write_text(
        "#!/bin/sh\n"
        "count=$(cat \"$FAKE_CURL_COUNT\" 2>/dev/null || echo 0)\n"
        "count=$((count + 1))\n"
        "printf '%s\\n' \"$count\" > \"$FAKE_CURL_COUNT\"\n"
        "[ \"$count\" = \"${FAKE_FAIL_CALL:-}\" ] && exit 22\n"
        "case \"$*\" in\n"
        "  */health*) echo '{\"status\":\"ok\",\"modelPool\":{\"available\":1}}' ;;\n"
        "  *) echo '{\"answer\":\"ok\"}' ;;\n"
        "esac\n"
    )
    for command in ("systemctl", "curl"):
        (binary / command).chmod(0o755)

    root = folder / "installed"
    (folder / "deploy-staging.env").write_text(
        f"JARVIS_RELEASE_ROOT={root}\n"
        "JARVIS_SERVICE=jarvis-gateway@staging\n"
        "JARVIS_SMOKE_URL=https://127.0.0.1:5187\n"
        "JARVIS_SMOKE_PROJECT=deployment-smoke\n"
        "JARVIS_SMOKE_CA=/tmp/ca\n"
        "JARVIS_SMOKE_CERT=/tmp/cert\n"
        "JARVIS_SMOKE_KEY=/tmp/key\n"
        "JARVIS_SMOKE_REQUIRE_WORKER=1\n"
    )
    env = os.environ | {
        "PATH": str(binary) + os.pathsep + os.environ["PATH"],
        "JARVIS_DEPLOY_CONFIG_DIR": str(folder),
        "FAKE_CURL_COUNT": str(folder / "curl-count"),
    }

    def release(*args: str, fail_call: str = "") -> subprocess.CompletedProcess[str]:
        return subprocess.run(
            ["bash", str(SCRIPT), *args],
            env=env | {"FAKE_FAIL_CALL": fail_call},
            text=True,
            capture_output=True,
            check=False,
        )

    first, second, third = (character * 40 for character in "abc")
    first_archive = archive_for(folder, first)
    staged = release("stage", "staging", first, str(first_archive))
    assert staged.returncode == 0 and f"STAGED_SHA={first}" in staged.stdout
    assert stat.S_IMODE((root / "releases" / first).stat().st_mode) == 0o755
    assert not (root / "current").exists()
    for sha in (first, second):
        result = release("deploy", "staging", sha, str(first_archive if sha == first else archive_for(folder, sha)), fail_call="1" if sha == first else "")
        assert result.returncode == 0, result.stderr
        assert (root / "current").resolve().name == sha
    assert (root / "previous").resolve().name == first

    third_archive = archive_for(folder, third)
    result = release("deploy", "staging", third, str(third_archive), fail_call="7")
    assert result.returncode == 42, result.stderr
    assert f"ROLLBACK_SHA={second}" in result.stdout
    assert (root / "current").resolve().name == second

    result = release("rollback", "staging")
    assert result.returncode == 0, result.stderr
    assert f"ROLLBACK_SHA={first}" in result.stdout
    assert (root / "current").resolve().name == first

    third_archive.with_name(third_archive.name + ".sha256").write_text("0" * 64 + "\n")
    result = release("deploy", "staging", third, str(third_archive))
    assert result.returncode != 0 and "checksum mismatch" in result.stderr
    assert (root / "current").resolve().name == first

    for sha, name, symlink in (("d" * 40, "../escape", False), ("e" * 40, "gateway/escape", True)):
        archive = folder / f"{sha}.tar.gz"
        with tarfile.open(archive, "w:gz") as tar:
            info = tarfile.TarInfo(name)
            if symlink:
                info.type = tarfile.SYMTYPE
                info.linkname = "/tmp"
            tar.addfile(info, None if symlink else io.BytesIO())
        archive.with_name(archive.name + ".sha256").write_text(
            hashlib.sha256(archive.read_bytes()).hexdigest() + "\n"
        )
        result = release("stage", "staging", sha, str(archive))
        assert result.returncode != 0 and "unsafe release archive" in result.stderr
        assert not (root / "releases" / sha).exists()

print("Release activation, rollback, checksum, and archive safety checks passed.")
