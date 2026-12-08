# Windows task probe newline correction

源证据为 Library `libfile_fde3_f-c9a9cc4e82148191a7e3d357e980dfc3_e7441d288f20819193e3827b6d2324cb`，绑定已验收产品源码 3b04764。原失败和原证据不改写。

失败位于证据包 `layout-probe/Program.cs`，是任务专用探针，而非产品代码。原断言同时要求 285 字形和原始 `bytes.Length == 17468`；Windows autocrlf 后末尾换行增加 1B。新工具仅在新输出文件中替换这一断言：规范化 CRLF→LF 后仍要求 17,468B、固定 SHA-256 `92d026ae1bccc9b23208e4df85bc760b0081f3e343809c0fa38fca5a5c78460d` 和 285 字形。其他字节差异继续失败；字体和两端资源文件不改动。

```text
python tools/device-display-language/fix-windows-probe.py original/Program.cs fixed/Program.cs
```

便携验证现同时测试 LF、合成 Windows CRLF、字形中间字节篡改和追加字节；继续逐像素比对实际 285 字形。此修改不扩大或重写原生验收结果；修正后的 Windows 专用 UI 探针仍应由 Windows 原环境运行一次。
