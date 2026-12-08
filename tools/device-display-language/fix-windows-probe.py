#!/usr/bin/env python3
"""Repair only the task-only Windows probe from the immutable 3b04764 acceptance ZIP.
Usage: fix-windows-probe.py ORIGINAL_Program.cs NEW_Program.cs
Original evidence and product font files are never modified.
"""
import argparse,hashlib
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('original',type=Path);p.add_argument('output',type=Path);a=p.parse_args()
if a.output.exists():raise SystemExit('Output already exists; preserving existing evidence')
s=a.original.read_text(encoding="utf-8");old='Check(glyphs==285&&bytes.Length==17468,"Device font identity/size changed");'
if s.count(old)!=1:raise SystemExit('Expected exact original task-only assertion once')
new='var canonical=System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes).Replace("\\r\\n","\\n",StringComparison.Ordinal));Check(glyphs==285&&canonical.Length==17468&&Convert.ToHexString(SHA256.HashData(canonical)).Equals("92d026ae1bccc9b23208e4df85bc760b0081f3e343809c0fa38fca5a5c78460d",StringComparison.OrdinalIgnoreCase),"Device font canonical identity changed");'
a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(s.replace(old,new),encoding="utf-8",newline="\n")
print('TASK_ONLY_PROBE_FIXED; canonical LF/CRLF identity and 285 glyphs required; original preserved')
