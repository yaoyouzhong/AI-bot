import AppKit
import XCTest
@testable import AIBotBridge

final class MacArtGuideDisplayTests: XCTestCase {
    func testLiteralCompleteSummaryOnly() {
        let brief = "文徵明八十三岁在停云馆以小楷写《离骚》《九歌》。长卷中细小字形连续而清整，体现长期技法积累和持续专注。"
        let overview = brief + "\n\n年代：明代 1552年"
        XCTAssertEqual(MacArtGuideDisplay.introduction(brief, overview), overview)
        XCTAssertEqual(MacArtGuideDisplay.introduction("简介。", "简介。独有后缀。"), "简介。独有后缀。")
        XCTAssertEqual(MacArtGuideDisplay.introduction("art", "artifact"), "art\n\nartifact")
        XCTAssertEqual(MacArtGuideDisplay.introduction("相似文字。", "不同的相似文字。"), "相似文字。\n\n不同的相似文字。")
        XCTAssertEqual(MacArtGuideDisplay.introduction("相同。", "前文。相同。"), "相同。\n\n前文。相同。")
        XCTAssertEqual(MacArtGuideDisplay.introduction(" ", "唯一介绍"), "唯一介绍")
        XCTAssertEqual(MacArtGuideDisplay.introduction("简介", nil), "简介")
        XCTAssertEqual(MacArtGuideDisplay.introduction(nil, " "), "此图库尚未提供作品简介。")
    }
    func testPageChaptersPreserveIndependentTextAndLicense() {
        let work = MacTab5Artwork(id:"fixture", category:"calligraphy", title:"作品", author:"作者",
            source:"https://example.invalid", license:"测试许可", frames:["a.jpg"], workId:"fixture", portraitFrames:["a.jpg"])
        let guide = ["brief":"简介。", "overview":"简介。独有背景。\n\n年代：明代", "looking":"独立欣赏提示。", "transcription":"原文", "explanation":"释文"]
        let page = MacGalleryPage(work:work, frame:0, image:NSImage(size:NSSize(width:1280,height:720)), hd:false, guide:guide)
        XCTAssertEqual(page.chapters, ["简介。独有背景。\n\n年代：明代\n\n许可：测试许可", "独立欣赏提示。", "原文\n\n释文"])
        XCTAssertEqual(page.guide["brief"] as? String, guide["brief"])
        XCTAssertEqual(page.guide["overview"] as? String, guide["overview"])
    }
}
