# ESP8266 Gemini quota UI / 小屏 Gemini 额度设计

## Approved layout / 用户已审布局

The original three-model-group table was the 0.5.10 small-screen layout. The user approved the follow-up **B / Starlight** layout on 2026-12-11, including removal of the healthy "Updated / 有效" label. The page remains the existing opt-in `antigravity` display mode and cycle entry; its user-facing name is Gemini on ESP and the two desktop selectors/mirrors. Neither the wire identifier nor order, default, transport, selection, alerts, or any other page changes.

- 240×240 pixels, same black background and 232×10 four-sided progress geometry as Codex. The perimeter and the first horizontal bar derive from the **same actual Gemini-group 5H remaining percentage**; the second bar is the independently reported weekly value. No substitution from Claude/GPT or Gemini Argon. The complete normalized groups are retained for existing desktop quota details.
- Header: Gemini title at (14,31), the existing Codex membership badge anchor (61,29), mascot (64,64) in the existing 112×112 slot. The original AI-bot Starlight design (56×56, 2× nearest-neighbor) is MIT project artwork, not copied vendor artwork or a mark. A neutral 180 ms blink per 5 s is decorative, never a work/session indicator.
- Two rows at (20,178) and (20,201), 200×21 pixels, labels `5H` and `Weekly` in both languages; values truncate to integer percentages without changing the continuous bar fractions. Reset countdowns are based on actual reset UTC and known device clock (ceil minutes, consistent with existing Codex page). Count values show `#`, disabled `Off`, missing `--`; no invented percentage/bar for those kinds. A real zero is visibly `0%`. No fake countdown for missing time/value or disabled window.
- Healthy known data has no right-side status text. Cached values and perimeter are orange with explicit cache label; missing/invalid/unavailable data uses gray empty tracks and the appropriate compact warning. Source remains Antigravity subscription only, not Gemini API-project balances.
- Membership: the existing bounded `agy usage --json` contract does not guarantee tier. [Official CLI status-line fields](https://antigravity.google/docs/cli/statusline/#available-json-fields) do document an optional `plan_tier`, but that surface also contains private session/account metadata and involves separate local configuration. It is not enabled or read by this implementation. Until a verified authorized tier source exists, the badge is `Unknown / 未知`. No inference from quota, login change, raw account data, or new entry point.

中文：沿用 Codex 同一布局锚点，Gemini 首页独立展示官方 Gemini 模型组 5H/Weekly 剩余额度、原有倒计时口径、外圈 5H、原创星光小精灵和会员徽标。健康时右上角留空，异常或缓存才显示简短状态。其他模型组数据还在原电脑端统一额度详情，内部 `antigravity` 标识以及用户保存的页面及顺序不变。会员数据源没有可验证等级就显示未知，不猜测、不额外采集任何会话/认证内容。未新增专属入口、设置、远程执行或消息操作。

Windows/macOS existing device mirrors use the same geometry and a static open-eyes image generated from the same source art; this is not a claim about agent activity. `esp8266/scripts/generate_starlight_pet.py` is the editable original grid/palette and generates the flash header and the single shared desktop PNG.

## Source-only validation / 源码自测

Use the already resolved pinned libraries; this does not link a product firmware or create a package.

```sh
mkdir -p artifacts/google-esp8266/rendered
LIB=esp8266/.pio/libdeps/nodemcuv2
g++ -std=c++17 -Wall -Wextra -Werror -I esp8266/include \
  -I "$LIB/ArduinoJson/src" -I "$LIB/TFT_eSPI" \
  esp8266/test/native_antigravity_quota.cpp -o artifacts/google-esp8266/native-antigravity-quota
artifacts/google-esp8266/native-antigravity-quota artifacts/google-esp8266/rendered
python esp8266/scripts/generate_starlight_pet.py --mirror-output mac-app/Sources/AIBotBridge/Resources/StarlightPet.png --check
g++ -std=c++17 -Wall -Wextra -Werror esp8266/test/native_starlight_pet.cpp -o artifacts/google-esp8266/native-starlight
artifacts/google-esp8266/native-starlight artifacts/google-esp8266/rendered
```

Cloud actual production-parser/renderer checks passed, saving 36 240×240 RGB565/bilingual exact-font frames. The fixtures verify healthy header absence, cache, true zero, 99.9999 vs 100, count/disabled, unknown, missing/reset/old CLI, other groups never substituted, independent fills, perimeter and row pixel matching, unchanged snapshot no redraw, blink only inside mascot, countdown repaint only in rows, and generation/cache transitions. The original art decode test passed 115,200 full-frame pixel assertions (24 source pixels change during blink). The generated static desktop PNG matches the original open-eye frame. Existing native display-language regression passed (1,428 weather cases plus persistence/time/lunar bounds). Actual UI frames were reviewed for clipping, alignment and status distinction.

With the previous pinned build's exact Xtensa main.cpp compile flags, both the baseline and changed complete translation units compiled to scratch objects without linking. Before/after object text 152,019→152,256 B (+237), data 587→623 B (+36), bss 8,473→8,470 B (−3); original flash asset 3,168 B is in `.irom.text`, scanline buffer 224 B (272 B compiler-reported renderer stack frame), no new heap sprite or full-frame allocation. The last 0.5.10 linked build used flash 557,359/1,044,464 and RAM 48,120/81,920 B. Object differences are not final linked firmware capacity; that gate remains for the user's one consolidated build. No firmware image, new product version, package, installation, or flash was generated here.

Two desktop mirror source paths are aligned: Windows actual renderer/fixture compile and 32 bilingual logic assertions passed in a portable isolated harness, GDI drawing remains native-only; Mac glyph, geometry, resource, and source checks passed, three focused XCTest and 14 bilingual mirror frames are ready for native execution. True device ambient readability/animation timing, USB/LAN and Windows/Mac native mirror rendering remain pending. No actual account query or private data access was used.

中文：生产模板与真实 TFT 字体离屏验证 36 张，加宠物两帧 115,200 像素检查；完成实际 Xtensa 单个主编译单元的编译对比，不链接产品镜像。原固件容量充足，最终整链容量和实机仍须统一构建/验收。Windows/Mac 现有镜像按同一模型组与素材对齐，原生预览和真机未通过本次源码自测代替。

### 23:12 字体统一再修订（source-only）

用户要求不另搞字体，复用 Codex/Claude 真实 TFT Font1/Font2、原居中字号及 x+1 双笔。
抽取共享 SingleQuotaTypography 小组件，原 Codex/Claude 双周期和仅周周期四种文字组件
逐个 57,600 RGB565 像素完全一致。Gemini 标题/会员沿用原坐标，双周期条文字为避开
底部 3px 条仅上移 1px，Weekly 下伸笔画不裁切；12 项标签/数值/倒计时边界通过，36 张
中英新生产渲染通过，原宠物、外环、颜色、进度和非文字区域不变。
固定 SDK 源主编译单元 text 152,256→152,432 B（+176），data 623 / bss 8,470 不变；
未链接固件或登记版本。

Windows 0ac 实机 20 张镜像逻辑门禁通过，原 GDI 边缘严格实色断言失败（抗锯齿混色，
不是额度数据错误）；本次以已有 DeviceAscii 字形及仅像素矩形路径关闭 AA 对齐。
保留原严格实色断言，新增字形掩码门禁，真实原生重验待执行。Mac 同用已存在的
MacDeviceAscii 双笔；0ac 原 3+1 定向 XCTest 和 14 原生镜像帧通过但新字体仍需窄验。
同时纳入 Mac 已实测的 NSBitmapImageRep 测试资源初始化修复，不改变设备或产品逻辑。
