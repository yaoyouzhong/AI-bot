# Third-party notices

AI-bot's own source code, including its Windows/macOS bridges and ESP8266/TAB5 firmware, is licensed under the MIT License. Dependencies remain under their respective licenses. See [TAB5 scope](docs/TAB5-LICENSE-SCOPE.md); TAB5 packages retain their component notices separately. Third-party service marks are not covered by the project's MIT grant.

| Component | Use | License/source |
| --- | --- | --- |
| Gemini service mark (Google LLC) | Identifies Gemini in the Windows and macOS device previews. No endorsement or affiliation is claimed. | [Original product icon](https://www.gstatic.com/marketing-cms/assets/images/a4/97/92c1ec494d129f3fb8d7caa91584/gemini-update.png) · [Source and derivative digests](licenses/materials.json) |
| TFT_eSPI Fonts 1, 2 and 4 raster subsets | ESP8266 stock-code and device-language glyphs and Windows/macOS mirrors | TFT_eSPI 2.5.43 component notices; [license](licenses/tft-espi/LICENSE.txt); [source](https://github.com/Bodmer/TFT_eSPI/tree/v2.5.43/Fonts) |
| .NET, `System.IO.Ports`, and `System.Speech` 8.0.0 | Windows bridge runtime, serial transport, and installed Microsoft SAPI speech recognition | MIT, https://github.com/dotnet/runtime |
| Microsoft.Web.WebView2 1.0.4078.44 | Authorization browser control/loader | Package's Microsoft BSD-style LICENSE.txt; browser Runtime installed separately under its Microsoft terms, https://developer.microsoft.com/microsoft-edge/webview2/ |
| Microsoft.Windows.SDK.NET.Ref 10.0.19041.56 | Windows SDK .NET projection and WinRT runtime DLLs | Windows SDK terms, https://aka.ms/WinSDKLicenseURL; both net8.0 DLLs explicitly listed at https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref |
| Kyle's NetEase Cloud Music playback reference | Two instruction signatures and playback field layout; independent read-only adapter | MIT, https://github.com/Kxnrl/NetEase-Cloud-Music-DiscordRPC; pinned source and original notice in `licenses/netease-clock-reference/` |
| Kyle's QQ Music playback reference | One x86 initialization signature and current-song field/string layout; independent bounded read-only adapter | MIT, same pinned upstream revision; original notice and provenance in `licenses/qqmusic-clock-reference/` |
| ESP8266 Arduino core | Firmware framework | LGPL-2.1 and component-specific notices, https://github.com/esp8266/Arduino |
| TFT_eSPI | ST7789 display driver and fonts | FreeBSD/MIT/BSD component notices, [license](licenses/tft-espi/LICENSE.txt), https://github.com/Bodmer/TFT_eSPI |
| ArduinoJson | Firmware JSON parser | MIT, https://github.com/bblanchon/ArduinoJson |
| WiFiManager | ESP8266 captive Wi-Fi configuration portal | MIT, https://github.com/tzapu/WiFiManager |
| Open-Meteo API data | Weather, air quality, and geocoding | CC BY 4.0, https://open-meteo.com/en/license |
| Espressif NONOS SDK | Wi-Fi and ESP8266 runtime in Arduino core | Espressif MIT License with ESP8266-only condition; core tools/sdk/License |
| LittleFS | Device filesystem | BSD-3-Clause; core libraries/LittleFS/lib/littlefs/LICENSE.md |
| lwIP | Device IP stack | BSD notice in core tools/sdk/lwip2/include/lwip/init.h |
| umm_malloc, libb64, eboot, uzlib, BearSSL and other bundled core components | Core utilities; archive includes component sources/notices | Original per-component notices retained; inclusion in source materials does not imply every component is linked |
| GCC 10.3.0 runtime | Linked compiler support code | GPL-3.0 with GCC Runtime Library Exception 3.1; licenses/firmware-toolchain/ |
| newlib 4.0.0 | Embedded C runtime | Collection of permissive notices in licenses/firmware-toolchain/COPYING.NEWLIB |

Release archives must preserve the license texts delivered by package managers when their terms require redistribution with binary forms.

Windows packaging collects notices from actual restored NuGet packages, plus the
targeting pack excluded from ordinary NuGet library lists. The two SDK DLLs must
match the reviewed originals by SHA-256. Complete SDK terms and REDIST evidence
are bundled, not replaced by this table or MIT. See [distribution terms](docs/DISTRIBUTION_TERMS.md).

Firmware packages include application and actual core/library sources for modifying
and rebuilding the LGPL-linked work, component notices, build configuration and
hashes. Original component notices take precedence over this summary. Toolchain
executables are installed separately, not redistributed in the materials archive.
See [firmware materials](docs/FIRMWARE_PACKAGE.md).

## Windows installer

The setup executable is generated with Inno Setup 6.4.3 (Jordan Russell and
Martijn Laan). Its original license is included as `licenses/inno-setup/license.txt`.
The compiler is restored from the hash-pinned, unofficial Tools.InnoSetup NuGet
redistribution; it is a build tool, not an application runtime dependency.
Microsoft .NET 8 Desktop Runtime and the Evergreen WebView2 bootstrapper retain
Microsoft's respective license terms. The .NET installer is downloaded only when missing and checked against a build-pinned hash; the unmodified Microsoft-signed WebView2 bootstrapper is bundled. Neither is licensed under this project's MIT license.
`INSTALLER_DEPENDENCIES.json` records their sources and checksums. Internet access is required when either runtime is missing. Uninstalling AI-bot retains these shared
runtimes and the user's AppData.

## Graphical firmware tool

Windows and Apple Silicon Mac packages include the unmodified Espressif esptool 4.9.1
standalone executable, LICENSE and README from the official GitHub release.
The build verifies the full upstream archive and executable SHA-256, then creates
a deterministic archive subset omitting unused tools. Each runtime pins that subset's
SHA-256 before extraction/execution. The build also includes the matching esptool source
distribution (with its GPL license) and an ORIGIN.json hash/source record.
Original LICENSE and README bytes remain inside the subset; ORIGIN.json records
upstream, subset, executable and source hashes plus the selected file list.
Runtime flashing requires no tool download. Generated archives are not committed.
The flasher icon is original geometric artwork from tools/build_flash_icon.py.
Source, licenses and releases:
https://github.com/espressif/esptool/tree/v4.9.1
https://github.com/espressif/esptool/releases/tag/v4.9.1

Device backups are private runtime data, never distribution materials.

## TAB5 voice audio library

The Windows TAB5 voice bridge uses NAudio.Wasapi and NAudio.Core 2.2.1 (MIT), by Mark Heath and contributors. Source: https://github.com/naudio/NAudio. The original MIT notice is retained in `licenses/naudio/license.txt`. VB-CABLE is a separately installed third-party driver and is not bundled or licensed by this repository.

## Solar-term date facts / 节气日期数据

Mac and Windows read public date facts from the Chinese Academy of Sciences, Purple Mountain Observatory annual calendars: https://pmo.cas.cn/xwdt2019/kpdt2019/202203/t20220309_6386774.html. No source PDF, website layout, logo or publisher code is bundled. Attribution and the current publication boundary are recorded in `licenses/pmo-calendar/NOTICE.md`; the source documents retain the publisher's rights.

Windows uses PdfPig 0.1.16 by UglyToad and contributors to extract PDF text. Package: https://www.nuget.org/packages/PdfPig/0.1.16; source: https://github.com/UglyToad/PdfPig. The complete original license, including its PDFBox/FontBox and Adobe component notices, is retained in `licenses/pdfpig/LICENSE` and copied with Windows output. Mac uses system PDFKit and does not depend on PdfPig.

两端独立读取中国科学院紫金山天文台公开节气日期事实，不捆绑来源 PDF、网页布局、标志或发布方代码。Windows 的 PDF 文字读取使用 PdfPig 0.1.16，保留完整 Apache-2.0 与其内嵌组件许可；Mac 使用系统 PDFKit。数据归属、发布范围及依赖原许可见上述记录。

## Mainland China holiday dataset

TAB5 checks the publicly maintained holiday-cn JSON dataset by NateScarlet (MIT): https://github.com/NateScarlet/holiday-cn. Each accepted year must cite a State Council notice; this is a third-party dataset, not an official government API. The 2026 test fixture comes from that project. Its original license is retained in `licenses/holiday-cn/LICENSE`. Cached schedules survive network failures; unpublished years are never generated from predictions.

## TAB5 monthly calendar artwork and font

The .124 monthly-calendar flower illustrations were generated for this project
without external image references. Original transparent PNGs, subject prompts,
source hashes and the LVGL encoding script are retained in the separate TAB5
source under `firmware/assets/calendar-flowers/` and
`scripts/generate-calendar-flowers.py`. They are project-generated artwork,
not images copied from another repository. The calendar labels use the existing
Noto Sans CJK SC Regular source (SIL OFL 1.1), SHA-256
`2c76254f6fc379fddfce0a7e84fb5385bb135d3e399294f6eeb6680d0365b74b`;
the TAB5 source retains its notice and subset generator.

The local .318 session-source badges also use this Noto Sans CJK SC Regular
source under SIL OFL 1.1. `tab5_source_20.c` contains a 20px subset for ASCII
and fixed source labels; other labels reuse the existing 24px font. The source
hash above is checked before generation. See
`docs/development/TAB5-SESSION-SOURCE-20261107.md` for the local artifact record.

The classical left cover uses LXGW WenKai Regular v1.522 under SIL OFL 1.1.
Copyright 2021–2026 LXGW and 2020 The Klee Project Authors. Upstream:
https://github.com/lxgw/LxgwWenKai/releases/tag/v1.522 (`LXGWWenKai-Regular.ttf`).
Source SHA-256: `39ad71264b588165b469e35e6afb162a378dacd1f95348160240ba9038ac3009`.
The TAB5 source retains the complete license at `firmware/main/CalendarWenKai-OFL.txt`
and the subset generator at `scripts/generate-calendar-font.py`.
The custom subsets include `tab5_calendar_month_48`, `tab5_calendar_verse_24`
and `tab5_calendar_meta_18`. The readability update keeps WenKai and Ma Shan Zheng
verse subsets at 24 px and adds `tab5_calendar_running_28` at 28 px, with 4 bpp
coverage, losslessly compressed bitmaps and the same pinned sources. Native-only
comparison subsets render the October poem in WenKai 24 px and Zhi Mang Xing 26 px.
Calendar glyphs and the 72/96/144 px numeral subsets use lossless bitmap compression.
Numeral outlines, grayscale and metrics are unchanged; general Chinese UI fonts remain uncompressed.
The poem body selects among three distinct OFL calligraphic faces by solar term:
LXGW WenKai, Ma Shan Zheng and Zhi Mang Xing. Each poem uses one face throughout;
only its required glyphs are included. Font/source coverage is checked before generation.
Ma Shan Zheng: Copyright 2018 The Ma Shan Zheng Project Authors;
Google Fonts commit `406197b91ff39a93061c2c2eeaee67ddf2ae1f0d`, font SHA-256
`6d2546bb189c732a8ca29af9e22457b152387d158aa459e4ac2ce1e51788b7fb`.
Zhi Mang Xing: Copyright 2018 The Zhi Mang Xing Project Authors;
Google Fonts commit `b12c22f97f4769802373d8de6a0f4115eabb9a24`, font SHA-256
`644e0cae9b40f0b10ab729a01bd32032e3973bac22be3dccae01bf6ae7fde969`.
The TAB5 source retains exact download URLs and hashes in
`firmware/assets/calendar-calligraphy-sources.json`, with complete upstream licenses
in `firmware/main/mashanzheng-OFL.txt` and `firmware/main/zhimangxing-OFL.txt`.
The 24 classical poem texts are public-domain originals; source links and variant notes
are recorded in the TAB5 source at `firmware/assets/calendar-poems.json`.
No modern translations or commentaries are embedded. Seasonal pairings are editorial
selections and do not imply that all poems were written for the named solar term.

## TAB5 annual screensaver font

TAB5 .118 annual screensaver digits use a subset of Nunito by The Nunito Project Authors (2014), SIL Open Font License 1.1. Source is pinned to Google Fonts commit `8b0a1d0f5983c89bc2b93f1b5fb55f9e252744b5`, `ofl/nunito/Nunito[wght].ttf`, SHA-256 `bb55a5ca5c2042335b3991af27c4d0705d0ef41cac6164ac737fd8f2a1e85207`. The separate TAB5 source includes the full license in `firmware/main/Nunito-OFL.txt` and its reproducible subset generator. This font is not embedded in the Windows bridge.

Its rounded Chinese labels use Resource Han Rounded CN Bold v0.990 by Cyano Hao (2018–2019), with portions by Adobe (2014, 2015, 2018), SIL OFL 1.1. Source: https://github.com/CyanoHao/Resource-Han-Rounded/releases/tag/v0.990 (`RHR-CN-0.990.7z`); font SHA-256 `f713907a21a10701cd68a7ce3e345ccdce46c789e1809d65ace54e095d7107c3`. The TAB5 source retains the license in `firmware/main/ResourceHanRounded-OFL.txt` and generates only the annual UI glyph subset.

## TAB5 daily art gallery

`windows-app/AIBotBridge/Assets/DailyArt/` contains native-display layouts made
from documented public-domain, CC0 or CC BY 4.0 reproductions of
paintings and calligraphy.
These underlying artworks are not covered by AI-bot's MIT ownership claim.
Individual museum records, image-reproduction sources, license designations,
source dimensions/checksums and explicitly recorded display crops are retained
in `catalog.json`, `provenance.json`, `selection.json` and `NOTICE.md` in that folder.
The Met and Cleveland Museum of Art assets use their Open Access CC0 images
(https://www.clevelandart.org/open-access); other image reproductions retain
their documented Commons Public Domain / CC0 status. The Princeton Zheng Xie
image follows https://artmuseum.princeton.edu/art/our-collections/image-use-and-access
(public-domain image, with the credit: Image courtesy of the Princeton University
Art Museum). Its photographed background and color chart are removed using the
explicit crop in selection.json; the complete written sheet and seals remain.
The NPM Su Shi and Wu Ju additions use CC BY 4.0 images extracted from
documented Commons PDF mirrors without re-encoding. Attribution: 國立故宮博物院，
台北，CC BY 4.0 @ www.npm.gov.tw. License: https://creativecommons.org/licenses/by/4.0/.
The display derivatives are resized, captioned and JPEG-encoded; explicit crops,
full work attribution and PDF SHA-256 are retained in selection.json.
The Minneapolis Institute of Art additions use images individually marked Public
Domain, under https://github.com/artsmia/collection-info/blob/gh-pages/open-access.md.
Credit: Minneapolis Institute of Art. Complete multi-leaf works are grouped;
each additional source image retains its source URL, dimensions, crop and SHA-256.
Paris Musées / Musée Cernuschi additions use official download-package images
individually marked CC0 in the museum's IIIF manifests; selection.json retains
the manifest URL, archive download URL and original archive member name.
License: https://creativecommons.org/publicdomain/zero/1.0/.
The Rijksmuseum Zhang Jian couplet is marked Public domain at
https://id.rijksmuseum.nl/20075101. Its two official IIIF images are downsampled
within the service's image-area limit. Credit: Rijksmuseum / Royal Asian Art Society.
Each complete pair is one artwork; both image sources remain individually documented.
Modern commentary is not
embedded. Resampling, display crops, captions and JPEG encoding do not repaint
or restore the artworks. Captions are rasterized with the previously documented
OFL-licensed LXGW WenKai; no additional font binary is shipped with this gallery.

## Selected mascot design media

### Official native Codex and Clawd companions

For TAB5 0.2.312-ui, the project owner confirmed public redistribution authorization for the supplied OpenAI Codex atlas and Anthropic Clawd animation frames on 2026-11-04. Original artwork and marks remain outside AI-bot's MIT grant. Source URLs, fingerprints, the precise confirmation and native-preview attribution are recorded in [licenses/companion-art/NOTICE.md](licenses/companion-art/NOTICE.md). This authorization is separate from the older promo-video-only animation permission; no earlier project's animation is included in this firmware.

2026-11-04，项目维护者确认 Codex 官方图集和 Clawd 原版动画两套素材均具有随 AI-bot 固件公开再分发的授权。素材归属及指纹随声明保留，不纳入项目 MIT；旧宣传片素材的既有授权不作扩展。

### Legacy Claude headphones animation

On 2026-11-11, the project owner separately confirmed public distribution of the six-frame Claude headphones animation and its transcoded form with AI-bot TAB5 firmware. TAB5 0.2.319-ui R2 uses the six frames for Claude's working state. The artwork is outside AI-bot's MIT grant. The [companion artwork notice](licenses/companion-art/NOTICE.md) records the source, fingerprints and distribution scope.

2026-11-11，项目维护者另行确认旧宣传片中的 Claude 耳机六帧及其固件内转码版本可随 AI-bot TAB5 固件公开分发。TAB5 0.2.319-ui R2 在 Claude 工作中状态使用这六帧。素材授权独立于 AI-bot 的 MIT 许可，来源、指纹和分发范围见[萌宠素材声明](licenses/companion-art/NOTICE.md)。

### Optional preview media

The optional PNG/GIF under `docs/assets/pet/` and selected documentation/video
previews contain a Codex product mark on the laptop. That identifier remains the
property of its respective owner and is outside AI-bot's MIT grant. AI-bot is not
affiliated with or endorsed by OpenAI. The character and animation contributions
were generated for this project; no legacy or Petdex animation was copied.
See `PROVENANCE.md` and the same-name notice accompanying the GIF. These media
assets are optional and do not replace installed application/firmware defaults.

### ColBase / Tokyo National Museum calligraphy

The 72 ColBase images added to the daily calligraphy gallery use CC BY 4.0 under [ColBase terms](https://colbase.nich.go.jp/documents/term?locale=zh). Credit: ColBase / Tokyo National Museum. Each frame states that AI-bot resized and laid out the source image; the result is not presented as museum-produced. The complete source URLs, Chinese titles, qualified attribution where applicable, hashes and sizes are in Assets/DailyArt/selection.json, provenance.json and NOTICE.md.

新增72件ColBase／东京国立博物馆书法依CC BY 4.0署名使用；画面标注经排版加工，逐件来源、归属、尺寸和校验值见上述文件。

The next ColBase batch adds 47 works / 118 original images under the same terms, for 119 ColBase works in total. Complete albums, multi-panel sets and couplets are counted once; all individual image sources and modification credit remain recorded.

后续新增47件／118张原图，ColBase来源累计119件；8册册页、3组多屏与1副对联各计一件，逐图来源与加工署名完整保留。

The album/handscroll batch adds 45 works / 328 museum originals under the same ColBase terms, bringing ColBase to 164 works. Nineteen albums and twenty-six scroll/section-based works each count once. Original authorship, sequence, attribution qualifiers and five colophon-separating crops are recorded per work and per image.

册页与手卷批次再增45件／328张原图，ColBase累计164件。19册册页与26件手卷／分段作品各计一件；逐件核对原作者、顺序、归属限定并记录5处排除后人题跋的裁切。

The final annual batch adds 63 ColBase works / 582 originals, followed by two short works / two originals, bringing ColBase to 229 works. Thirty-four complete rubbing albums in the annual batch preserve historical losses and distinguish inscription dates from impression dates. All use the same documented CC BY 4.0 terms and modification credit.

年度补齐批次新增63件／582张ColBase原图，短幅批次再增2件／2张原图，ColBase累计229件。年度批次含34件完整拓本，保留残损并区分碑刻、拓印年代；继续按CC BY 4.0署名并说明排版加工。

The short batch also adds 26 Mia works (37 public-domain originals) and 17 Met works (17 CC0 originals). Eight complete couplets and one four-panel set are grouped and laid out two panels per page, preserving all text and seals. Original image URLs and hashes remain individually recorded. Museum romanized author names are retained where the Chinese characters have not been verified. Eight additional Mia reserves remain local and outside the distribution catalog.

短幅批次另含明尼阿波利斯26件（37张Public Domain原图）和大都会17件（17张CC0原图）。8副完整对联与1组四屏各算一件，每页并排两屏，保留全部文字、落款及逐图来源和校验值。未核实汉字的作者沿用馆方罗马字姓名。另8件Mia候选仅留本地，不在分发catalog内。

## TAB5 supplemental reading glyphs / 阅读补充字形

The TAB5 `tab5_font_24` subset includes supplementary ideographs, including U+276C4, U+28811 and U+2C64E, from Plangothic P1 Regular V2.9.5795, Copyright (c) 2024 Fitzgerald P. Köeingsegg, under SIL OFL 1.1. Source: https://github.com/Losketch/Plangothic-Project/releases/tag/V2.9.5795. Source font SHA-256: `322a96735fd2ee13bb58337e338d891eda3c3a8231f866222e684c9a4b1b5833`. The full license is retained in the separate TAB5 project at `firmware/main/Plangothic-OFL.txt`; the modified subset uses the project name `tab5_font_24`.

TAB5 阅读字库补入生僻字（包括上述三个），保留上游 SIL OFL 1.1 许可及来源校验值。

Noto Sans Regular (Copyright 2015–2021 Google LLC) supplies U+202F; Noto Sans Math Regular (Copyright 2018 Google LLC) supplies U+21A4. Both use SIL OFL 1.1 from notofonts/noto-fonts commit `ffebf8c1ee449e544955a7e813c54f9b73848eac`; source SHA-256 values are `b85c38ecea8a7cfb39c24e395a4007474fa5a4fc864f6ee33309eb4948d232d5` and `80b61fd613d3519197e64fff6f7e71fdc7f3e6526440ea4115b554ef7fd59af7`. Full license: separate TAB5 project `firmware/main/NotoSupplement-OFL.txt`. Source: https://github.com/notofonts/noto-fonts/tree/ffebf8c1ee449e544955a7e813c54f9b73848eac/hinted/ttf .

阅读字库另从上述官方 Noto Sans / Noto Sans Math 补入窄不换行空格和箭头符号；原有字形的尺寸与压缩像素保留，新字形单独追加。本地图库 ZIP 包不含固件字库，不会替换设备程序。

## Bosch BMI270 orientation sensor

TAB5 portrait art mode uses Bosch Sensortec BMI270 SensorAPI under BSD-3-Clause. Copyright (c) 2023 Bosch Sensortec GmbH. The unmodified driver subset and official maximum-FIFO configuration come from M5Stack M5Tab5-UserDemo commit b4e356bc491ca070d54004718dad789c07d5fc93, platforms/tab5/components/sensor_bmi270. The TAB5 firmware retains full license text and source provenance in firmware/components/bosch_bmi270/LICENSE and SOURCE.md. Only accelerometer measurements are enabled; no copied third-party application UI is included.

TAB5艺术屏保的方向检测使用Bosch官方BMI270驱动（BSD-3-Clause），完整许可与固定来源保留于独立TAB5工程上述路径。

## Museum artwork expansion, 2026-10-08

The first local batch added 1,363 paintings and 86 calligraphy works, reaching 1,765 / 497 independent works. Newly used sources are Cleveland Museum of Art (CC0), ColBase / Tokyo National Museum (CC BY 4.0 with source and layout-modification credit), and Minneapolis Institute of Art (Public domain). Complete albums and panel sets count once. Official original-language creator names, attribution/copy qualifications, per-image source URLs and SHA-256 fingerprints are retained in the DailyArt selection/provenance records. No generative repair or recoloring is performed.

第一批本地图库新增1363件名画、86件书法，当时为1765／497件独立作品。新增来源为克利夫兰艺术博物馆（CC0）、ColBase／东京国立博物馆（CC BY 4.0，署名并说明排版加工）及明尼阿波利斯艺术博物馆（Public domain）。整册和成套作品各计一件；保留原语言姓名、归属限定、逐图URL与原图SHA-256，不生成式修复或改色。细节裁切另有记录，全幅仍保留。

See [the expansion report](docs/art-guides/EXPANSION-2026-10-08.md), [CMA Open Access](https://www.clevelandart.org/open-access), and [ColBase terms](https://colbase.nich.go.jp/pages/term?locale=zh). Local optional ZIPs carry the full notices and source metadata; these files have not been publicly released or installed on the user's device.

## Calligraphy supplement, 2026.10.08.1 / 书法追加来源

The second local batch adds 370 calligraphy works from official museum services: ColBase / Tokyo National Museum 98 (CC BY 4.0, attribution and layout modification credit), Metropolitan Museum of Art 55 (CC0), Princeton University Art Museum 1 (Public domain; image courtesy credit), Cleveland Museum of Art 3 (CC0), and Minneapolis Institute of Art 213 (Public domain). Per-image official URLs, component identities and SHA-256 fingerprints are retained in selection.json and provenance.json. Complete sets count once; originals are resized and laid out, without generated repairs or recoloring.

第二批新增书法370件，五家馆方来源及各自许可如上。逐图保留来源、组件身份及原图校验值；对联、三联幅、四屏、十二屏、整册均只算一件。拓本、摹本和传称限定不删改，图像仅缩放与排版，不进行生成式修补或改色。馆方现代介绍另以中文改写，不以图片开放许可代替文章许可。

### Desktop connection icons / 电脑连接图标
USB (U+F287), Wi-Fi (U+F1EB), Bluetooth (U+F293) reuse the exact Font Awesome outlines from TAB5's LVGL FontAwesome5-Solid+Brands+Regular.woff. Copyright Font Awesome; font-derived outlines under SIL OFL 1.1. Reproducible extraction: scripts/extract_tab5_transport_icons.py; source SHA-256 is recorded in Tab5TransportGlyphs.cs. License and attribution: licenses/font-awesome/. Shape geometry is unchanged, scaled and tinted at runtime. Source: https://github.com/lvgl/lvgl/tree/master/scripts/built_in_font .

## Hardware introduction composites / 硬件介绍合成图

The TAB5 composite is based on M5Stack official product photography, with the native AI-bot quota screen inserted. M5Stack retains rights to the photograph and its derivative portions; the project MIT license does not cover these portions. The ESP8266 composite uses an SD2 enclosure reference from GetIoT; the reference photo is not redistributed. Reference photographs, hardware designs and pre-existing UI artwork retain their respective rights. Both images are labeled composites with demo data, not hardware photographs or vendor endorsements. Sources and modification records: [HARDWARE-IMAGES](docs/HARDWARE-IMAGES.md).

TAB5 合成图使用 M5Stack 官方产品实图与本项目额度界面；官方图片及衍生部分不纳入项目 MIT 许可。小屏使用 SD2 外形参考，未再分发参考原照片。两图均标明合成展示，来源、修改与生成记录见上述文档。

`docs/assets/hardware/tab5-side-official.png` is cropped from M5Stack's official `C145_10.webp` photograph, with no redrawing or sharpening. Copyright remains with M5Stack; this photo is excluded from the project's MIT license. / TAB5 侧面图取自 M5Stack 官方实图，仅裁去留白，未重绘或锐化，不纳入本项目 MIT 许可。来源及裁剪坐标见上述配图记录。

The additional GPIO, M5 logo, antenna and back photographs (`tab5-side-gpio-official.png`, `tab5-side-logo-official.png`, `tab5-side-antenna-official.png`, `tab5-back-official.png`) are whitespace-only crops of official `C145_11.webp`, `C145_12.webp`, `C145_13.webp` and `C145_09.webp`. M5Stack retains copyright; these photographs are excluded from the project MIT license. Source URLs, exact crop rectangles and file hashes are recorded in [HARDWARE-IMAGES](docs/HARDWARE-IMAGES.md) and `licenses/materials.json`. / 新增三侧面与背面实图同属 M5Stack 官方照片，仅去除留白，不重绘、不锐化，不纳入项目 MIT 许可。

## Optional TightVNC Server / 可选 Wi-Fi 解锁组件

Windows packages include the unmodified official TightVNC 2.8.90 x64 MSI as a
separate, optional GPL v2 component, copyright GlavSoft LLC and the contributors
identified in its source. AI-bot communicates with its local service through RFB;
no TightVNC source is incorporated into the bridge. The MSI, full corresponding
official source archive, GPL text and origin/hash record are shipped together in
`components/tightvnc/`. Server installation requires a separate user action and
Windows administrator authorization. Viewer is not installed. Source and license:
https://www.tightvnc.com/download/ and https://www.tightvnc.com/licensing.php .
Pinned filenames, SHA-256 values and provenance: `licenses/tightvnc/ORIGIN.md`
in the repository, copied to `components/tightvnc/ORIGIN.md` in Windows packages.

Windows 包随附独立、可选的官方 TightVNC 2.8.90 x64 MSI（未修改，GPL v2），
并在同目录附完整对应源码、GPL 许可及来源校验记录。用户主动点击安装并授权后，
仅安装 Server 服务。AI-bot 通过本机 RFB 通信，不将 TightVNC 源码并入桥接。

## Product film 0.6.9 / TAB5 217

The separately distributed product-video source contains adapted scaffold and audio mixing/effect code from https://github.com/op7418/guizang-product-video-skill under AGPL-3.0; its LICENSE and NOTICE remain in that archive. Inter and Noto Sans SC retain OFL notices. Original project music, mascot and native fixture captures retain their own provenance. Mi Fu, Hongxian Poems, Tokyo National Museum / ColBase TB-1459 (https://colbase.nich.go.jp/collection_items/tnm/TB-1459?locale=zh), is CC BY 4.0, scaled/cropped inside native UI. This does not imply museum endorsement. No commercial song/album artwork or runtime-extracted launcher icons are redistributed. Details and hashes: [PRODUCT_VIDEO](docs/PRODUCT_VIDEO.md), [SCREENSHOTS](docs/SCREENSHOTS.md), licenses/materials.json.

独立视频工程保留上述 AGPL／OFL 与作品署名条款，不将第三方素材自动归入项目 MIT；控制画面仅使用通用类型字形。


## TAB5 camera software JPEG / 相机软件编码

The TAB5 .254 source patch includes unchanged `jpge.cpp` and `jpge.h` from
Espressif `esp32-camera` commit `f37e65608f709bd94846dee01d947f02ae07c0b0`:
https://github.com/espressif/esp32-camera/tree/f37e65608f709bd94846dee01d947f02ae07c0b0/conversions
The original Rich Geldreich public-domain notices and upstream Apache-2.0 root
license are retained in the component. Fixed URLs and SHA-256 are recorded in
`firmware/components/tab5_jpeg/vendor/SOURCE.json` within the source patch.

TAB5 .254 源码补丁仅引入上述固定官方来源的两个编码文件，保留原作者声明、上游许可及哈希；
本地有界输出与逐行 RGB565 转换封装独立维护，没有迁入其他项目的相机驱动或历史。


## TAB5 .279 corresponding-source archive

The full project under `docs/development/tab5-279-source/source/` preserves its
own `THIRD_PARTY_NOTICES.md`, component licenses, font OFL texts, dictionary
license and service-mark provenance. The managed dependency overrides include
matching upstream license/checksum metadata; SDK patches retain ESP-IDF and
NimBLE licensing. All binary inputs are unchanged from the previously published
.234 source archive, including the existing Espressif IPA library. This archive
does not relicense third-party code, fonts, images or trademarks.

TAB5 .279 完整源码保留各组件、字体、词库及服务标识的原始来源与许可。
依赖修改及 SDK 补丁另附许可记录；未将第三方内容重新许可为项目 MIT。


## TAB5 Gemini service identifier (unreleased candidate)

Gemini is a trademark of Google LLC. The official Gemini product icon is from
[Google's product index](https://about.google/products/) ([original PNG](https://www.gstatic.com/marketing-cms/assets/images/a4/97/92c1ec494d129f3fb8d7caa91584/gemini-update.png),
300×300 RGBA, SHA-256 `55ff4f4a4f449731d37f3071511545a678f101e560d1d65ac18372403bbc6c5a`).
It is resized proportionately to a centered 36×36 transparent canvas and encoded
for LVGL, without redrawing, recoloring, or stretching. The maintainer directed
this limited compatibility-identification use in the TAB5 model picker, overview
card, and read-only session switch. The mark and image remain the property of
Google LLC, outside AI-bot's MIT license; no affiliation, endorsement, or
independently verified Google approval is claimed. See Google's
[product icon guidance](https://partnermarketinghub.withgoogle.com/brands/google/branding-guidelines/how-to-show-googles-brand/#product-icons)
and [product compatibility guidance](https://partnermarketinghub.withgoogle.com/brands/google/use-cases/product-co-branding/).
Source and generated material hashes are recorded in `licenses/materials.json`
and the TAB5 overlay manifest. No installation or release of this candidate
has been authorized in this development task.

Gemini 标识及原图权利归 Google LLC。仅用于 TAB5 服务识别，保持原色、比例、
形状，缩放适配既有 36×36 图标，不纳入本项目 MIT，未声称官方批准或背书。

## MMKV Core (macOS microphone settings interoperability)

The macOS bridge links Tencent/MMKV Core 2.4.3 from upstream commit
`007a393cd5e255e9aa68d6648f7179159bdf0f9d`, pinned in `mac-app/Package.resolved`.
Source: https://github.com/Tencent/MMKV/tree/007a393cd5e255e9aa68d6648f7179159bdf0f9d
License: BSD-3-Clause, with bundled upstream third-party notices (including OpenSSL).
The complete upstream license is retained at `mac-app/ThirdParty/MMKV-LICENSE.txt`
and included in app bundles as `Contents/Resources/licenses/MMKV/LICENSE.txt`.
`MacDoubaoStore` is this project's independently implemented Objective-C++ adapter;
no Doubao implementation or private framework is included. The version-checked
local settings integration is not a documented vendor RPC.

macOS 桥接使用上述固定上游版本的 MMKV Core，执行麦克风设置的跨进程锁与编码。
完整上游许可及第三方声明随应用分发；适配层为本项目独立实现，不包含豆包源码或私有框架。
该功能是限定版本的本地设置互操作，不宣称为供应商公开 RPC。

## Roboto Mono — SIL Open Font License 1.1

Copyright 2015 The Roboto Mono Project Authors (https://github.com/googlefonts/robotomono)

This Font Software is licensed under the SIL Open Font License, Version 1.1.
This license is copied below, and is also available with a FAQ at:
https://openfontlicense.org


-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.

## SwiftTerm (macOS terminal input verification)

The macOS bridge links SwiftTerm 1.10.1 to track the Claude CLI composer in
memory while relaying the interactive session to the user's terminal.
Source: https://github.com/migueldeicaza/SwiftTerm/tree/5c83a9d214e7354697624c11deb4e488bdcfabad

The upstream MIT license and copyright notices are retained at
`mac-app/ThirdParty/SwiftTerm-LICENSE.txt` and included in the macOS app bundle
at `Contents/Resources/licenses/SwiftTerm/LICENSE.txt`.
