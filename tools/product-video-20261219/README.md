# 2026-12-19 宣传片与首页配图

[影片和摘要](../../docs/PRODUCT_VIDEO.md) · [配图来源](../../docs/SCREENSHOTS.md) · [三方素材](../../licenses/companion-art/NOTICE.md)

沿用 11 月 27 日版的标题、排版、转场、封面、音轨和段落顺序。大屏保留左右对照与居中展示两种布局，新增双屏 Gemini 对照和输入法演示。上方回复预览与候选栏同时可见，演示在选词后结束。时钟、音乐及桌宠用原生控件刷新。桌宠比较镜头仅替换底部导航，保留已授权的角色合成。未改产品 UI。

## 复现

在 macOS 上使用 CMake、Ninja、Clang、Python 3、NumPy 和带 libx264 的 FFmpeg（此次为 8.0.1）。在仓库外的新目录中执行。将 `R` 指向本仓库，`S` 指向独立、可写的 TAB5 333-R15 源码副本。按 [331 回放](../../docs/development/tab5-331-source/README.md)、[332 说明](../../docs/development/tab5-332-source/provenance.md)和 [333 说明](../../docs/development/tab5-333-source/README.md)依次恢复，在副本中准备锁定版本的 LVGL 和 ESP-IDF，路径为 `firmware/managed_components/lvgl__lvgl` 和 `.tools/esp-idf`。对照清单逐次核验，不向正式固件工程写入演示数据。

```sh
export R=/absolute/path/to/AI-bot
export S=/absolute/path/to/restored/source
T="$R/tools/product-video-20261219"
(cd "$S" && shasum -a 256 -c "$R/docs/development/tab5-333-source/SOURCE-SHA256.txt")
bash "$T/render.sh"
mkdir -p mirror
cp "$R/docs/assets/screens/esp-gemini-mac-0652.png" mirror/zh-CN-mirror-antigravity-fresh.png
bash "$T/export.sh"
python3 "$T/compose.py"
for clip in AI-bot-overview-20261219*.mp4; do
    ffprobe -v error -select_streams v -show_entries stream=width,height,duration,nb_frames,r_frame_rate "$clip"
    ffmpeg -v error -xerror -i "$clip" -f null -
    ffmpeg -v error -i "$clip" -map 0:a -c copy -f hash -hash sha256 -
done
```

`render.sh` 只在源码副本的测试目录生成 `film.c`。原生预览使用仓库已有的 macOS 计时与拼音适配，读取项目吉祥物作为模拟音乐封面与相机缩略图。小屏图片取自 [Mac 0.6.52](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.61) 在隔离用户目录运行 `--self-test-device-language` 的输出，文件名为 `zh-CN-mirror-antigravity-fresh.png`。

成片写入当前目录，配图写入 `screens/`。剪辑按从零开始的帧号定位原片显示区域，保留画面外的字幕和原片 AAC。编码器版本和平台可能影响输出摘要。

## 本次核验

- 333-R15 源码清单 1,083 项相符。在新构建目录重复执行，所用原生画面和 18 份导出配图逐字节相同。键盘演示断言最终草稿为“你好 hello”，提交次数未变。
- 两版均为 128 秒、30 fps、3,840 帧。完整解码成功，本地 Chrome 静音播放并跳转到 0、11.5、20.1、49.6、74.4 和 126.9 秒，时间轴继续前进。两版与原片 AAC 数据 SHA-256 均为 `84eb88ad38a81980880a8fa78bb924330f372e523080bf713d9ba97cbc498707`。
- 另行运行上游预览时，默认流程在节气“秋分”可见性、单独的 `TAB5_FONT_PAGES_PREVIEW` 在额度标题垂直位置、`TAB5_SESSION_UNREAD_ONLY` 在页面缓存就绪断言处停止。没有更改断言或产品代码。成片所用的五组专用演示、会话提醒与表盘场景均已单独执行。以上结果限于离屏预览和本地影片，不涵盖固件全量回归、硬件实拍或线上播放验收。
