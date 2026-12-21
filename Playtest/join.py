"""Connect the local client when this dedicated server is ready."""
import os
from pathlib import Path
import re
import subprocess
import sys
import time


def wait_for_host(log, started, timeout=300):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if log.is_file() and log.stat().st_mtime_ns >= started:
            text = log.read_text(errors="replace")
            match = re.search(r"Server started! \(SteamID: (\d+)\)", text)
            if "game.load fail" in text or "Failed to load startup scene" in text:
                raise SystemExit("Server failed to load. Check the dedicated server log.")
            if match and "game.load success" in text:
                return match[1]
        time.sleep(1)
    raise SystemExit("Server startup timed out. Check the dedicated server log.")


def launch(server):
    print(f"Joining via connect {server}", flush=True)
    steam = Path(os.getenv("STEAM_ROOT", Path.home()/".local/share/Steam"))
    sbox = Path(os.getenv("SBOX_ROOT", steam/"steamapps/common/sbox"))
    prefix = os.getenv("BF3_CLIENT_COMPAT")
    if not prefix:
        os.execvp("steam", ["steam", "-applaunch", "590830", "+connect", server])
    proton = Path(os.environ["BF3_WINE"]).resolve().parents[2]/"proton"
    env = os.environ.copy()
    for key in ["WINEPREFIX", "BF3_GAME_DIR"]:
        env.pop(key, None)
    env.update(STEAM_COMPAT_CLIENT_INSTALL_PATH=str(steam), STEAM_COMPAT_DATA_PATH=prefix,
               SteamAppId="590830", SteamGameId="590830")
    subprocess.run([proton, "run", "./sbox.exe", "+connect", server], cwd=sbox, env=env, check=True)


if __name__ == "__main__":
    launch(wait_for_host(Path(sys.argv[1]), int(sys.argv[2])))
