"""Restart the Spotify desktop app when an ad or Premium upsell is visible.

This uses the text exposed by Windows UI Automation. It does not modify Spotify
or its network traffic, and detection depends on what the current UI exposes.
"""

from __future__ import annotations

import logging
import re
import subprocess
import sys
import time
from pathlib import Path

from pywinauto import Desktop


POLL_SECONDS = 2.0
RESTART_COOLDOWN_SECONDS = 45.0
STARTUP_GRACE_SECONDS = 20.0

# Match labels that identify an ad or an explicit Premium upgrade prompt.
# Keep "ad" word-bounded to avoid matching words such as "radio".
AD_PATTERNS = (
    re.compile(r"\badvertisement\b", re.I),
    re.compile(r"\bsponsored\b", re.I),
    re.compile(r"\bskip ad\b", re.I),
    re.compile(r"\badvertisement\s*\d*", re.I),
)
UPSELL_PATTERNS = (
    re.compile(r"\btry spotify premium\b", re.I),
    re.compile(r"\bget spotify premium\b", re.I),
    re.compile(r"\bupgrade to premium\b", re.I),
    re.compile(r"\btry premium free\b", re.I),
    re.compile(r"\bgo premium\b", re.I),
)


def spotify_windows():
    """Return visible top-level windows belonging to Spotify."""
    try:
        return [
            window
            for window in Desktop(backend="uia").windows()
            if "spotify" in (window.element_info.process_id and window.window_text() or "").lower()
            or "spotify" in (window.element_info.name or "").lower()
        ]
    except Exception as exc:
        logging.debug("UI Automation window scan failed: %s", exc)
        return []


def visible_text(windows) -> str:
    parts: list[str] = []
    for window in windows:
        try:
            parts.append(window.window_text())
            parts.extend(control.window_text() for control in window.descendants())
        except Exception:
            continue
    return "\n".join(part for part in parts if part)


def ad_reason(text: str) -> str | None:
    for pattern in AD_PATTERNS:
        if pattern.search(text):
            return "ad label"
    for pattern in UPSELL_PATTERNS:
        if pattern.search(text):
            return "Premium offer"
    return None


def spotify_processes():
    # `tasklist` avoids an extra process-management dependency on Windows.
    result = subprocess.run(
        ["tasklist", "/FI", "IMAGENAME eq Spotify.exe", "/FO", "CSV", "/NH"],
        capture_output=True,
        text=True,
        check=False,
    )
    return "Spotify.exe" in result.stdout


def find_spotify_executable() -> Path | None:
    local = Path.home() / "AppData" / "Roaming" / "Spotify" / "Spotify.exe"
    if local.is_file():
        return local
    candidates = (
        Path("C:/Program Files/Spotify/Spotify.exe"),
        Path("C:/Program Files (x86)/Spotify/Spotify.exe"),
    )
    return next((path for path in candidates if path.is_file()), None)


def restart_spotify(executable: Path | None) -> bool:
    subprocess.run(
        ["taskkill", "/IM", "Spotify.exe", "/T", "/F"],
        capture_output=True,
        check=False,
    )
    time.sleep(2)
    if executable is not None:
        subprocess.Popen([str(executable)], close_fds=True)
        return True
    # Store or custom installs may be launched through the registered app alias.
    try:
        subprocess.Popen(["cmd", "/c", "start", "", "spotify:"], close_fds=True)
        return True
    except OSError:
        return False


def main() -> int:
    if sys.platform != "win32":
        print("This utility is for Windows desktop Spotify.", file=sys.stderr)
        return 2

    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(message)s")
    executable = find_spotify_executable()
    last_restart = 0.0
    logging.info("Watching Spotify. Press Ctrl+C to stop.")

    while True:
        windows = spotify_windows()
        if windows:
            reason = ad_reason(visible_text(windows))
            now = time.monotonic()
            if reason and now - last_restart >= RESTART_COOLDOWN_SECONDS:
                logging.info("Detected %s; restarting Spotify.", reason)
                if restart_spotify(executable):
                    last_restart = time.monotonic()
                    time.sleep(STARTUP_GRACE_SECONDS)
                else:
                    logging.error("Could not relaunch Spotify. Open it manually.")
                    last_restart = time.monotonic()
        time.sleep(POLL_SECONDS)


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except KeyboardInterrupt:
        print("\nStopped.")

