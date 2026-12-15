"""Produce fixed Inno inputs in the private build scratch, never the product stage."""
import base64
import hashlib
import os
from pathlib import Path
import subprocess
import sys

SRC = Path(__file__).resolve().parents[1] / 'windows-app/installer'


def digest(data):
    return hashlib.sha256(data).hexdigest()


def embed(source, assembly):
    # Replace the source-only interop block, not the lock checks or rollback code.
    start = source.index('    # Compile this read-only interop')
    end = source.index('\n}', source.index("\n'@", start))
    body = """    $bytes=[Convert]::FromBase64String('%s')
    $sha=[Security.Cryptography.SHA256]::Create()
    try {
        if ([BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','') -ne '%s') {
            throw 'Installer lock component digest mismatch'
        }
    } finally { $sha.Dispose() }
    if ('InstallerLocks' -as [type]) { throw 'Unexpected preloaded installer type' }
    $assembly=[Reflection.Assembly]::Load($bytes)
    foreach ($name in 'InstallerLocks','InstallerProcess','InstallerProcessInfo') {
        if (($name -as [type]) -ne $assembly.GetType($name,$true)) { throw 'Installer type mismatch' }
    }""" % (base64.b64encode(assembly).decode('ascii'), digest(assembly))
    built = source[:start] + body + source[end:]
    if 'Add-Type' in built:
        raise ValueError('Unexpected runtime compiler')
    return built


def build(target):
    target = Path(target).resolve()
    target.mkdir(exist_ok=False)
    framework = Path(os.environ['SystemRoot']) / 'Microsoft.NET/Framework64/v4.0.30319'
    command = [str(framework / 'csc.exe'), '/nologo', '/noconfig', '/nostdlib+', '/optimize+',
               '/platform:x64', '/reference:' + str(framework / 'mscorlib.dll'),
               '/reference:' + str(framework / 'System.dll')]
    source = (SRC / 'payload_transaction.ps1').read_text(encoding='utf-8-sig')
    interop = source.split("Add-Type -TypeDefinition @'\n", 1)[1].split("\n'@", 1)[0]
    # Resolve Restart Manager solely from System32, never from the current directory.
    interop = interop.replace('[StructLayout(', '[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]\n[StructLayout(', 1)
    (target / 'Locks.cs').write_text(interop, encoding='ascii')
    subprocess.run(command + ['/target:library', '/out:InstallerLocks.dll', 'Locks.cs'],
                   cwd=target, check=True, timeout=90)
    built = embed(source, (target / 'InstallerLocks.dll').read_bytes())
    transaction = target / 'payload_transaction.ps1'
    transaction.write_bytes(built.encode('utf-8-sig'))
    return ['/DChecksDir=' + str(target), '/DDirectoryHash=' + digest((SRC / 'prepare_machine_directory.ps1').read_bytes()),
            '/DTransactionHash=' + digest(transaction.read_bytes())]


if __name__ == '__main__':
    for argument in build(sys.argv[1]):
        print(argument)
