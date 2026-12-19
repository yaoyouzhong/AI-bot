"""Replace native display regions in the November master. Frame numbers start at zero."""
import hashlib
import os
import subprocess as sp
from functools import lru_cache
from pathlib import Path

import numpy as np

FF = ['ffmpeg', '-v', 'error', '-nostdin']
MASTER = Path(os.environ['R']) / 'docs/assets/product-intro/AI-bot-overview-20261127.mp4'
HD = 'AI-bot-overview-20261219.mp4'
WEB = 'AI-bot-overview-20261219-720p.mp4'
SIDE = (121, 303, 1180, 664)
SMALL = (1349, 410, 450, 450)
HOME = (360, 297, 1200, 675)
FULL = (360, 310, 1200, 675)
STARTS = (210, 450, 690, 1050, 1260, 1470, 1680, 2280, 2580)
CUTS = (
    (336, 'quota'), (450, 'gemini'), (567, 'progress'),
    (578, 'start'), (591, 'ni'), (615, 'nihao'), (630, 'greeting'),
    (643, 'switch'), (665, 'hel'), (690, 'hello'),
    (810, 'weather'), (930, 'system'), (1050, 'music'),
    (1260, 'market'), (1365, 'clock'), (1470, 'pet'), (1680, 'home'),
    (1800, 'session-codex-mixed'), (1920, 'session-claude-muted-unread'),
    (2202, None), (2280, 'photo'), (2380, 'control'), (2479, 'mute'),
    (2580, 'lock'), (2670, 'empty'), (2760, 'agenda'), (2850, 'popup'),
)


@lru_cache(maxsize=12)
def render(name, box):
    _, _, w, h = box
    if name == 'esp':
        path = 'mirror/zh-CN-mirror-antigravity-fresh.png'
    else:
        prefix = '' if name.startswith('session-') else 'film-'
        path = f'shots/{prefix}{name}.ppm'
    pixels = sp.check_output(FF + ['-i', path, '-vf', f'scale={w}:{h}:flags=lanczos',
                                  '-frames:v', '1', '-pix_fmt', 'rgb24', '-f', 'rawvideo', '-'])
    return np.frombuffer(pixels, np.uint8).reshape(h, w, 3)


@lru_cache(maxsize=4)
def corners(w, h):
    radius = 11
    y, x = np.ogrid[:h, :w]
    dx = np.maximum(radius - np.minimum(x, w-1-x), 0)
    dy = np.maximum(radius - np.minimum(y, h-1-y), 0)
    return np.where(dx*dx + dy*dy > radius*radius)


def replace(frame, box, name, alpha=1, background=None):
    x, y, w, h = box
    dest = frame[y:y+h, x:x+w]
    keep = corners(w, h)
    border = dest[keep]
    src = render(name, box)
    if alpha < 1:
        src = (background * (1-alpha) + src * alpha + 0.5).astype(np.uint8)
    # Retain the licensed moving artwork in the pet comparison.
    top = 566 if name == 'pet' else 0
    dest[top:] = src[top:]
    dest[keep] = border


def edit(frame, n, plates):
    if n < 5:
        replace(frame, SIDE, 'quota')
        return
    if n < 210 or n >= 2850:
        return
    box = SIDE if n < 1470 else HOME if n < 1680 else FULL
    age = n - max(t for t in STARTS if t <= n)
    if age == 18:
        x, y, w, h = box
        plates[box] = frame[y:y+h, x:x+w].copy()
    if age <= 18:
        return
    name = next(name for end, name in CUTS if n < end)
    if name is None:
        return
    if name == 'gemini':
        replace(frame, SMALL, 'esp')
    if name == 'home':
        ms = (age-19)*1000//30
        name = f'home-{ms//1000}-{min(5, (ms%820)//120)}'
    if name == 'music':
        name = f'music-{(n-930)//30}'
    if name == 'clock':
        name = f'clock-{(age-19)//30}'
    alpha = 1 - max(0, 1-(age-18)/24)**3
    replace(frame, box, name, alpha, plates[box])


def main():
    if hashlib.sha256(MASTER.read_bytes()).hexdigest() != '977599d2ad0a2c115a5015467ae7741ce9ded8ecfb7b94d4b6cfd355259fef1c':
        raise ValueError('Unexpected November master')
    raw = ['-pix_fmt', 'rgb24', '-f', 'rawvideo']
    codec = ['-c:a', 'copy', '-c:v', 'libx264', '-threads', '6',
             '-pix_fmt', 'yuv420p', '-movflags', '+faststart']
    decode = FF + ['-i', str(MASTER), '-map', '0:v'] + raw + ['-']
    encode = FF + ['-y'] + raw + ['-s', '1920x1080', '-r', '30', '-i', '-',
        '-i', str(MASTER), '-map', '0:v', '-map', '1:a'] + codec + ['-preset', 'veryfast', '-crf', '16', HD]
    frame = np.empty((1080, 1920, 3), np.uint8)
    plates = {}
    with sp.Popen(decode, stdout=sp.PIPE) as source, sp.Popen(encode, stdin=sp.PIPE) as sink:
        for n in range(3840):
            if source.stdout.readinto(frame) != frame.nbytes:
                raise ValueError(f'Missing frame {n}')
            edit(frame, n, plates)
            sink.stdin.write(frame)
            if n % 600 == 0:
                print(n, flush=True)
        if source.stdout.read(1):
            raise ValueError('Unexpected extra frames')
    if source.returncode or sink.returncode:
        raise RuntimeError('FFmpeg failed')
    sp.run(FF + ['-y', '-i', HD, '-vf', 'scale=1280:720:flags=lanczos'] + codec +
           ['-preset', 'medium', '-crf', '19', WEB], check=True)


if __name__ == '__main__':
    main()
