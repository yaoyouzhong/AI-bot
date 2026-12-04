"""Verify separated original HD bytes and write one unpublished index preview."""
import argparse
import json
from pathlib import Path

import download_catalog as catalog


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--category", choices=("painting", "calligraphy"), required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--original-size", type=int, required=True)
    parser.add_argument("--original-sha256", required=True)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True, help="New preview file; not a public index")
    args = parser.parse_args()
    if args.output.name in ("gallery-hd-downloads.json", "download-catalog.json"):
        parser.error("Use an explicitly named internal preview file")
    if args.output.exists() or args.output.is_symlink():
        parser.error("Use a new preview file")
    data = catalog.prepare_hd_index(catalog.load_hd(), args.category, args.version, args.tag,
                                    args.original_size, args.original_sha256, args.manifest)
    with args.output.open("x", encoding="utf-8", newline="\n") as stream:
        stream.write(json.dumps(data, ensure_ascii=False, indent=2) + "\n")
    print("HD_INDEX_PREVIEW_ONLY", args.output)


if __name__ == "__main__":
    main()
