# TAB5 336-R1 source provenance

Start from the byte-verified 335-R13 standalone TAB5 source documented in
[tab5-335-source](../tab5-335-source/README.md). Apply 336.patch with Git using
core.autocrlf=false and core.whitespace=cr-at-eol, then verify SOURCE-SHA256.txt.
Preserve file line endings. ESP-IDF, NimBLE, the configuration, partition map
and dependency lock are unchanged. Four source files differ from 335-R13.
A byte-identical rebuild from a separate environment is not claimed.

The first-install bundle was validated offline; its embedded application
exactly equals the Wi-Fi OTA image verified on TAB5. First install was not
performed on a device. USB was used for on-device UI verification, not OTA.
