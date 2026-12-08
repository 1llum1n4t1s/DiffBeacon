"""CC0。固定入力と、E2Eで製品が出力したentry・再梱包・全件展開を独立に検証する。

regenerate.py は他のfixtureがSHAを固定しているため変更せず、検証だけをここへ置く。
"""
import argparse
import gzip
import io
import json
import pathlib
import tarfile

import regenerate
from regenerate import ROOT, manifest_entries, sha


def repacked_entries(path):
    # 再梱包の出力を標準libraryだけで全件読み戻す。形式は出力名から決める。
    data = path.read_bytes()
    name = path.name
    if name.endswith(".zip"):
        return manifest_entries(data)
    if name.endswith((".tar", ".tar.gz", ".tar.bz2")):
        result = []
        with tarfile.open(fileobj=io.BytesIO(data), mode="r:*") as archive:
            for item in archive:
                assert item.isfile() or item.isdir(), item.name
                content = b"" if item.isdir() else archive.extractfile(item).read()
                result.append({"path": item.name.rstrip("/"), "directory": item.isdir(), "size": len(content),
                               "sha256": "" if item.isdir() else sha(content)})
        return sorted(result, key=lambda row: row["path"])
    assert name.endswith(".gz") and data[:3] == b"\x1f\x8b\x08" and data[3] == 8, name
    stored = data[10:data.index(b"\0", 10)].decode("utf-8")
    content = gzip.decompress(data)
    return [{"path": stored, "directory": False, "size": len(content), "sha256": sha(content)}]


def extracted_entries(root):
    result = []
    for item in root.rglob("*"):
        assert not item.is_symlink() and (item.is_file() or item.is_dir()), item
        content = b"" if item.is_dir() else item.read_bytes()
        result.append({"path": item.relative_to(root).as_posix(), "directory": item.is_dir(), "size": len(content),
                       "sha256": "" if item.is_dir() else sha(content)})
    return sorted(result, key=lambda row: row["path"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--proof", required=True)
    parser.add_argument("--products", required=True)
    options = parser.parse_args()
    proof = regenerate.verify()
    record = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    products = json.loads(pathlib.Path(options.products).read_text(encoding="utf-8-sig"))
    counts = {"entry": 0, "repack": 0, "extract": 0}
    for product in products:
        case = next(row for row in record["cases"] if row["name"] == product["caseName"])
        kind = product.get("kind", "entry")
        path = pathlib.Path(product["path"])
        if kind == "entry":
            entry = next(row for row in case["entries"] if row["path"] == product["entry"] and not row["directory"])
            content = path.read_bytes()
            assert len(content) == entry["size"] and sha(content) == entry["sha256"]
        else:
            assert kind in ("repack", "extract"), kind
            actual = repacked_entries(path) if kind == "repack" else extracted_entries(path)
            assert actual == case["entries"], (kind, case["name"], path.name)
        counts[kind] += 1
    proof["allExportProductsVerified"] = True
    proof["exportProducts"] = counts["entry"]
    proof["repackProducts"] = counts["repack"]
    proof["extractProducts"] = counts["extract"]
    pathlib.Path(options.proof).write_text(json.dumps(proof, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(proof))
