"""Require explicit origin on each new, non-merge commit in a PR."""
import argparse
import re
import subprocess


def git(*args):
    return subprocess.check_output(['git', *args]).decode('utf-8')


def check(base, head):
    if not all(re.fullmatch(r'[0-9a-f]{40}', oid) for oid in (base, head)):
        raise ValueError('Expected exact base and head SHAs')
    # Keep the keys as well as the separator so even a leading empty
    # occurrence contributes a record to Git's output.
    fmt = ('%H%x00%(trailers:key=AutoLoop-Source-Platform,separator=%x1f)%x00'
           '%(trailers:key=AutoLoop-Source-Device,separator=%x1f)')
    fields = git('log', '--no-merges', '-z', '--format=' + fmt, base + '..' + head).split('\0')
    if fields[-1] or (len(fields) - 1) % 3:
        raise ValueError('Incomplete Git origin records')
    failures = []
    for i in range(0, len(fields) - 1, 3):
        oid, platform, device = fields[i:i + 3]
        platform_value = platform.partition(':')[2].strip()
        device_value = device.partition(':')[2].strip()
        if ('\x1f' in platform or '\x1f' in device
                or platform_value not in {'windows', 'macos', 'cloud'}
                or not re.fullmatch(r'[a-z0-9](?:[a-z0-9-]{0,46}[a-z0-9])?', device_value)):
            failures.append(oid)
    if len(fields) == 1:
        raise ValueError('No attributable source commits')
    if failures:
        raise ValueError('Missing or ambiguous origin trailers: ' + ', '.join(oid[:12] for oid in failures))
    return (len(fields) - 1) // 3


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base',required=True)
    parser.add_argument('--head',required=True)
    args=parser.parse_args()
    try:
        print(f'Commit origin verified: {check(args.base,args.head)}')
    except (ValueError,subprocess.CalledProcessError) as error:
        parser.exit(1,f'{error}\n')


if __name__=='__main__':
    main()
