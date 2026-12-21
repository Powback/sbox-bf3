"""Make the mount discoverable before the client tries to load the map."""
import json
import os
from pathlib import Path
import re
import subprocess


def mount_page():
    url = os.getenv("BF3_MOUNT_URL")
    if not url:
        try:
            url = subprocess.check_output(
                ["git", "remote", "get-url", "origin"], text=True, stderr=subprocess.DEVNULL,
                cwd=Path(__file__).resolve().parent
            ).strip()
        except (OSError, subprocess.CalledProcessError):
            raise SystemExit("Set BF3_MOUNT_URL to the public GitHub repository URL.")
    match = re.fullmatch(
        r"(?:(?:https?://|ssh://)?(?:git@)?)github\.com[/:]([\w.-]+/[\w.-]+)/?", url
    )
    if not match:
        raise SystemExit("Set BF3_MOUNT_URL to https://github.com/owner/repository.")
    return "github.com/" + match[1].removesuffix(".git")


if __name__ == "__main__":
    title = os.getenv("HOSTNAME_OVERRIDE") or json.loads(
        Path(__file__).with_name("bf3alpha.sbproj").read_text()
    )["Title"]
    print(f"{title} | Mount {mount_page()}")
