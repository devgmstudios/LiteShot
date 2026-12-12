"""Renders securescreenshot.com's social share images (1200 x 630) from tools/og/card.html with headless Edge.

    python tools/og-cards.py

Each card is drawn at 2x and scaled down, then written to server/public/img/og/<name>.png; the home card is also
copied to img/share-card.png, the address shared before. Needs Microsoft Edge and Pillow.
"""
import pathlib
import shutil
import subprocess
import sys
import tempfile
import time

from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[1]
EDGE = [r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", r"C:\Program Files\Microsoft\Edge\Application\msedge.exe"]
CARDS = ["home", "compliance", "features", "download", "privacy", "changelog"]


def wait_for(shot: pathlib.Path, name: str) -> None:
    """msedge.exe can return before its headless worker has written the picture: wait until it's there and done."""
    size, deadline = -1, time.time() + 60
    while time.time() < deadline:
        now = shot.stat().st_size if shot.exists() else -1
        if now > 0 and now == size:
            return
        size = now
        time.sleep(0.5)
    sys.exit(f"{name}: Edge didn't write {shot.name}")


def main() -> None:
    edge = next((p for p in EDGE if pathlib.Path(p).exists()), None)
    if edge is None:
        sys.exit("Microsoft Edge not found")
    out = ROOT / "server" / "public" / "img" / "og"
    out.mkdir(parents=True, exist_ok=True)
    page = (ROOT / "tools" / "og" / "card.html").as_uri()
    # A scratch folder beside the template: Edge must be able to write there, which rules out some sandboxed temp folders.
    with tempfile.TemporaryDirectory(dir=ROOT / "tools" / "og", ignore_cleanup_errors=True) as tmp:
        for name in CARDS:
            shot = pathlib.Path(tmp) / f"{name}.png"
            subprocess.run([edge, "--headless", "--disable-gpu", "--hide-scrollbars", "--no-first-run",
                            f"--user-data-dir={pathlib.Path(tmp) / 'profile'}", "--force-device-scale-factor=2",
                            "--window-size=1200,630", "--virtual-time-budget=4000", f"--screenshot={shot}", f"{page}?p={name}"],
                           check=True, timeout=90, capture_output=True)
            wait_for(shot, name)
            im = Image.open(shot).convert("RGB")
            if im.size != (2400, 1260):
                sys.exit(f"{name}: Edge drew {im.size[0]}x{im.size[1]}, expected 2400x1260")
            im = im.resize((1200, 630), Image.LANCZOS)
            im.save(out / f"{name}.png", optimize=True)
            print(f"wrote  img/og/{name}.png  {(out / f'{name}.png').stat().st_size // 1024} KB")
    shutil.copyfile(out / "home.png", ROOT / "server" / "public" / "img" / "share-card.png")
    print("copied img/og/home.png to img/share-card.png")


if __name__ == "__main__":
    main()
