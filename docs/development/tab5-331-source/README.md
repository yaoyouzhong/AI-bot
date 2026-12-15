# TAB5 0.2.331-ui R8

从 [329-R3 原版源码包](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.54/AI-bot-tab5-0.2.329-ui-source.zip) 直接恢复。请勿叠加 330 或其他增量。使用 Python 3 和 Git，在本目录执行下列命令，输出目录须不存在。

Restore directly from the linked 329-R3 archive with Python 3 and Git. Start in this directory with a fresh destination. Apply no other overlays.

```sh
python3 replay.py /path/to/AI-bot-tab5-0.2.329-ui-source.zip restored
```

脚本核对原包及成员、应用一次增量，并逐个核对 source 下全部 1083 个文件。STATUS 保留原始开发记录，应用身份以清单和镜像为准。使用清单指定的 ESP-IDF 和 NimBLE 提交，在各自仓库应用同名 SDK 补丁，按恢复出的 source/README.md、依赖锁和 sdkconfig 构建。原项目和第三方许可保留。源码回放不证明二进制可复现。

The replay verifies the archive, applies one patch and checks all 1,083 source files. STATUS is historical. See overlay-manifest.json for image and SDK identities. Apply the two SDK patches to their respective pinned repositories. Follow the recovered source/README.md with the dependency lock and sdkconfig. Retain the original licenses. Source recovery does not establish bit-for-bit binary reproducibility.
