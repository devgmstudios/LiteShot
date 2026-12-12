"""Turns the harness's website renders into the pictures in server/public/img/shots.

    dotnet run --project tests/LiteShot.Harness -- <folder> --site
    dotnet run --project tests/LiteShot.Harness -- <folder> --ask-shot
    python tools/site-shots.py <folder>

The share shot (shots/share.webp) is a browser screenshot of how-3-result.png opened from a fortefile link; pass it as
share.png in the same folder and it is converted too. Needs Pillow.
"""
import pathlib
import sys

from PIL import Image

# render name -> (site name, widest it is ever shown, at 2x)
SHOTS = {
    "how-1-capture": ("capture", 1400),
    "how-3-markup": ("markup", 1400),
    "share": ("share", 1200),
    "how-names-before": ("names-before", 1000),
    "how-names-after": ("names-after", 1000),
    "how-find": ("find", 1400),
    "how-ask": ("ask-ai", 1100),
    "how-pin": ("pin", 1400),
    "easy-glass": ("look-glass", 1400),
    "easy-names": ("look-names", 1400),
    "easy-bright": ("look-bright", 1400),
}

# Smaller copies for phones, offered through srcset: site name -> width. A name-640.webp sits beside name.webp.
SMALL = {"names-before": 640, "names-after": 640}


def main(src: pathlib.Path) -> None:
    out = pathlib.Path(__file__).resolve().parents[1] / "server" / "public" / "img" / "shots"
    out.mkdir(parents=True, exist_ok=True)
    for render, (name, widest) in SHOTS.items():
        path = src / f"{render}.png"
        if not path.exists():
            print(f"skip   {render}.png (not rendered)")
            continue
        im = Image.open(path).convert("RGB")
        if im.width > widest:
            im = im.resize((widest, round(im.height * widest / im.width)), Image.LANCZOS)
        im.save(out / f"{name}.webp", "WEBP", quality=86, method=6)
        print(f"wrote  shots/{name}.webp  {im.width}x{im.height}")
        if name in SMALL:
            w = SMALL[name]
            small = im.resize((w, round(im.height * w / im.width)), Image.LANCZOS)
            small.save(out / f"{name}-{w}.webp", "WEBP", quality=86, method=6)
            print(f"wrote  shots/{name}-{w}.webp  {small.width}x{small.height}")


if __name__ == "__main__":
    main(pathlib.Path(sys.argv[1]))
