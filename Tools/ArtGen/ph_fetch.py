"""Poly Haven 贴图下载器（CC0）。只下 1k 的 diffuse jpg，带 md5 校验和本地缓存。

用法（系统 Python）：python3 -I ph_fetch.py <缓存目录> id1 id2 ...
也可以被 make_textures.py 导入：fetch(cache_dir, asset_id) -> 本地 jpg 路径
"""
import hashlib
import json
import os
import sys
import urllib.request

API = "https://api.polyhaven.com/files/{}"


def _get(url):
    req = urllib.request.Request(url, headers={"User-Agent": "artgen-texture-fetch/1.0"})
    with urllib.request.urlopen(req, timeout=60) as r:
        return r.read()


def fetch(cache_dir, asset_id):
    d = os.path.join(cache_dir, asset_id)
    os.makedirs(d, exist_ok=True)
    meta_p = os.path.join(d, "files.json")
    if os.path.exists(meta_p):
        meta = json.load(open(meta_p))
    else:
        meta = json.loads(_get(API.format(asset_id)))
        json.dump(meta, open(meta_p, "w"))
    info = meta["Diffuse"]["1k"]["jpg"]
    out = os.path.join(d, os.path.basename(info["url"]))
    if os.path.exists(out) and hashlib.md5(open(out, "rb").read()).hexdigest() == info["md5"]:
        return out
    data = _get(info["url"])
    if hashlib.md5(data).hexdigest() != info["md5"]:
        raise RuntimeError("md5 mismatch for " + asset_id)
    open(out, "wb").write(data)
    return out


if __name__ == "__main__":
    cache = sys.argv[1]
    for a in sys.argv[2:]:
        try:
            print(a, fetch(cache, a))
        except Exception as e:  # noqa
            print("FAIL", a, e)
