"""Stage the SDK's pinned HTDemucs four-stem weights for the unsigned iOS package."""
import argparse
import hashlib
from pathlib import Path
import shutil
import tempfile
from urllib.request import urlopen
from zipfile import ZipFile

REVISION = "939723568b2dca203e61cc7294317ba38549964f"
NAME = "htdemucs.safetensors"
URL = f"https://huggingface.co/set-soft/audio_separation/resolve/{REVISION}/Demucs/{NAME}"
SIZE = 84030696
SHA256 = "8193504cdfb3943adaf039b8acb524a46e87ebf232c383ac7a32c80a6578423e"


def verify(stream):
    digest = hashlib.sha256()
    total = 0
    while chunk := stream.read(1024 * 1024):
        total += len(chunk)
        if total > SIZE:
            raise ValueError("Oversized Sing model")
        digest.update(chunk)
    if total != SIZE or digest.hexdigest() != SHA256:
        raise ValueError("Sing model size or SHA-256 mismatch")


def stage(cache, app):
    cache.mkdir(parents=True, exist_ok=True)
    path = cache / NAME
    if not path.exists():
        with tempfile.TemporaryDirectory(dir=cache) as tmp:
            staging = Path(tmp) / NAME
            with urlopen(URL, timeout=120) as response, staging.open("wb") as output:
                shutil.copyfileobj(response, output)
            with staging.open("rb") as data:
                verify(data)
            staging.replace(path)
    with path.open("rb") as data:
        verify(data)
    if not (app / "Sing-NOTICE.txt").is_file():
        raise ValueError("Missing model license in app bundle")
    shutil.copyfile(path, app / NAME)


def check_ipa(path):
    with ZipFile(path) as archive:
        with archive.open("Payload/MeloX.app/" + NAME) as data:
            verify(data)
        if not archive.read("Payload/MeloX.app/Sing-NOTICE.txt"):
            raise ValueError("Empty Sing license")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--app", type=Path)
    parser.add_argument("--cache", type=Path)
    parser.add_argument("--ipa", type=Path, nargs="+")
    args = parser.parse_args()
    if args.ipa:
        for path in args.ipa:
            check_ipa(path)
    elif args.app and args.cache:
        stage(args.cache, args.app)
    else:
        parser.error("Specify --app and --cache or --ipa")
