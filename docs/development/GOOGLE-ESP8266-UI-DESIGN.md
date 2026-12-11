# ESP8266 Antigravity quota UI / 小屏 Antigravity 额度设计

This design is scoped to the device-owned 240×240 quota page, selected explicitly by the existing bridge display policy (`antigravity`) or via an opt-in cycle entry; the default cycle, transport, provider/session alerts and manual-control priorities stay unchanged. There is no new device input, login or session operation. The card depicts only Antigravity's subscription model-group quota, not Gemini API-project usage.

- Black background, existing cyan heading and gray dividers, white/cyan known values, muted gray unknown/disabled and orange stale/error. No vendor image or bundled CJK font. Compact device-owned Chinese stroke glyphs for new localized labels; native ASCII font 2 (16px) and title font 4 (26px), font 1 for reset timestamps. No full-screen sprite.
- Title `Antigravity` (brand), at y=4; subscription remaining and source status at y=35 on the same line; 5-hour and weekly column labels at y=55, centered over the two 112px columns. Up to three known group rows (Gemini, Claude + GPT, Gemini Argon) starting y=76, spaced 46px. Each row: group name, remaining percentage or count, local reset time underneath; `--` for unknown; `Off` / `停用` only when explicitly disabled. Use `%` and `#` (count) rather than inventing a denominator. Omitted groups aren't shown. No valid group: centered unknown data callout. Status text distinguishes unknown/no data, missing CLI, unsupported version/format, unavailable, and retained cache. No login inference. Footer clarifies local reset time, `#` as count and API separate.
- Chinese/English follow existing device-owned `display_language` choice (`zh-CN` / `en`). Brand and model names remain original. No arbitrary provider text, credentials, private session data, model API balances, or conflation of subscription and API quota. No new touch region (existing host display selector is the primary control). Optional old-bridge field absence clears this page to unknown; host retains stale last-good data explicitly on failure.

通过标准：USB/LAN 状态共用有界解析，旧桥接缺字段不显示假额度，0% 与未知、停用不混淆；合成的有效、缓存、无登录/不可用、缺 CLI/版本、未知格式、禁用、未知值均有对应中英文表现；现有 Codex/Claude 和其他页面/轮播逻辑不改变。离屏渲染使用生产设备版式和 TFT_eSPI 字体，真机与真实账户另行验收。

## Cloud offline validation / 云端离线检查

Run after ordinary pinned PlatformIO resolution (no Google account, CLI, device or native desktop process needed for the native fixture):

```sh
python -m platformio run -d esp8266
mkdir -p artifacts/google-esp8266/rendered
LIB=esp8266/.pio/libdeps/nodemcuv2
g++ -std=c++17 -Wall -Wextra -Werror -I esp8266/include \
  -I "$LIB/ArduinoJson/src" -I "$LIB/TFT_eSPI" \
  esp8266/test/native_antigravity_quota.cpp -o artifacts/google-esp8266/native-antigravity-quota
artifacts/google-esp8266/native-antigravity-quota artifacts/google-esp8266/rendered
```

The fixture calls the production ArduinoJson parser and production renderer against synthetic wire data in a native 240×240 RGB565 framebuffer using the pinned TFT_eSPI fonts; it saves all 18 bilingual frames. Actual generated frames were opened and reviewed at device-scale. Review iteration lengthened the subscription label (`Subscription left`), distinguished missing/old CLI explicitly in Chinese, and accented known remaining values in cyan. Verified labels, columns, long numeric notation, zero, disabled, unknown fields, source statuses, reset dates and footer fit without clipping. Actual physical screen/readability under ambient light, USB and LAN timing, and real signed-in account remain pending. This is not an ESP8266 emulator or hardware acceptance. The candidate build is local only and not a flash/install/release artifact.

云端已实际查看 18 个中英文 RGB565 离屏帧，检查标签、两列、长数字、0、停用、未知、缓存、重置时间和页脚均不越界；迭代改进了订阅说明、CLI 缺失/旧版提示和已知额度的颜色层级。保留全部已有页的默认行为，物理可读性、真机串口/LAN 和真实 Google 帐号另行验证。未安装、刷机或发布。
