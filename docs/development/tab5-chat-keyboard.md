# TAB5 对话键盘离线验收

此候选涉及 TAB5 对话编辑器及 USB 语音协商。基线为 main 的 e96b8ff1dfa3f5c29731a43b77a17d8e8385c9c5。先按 [331 恢复说明](tab5-331-source/README.md) 得到独立 source 目录，然后在该目录执行以下命令。REPO 指向本仓库绝对路径。不要在原始 331 快照上原地叠加。

```sh
sha256sum --quiet -c "$REPO/docs/development/tab5-331-source/SOURCE-SHA256.txt"
git apply --check "$REPO/docs/development/tab5-chat-keyboard.patch"
git apply "$REPO/docs/development/tab5-chat-keyboard.patch"
cut -c67- "$REPO/docs/development/tab5-331-source/SOURCE-SHA256.txt" |
  while IFS= read -r f; do printf '%s\0' "$f"; done | xargs -0 sha256sum | sha256sum
```

1,083 个文件回放后清单 SHA-256 为 `3d320a712f0bf2058d27a5a07f87b69d813a0e386f5d7b30ac09e02f35405142`。补丁 SHA-256 为 `54a78a775cfe45db97ada5991d68ba66b1b8fc2d7de4cefbc2116e35c593475f`。相对 332-R5（4b29c2fa70ea69b03478005fa44e4e003b89decd）仅更改 firmware/main 中的 usb_keyboard.inc、voice_remote.c 和 build_revision.h。前两项与独立 331-R9 增量 0930089bfb6a2293c836c7cd5b5acc1f367709a692206d2fb58f2ca97275908e 对应源码逐字节相同。

对话页只用底排中英键切换。中文九键、英文全键，初始跟随界面语言，当前运行期间重新打开保留选择。无独立布局键，不读取或覆盖旧布局偏好。中文九键 2–9 的编码仅供查词，完整匹配时显示首选读音。切换英文后未编辑即切回可恢复待选拼音，收起或开始编辑英文时放弃未选串，保留已输入文字。数字页可以原样输入数字。沿用 55,365 条离线词库，用有序前缀查找匹配数字，续词仅含六组固定短语，不保存用户词频。只显示当前任务已有回复的第一行，不额外读消息。输入框右侧常显原 72×72 麦克风，点击和长按声纹空格共用原语音入口。输入框宽 1,100 px。空白、拼音和已输入文字都使用同一位置。进入语音后控件回到原位，立即刷新命中区。未选拼音沿用收起规则，不提交数字编码。长拼音区宽 354 px，续词候选区宽 1,104 px。中英文草稿均固定 96 px 高。英文采用原创 293 词离线词表（1,832 字节），从两个字母开始匹配当前词前缀，点选才替换，空格不自动补全。收起位置固定。九键首格 @# 打开符号页，数字 1–9 在右上角，左列四个标点和符号，右列退格、换行及跨两行发送。全键带上标，第二行错位居中，发送在底排右侧，换行在 123 页。中英键突出当前语言。空格短按在待选时沿用首选上屏，空闲时输入空格。长按消耗本次触摸并调用原语音入口，收起恢复原录音控件。

## 定向复现

按原 331 依赖锁准备 ESP-IDF 和修补后的 LVGL。使用仓库的 POSIX 预览项目，另建输出目录运行。截图全部为合成数据。

```sh
export TAB5_VECTOR_FONT_RAW="$PWD/font.raw"
python3 -c 'import os,zlib;open(os.environ["TAB5_VECTOR_FONT_RAW"],"wb").write(zlib.decompress(open("firmware/main/tab5_ui_outline.zlib","rb").read()))'
cmake -S "$REPO/docs/development/tab5-329-google-quota/host-preview" -B host -G Ninja \
  -DTAB5_SOURCE="$PWD" -DTAB5_IDF="$IDF_PATH"
cmake --build host --target ui-preview --parallel 2
for test in CHAT_R2 CLEAR_RENDER CHAT_HOLD CHAT_TOUCH CHAT_KEYBOARD CHAT_VOICE PINYIN VOICE_STOP_TOUCH VOICE_PERMISSION_HINT WORKSPACE_SWITCH_SYNC WORKSPACE_CONTROLS GEMINI_REVIEW RECOVERY VOICE_REFRESH; do
  env "TAB5_${test}_ONLY=1" host/ui-preview || exit 1
done
TAB5_CHAT_KEYBOARD_ONLY=1 TAB5_CHAT_EN=1 host/ui-preview
```

R5 复测英文候选、键盘切换、标题、清空与模拟回填，长按和语音触控沿用相同功能源码的离屏结果，输入框与翻页键右边线均为 x=1137，麦克风与收起键同轴，其余沿用已测结果。真实 LVGL 指针事件覆盖输入框、键盘、候选和收起。逐个点击九键角标，验证首格打开符号页及 @ 和 # 输入。四次点击输入框右侧原麦克风和四轮全键与九键模拟按住、拖出、长按重复和释放，逐轮只启动一次，回填草稿且不发送。右栏换行与发送之间双向移出均取消。模拟断连不提交，恢复合成会话后显式点击提交一次。R1 的清空测试在展开后仍按被遮挡的原按钮。R2 收起时保留长按清空，展开时实际按退格、等待长按成立、向上滑动 52–130 px（横偏不超过 24 px）。16 组存储前空白帧和增量重绘比较均通过。两种键盘的轻滑、斜移、单长按和换代都不清空。R3 已移除顶部文字胶囊，收起仍为 62×56。话筒位于 x=1170–1241、y=144–215，外扩 8 px 后与收起键之间仍有 14 px 空隙。

同一客户端与任务的标题可用于替代孤立的心跳标记。原有完整回复与原始任务对象不改。TASK 标题、responses 和内联缓存均用合成数据验证，现场上游字段未捕获。TAB5_SESSION_SOURCE_ONLY 在 R1 和 R2 均于 session_source_test.h 第 38 行重绘缓存就绪断言失败，未计通过。

## 内部编译记录

ESP32-P4，ESP-IDF 5.4.2，USB HID 和本地图集开启。内部候选 332-R6，运行版本 0.2.332-ui，修订 R6。原键盘试编 70d967af 已停用，正式 331 回退应用为 1a6c5b59。

| 项目 | 结果 |
| --- | --- |
| 应用镜像 SHA-256 | `6f5e4771c76801311984ba55acfa9fe52a1f4b44bcedefdddbd316ee777e94ec` |
| ELF SHA-256 | `4bfe51de86e1cb27b036dc4ea6812c421b94f15e596def75fcc17b27acd641eb` |
| 应用大小 | 6,878,592 B，较 R5 变化 +1,312 B |
| 两个 OTA 槽 | 每槽 7,208,960 B，余 330,368 B，构建工具提示接近容量上限 |
| 相机 SRAM 链接门槛余量 | 低区 96 B、高区 336 B |

### 实机前的验证记录

分区表、应用校验、图库栈、绘制后端、显示中断、UI 内存、BLE 栈和可执行保护检查通过。实际触感、断电重启后的默认语言、九键延迟、运行堆峰值和配对设备语音回传仍待实机。未对真实会话发送内容。

R6 通过固件隔离协商测试、Windows R28 焦点证据单元测试、麦克风和长按空格离屏回归。离屏语音使用测试替身。待已配对 TAB5 与实际 Windows R28 验证一键开始、停止回填原草稿、取消和失效保护。未刷机，未公开。

### 2026-12-16 后续实机确认

用户已确认 332-R6 与 Windows R28 配对时的 USB 语音结果。正式升级包与首装包沿用该应用，仅对封装和加载做离线核验，未重新刷机。详见[应用与原包来源](tab5-332-source/provenance.md)。
