# TAB5 335-R13

在已核验的 334 独立源码目录中使用 git -c core.autocrlf=false -c core.whitespace=cr-at-eol apply /path/to/335.patch，然后运行 sha256sum -c /path/to/SOURCE-SHA256.txt。保留逐文件原始换行。SDK、NimBLE 提交及各自补丁、构建配置沿用 334。编译选项见 source.json。

sourceCommit 标识逐文件核验的独立固件源码，不是公共仓库提交。源自 334 加 335 R1 至 R13 补丁。合并补丁已通过独立 Git 索引重放并核对树对象。未重新编译或声称可逐字节复现编译。首刷包使用本次 R13 构建的引导、分区表、空白 OTA 初始化及应用。升级包与首刷应用、此前实机 OTA 应用相同。首刷包仅作离线结构和字节核验。
