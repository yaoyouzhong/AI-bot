#!/usr/bin/env python3
"""Capacity experiment only: retain exact font bytes; write a separate zlib stream.
Requires zopfli==0.2.3. Never overwrites the baseline source or a delivery package.
"""
from pathlib import Path
import hashlib
import sys
import zlib
import zopfli.zlib
source,output=map(lambda s:Path(s).resolve(),sys.argv[1:])
assert source!=output and not output.exists(),'Use a fresh, separate output file'
original=source.read_bytes()
assert hashlib.sha256(original).hexdigest()=='e070fedc74a394c51337dbf37be5cce1a861da47ccaf9a201019056ec6da88ea'
raw=zlib.decompress(original)
assert hashlib.sha256(raw).hexdigest()=='e8490e7da8dad53702d70b26dd693bd44766648c9c119aad0cad90778008a3a4'
encoded=zopfli.zlib.compress(raw,numiterations=15)
assert zlib.decompress(encoded)==raw
assert hashlib.sha256(encoded).hexdigest()=='c8a7bd110b22b075944db2767cdff70afc57262d1a76cec4bec6bda3b481193b'
output.write_bytes(encoded)
print(f'TAB5_FONT_LOSSLESS bytes={len(encoded)} savings={len(original)-len(encoded)}; capacity proposal only')
