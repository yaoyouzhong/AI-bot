# Bilingual release preparation / 双语版本发布准备

This is an offline preparation plan, not a published release or approval to publish.
本文件仅登记离线候选，不代表发布、公开下载或批准晋级。

| Component | Previous public version | Prepared version |
|---|---|---|
| Windows bridge | 0.6.43 (v1.0.52) | 0.6.44 |
| Apple Silicon Mac bridge | 0.6.42 (v1.0.51) | 0.6.44, packaging deferred |
| TAB5 | 0.2.327-ui (v1.0.51) | 0.2.328-ui |
| ESP8266 | 0.5.8 | 0.5.9 |

The next product version is v1.0.53. Component tags and product tags have not
been created. Existing published download indexes and gallery links remain
unchanged. No full gallery, split full-gallery archive or full-gallery download
entry belongs to this delivery. Existing curated collections are reused.

## Source and package identity

- Accepted integration baseline: `32e6b386a10fe736c1b9622b4def746ecec66af0`.
- The preparation commit changes component versions, matching changelogs and
  release-only tooling. It does not change application UI or device behavior.
- The independent Mac memory change `639eec03` is excluded. Do not package,
  sign or install Mac while its independent monitoring is active. Monitoring
  ends no earlier than 2026-12-09 07:12:43 UTC (15:12:43 Beijing); elapsed time
  does not establish success. Await the actual result and integration decision.
- Windows packaging may proceed independently. The release-specific entry is
  `powershell -NoProfile -File scripts/package_windows_version_candidate.ps1
  -OutputDirectory <new-task-output>`. It refuses Windows code, installer,
  resource, shared display or license changes beyond the accepted baseline's
  project version. It builds in guarded scratch, retains pinned dependency
  verification, compiles the installer, runs its non-installing checks, then
  verifies actual unpacked version, English resource loading and every packaged
  file hash. It does not rerun accepted UI tests, install, launch the tray or
  access a device. The ordinary full-validation packaging entry is unchanged.
- Stamp the Windows output with its real preparation commit using
  `python scripts/release_pipeline.py stamp <output> --source <full-sha>
  --platform windows`. Do not substitute a later commit in this receipt.
- ESP8266 uses `scripts/package_esp8266_local.py` and the pinned PlatformIO
  environment. Retain its isolated source inventory, actual build log, binary
  and checksummed firmware/flash ZIPs.
- TAB5 is generated afresh from the registered 327 archive, the unchanged R4
  language overlay and lossless capacity dependency. Pass
  `--release-version 0.2.328-ui` to the overlay; this changes the source's
  PROJECT_VER as well as the actual binary version. Compare pristine source
  against build inputs using `verify-artifact.py --build-source`. Retain the
  source digest, SDK/toolchain identity, guard logs, first-install ZIP,
  application-only upgrade ZIP, matching notes sidecar and complete source ZIP.
- TAB5's actual final-version image must leave at least 65,536 bytes per OTA
  slot. Stop preparation on a shortfall; never weaken the reserve. Existing R4
  had only 48 bytes above that minimum. No flashing is part of preparation.

## Remaining gates

Reuse baseline native bilingual receipts and previous actual-device evidence;
only new version/package/resource and capacity checks apply now. TAB5's new R4
OTA progress wording lacks a physical capture; do not replay an upgrade solely
to create one. Windows TAB5 device page retains reachable vertical scrolling.

The final Mac memory decision may change bridge source identity. Preserve raw
packages and exact source stamps; compare component inputs before deciding
reuse. The existing shared desktop assembly requires matching source SHAs:
never rewrite stamps or bypass this gate to combine different bridge sources.

No merge to main, Release/draft creation, release tag, upload, published update
index change or formal publication is authorized by this preparation step.
Cloud coordinates the final package manifest; native Windows only builds the
required Windows originals. Mac remains deferred until its explicit gate clears.
