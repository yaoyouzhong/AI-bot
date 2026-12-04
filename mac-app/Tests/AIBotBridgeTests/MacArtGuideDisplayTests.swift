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

    func testOriginalLayoutAndChapterIndependence() {
        let poem = "橋畔垂楊下碧溪。君家元在北橋西。來時不似人間世。日暖花香山鳥啼。"
        let lines = "橋畔垂楊下碧溪。\n君家元在北橋西。\n來時不似人間世。\n日暖花香山鳥啼。"
        XCTAssertEqual(MacArtGuideDisplay.original("书七言绝句", poem, "释文。"), lines + "\n\n释文。")
        XCTAssertEqual(MacArtGuideDisplay.originalBody("书札", poem), poem)
        XCTAssertEqual(MacArtGuideDisplay.originalBody("对联", "永夜閒階臥桂影\r\n清晨簾幕卷輕霜"), "永夜閒階臥桂影\n清晨簾幕卷輕霜")
        XCTAssertEqual(MacArtGuideDisplay.originalBody("行书七言联", "雪下蓬莱三岛隔，涛翻沧海万鱼飞。"), "雪下蓬莱三岛隔，\n涛翻沧海万鱼飞。")
        XCTAssertEqual(MacArtGuideDisplay.originalBody("诗", poem + "某某署"), poem + "某某署")
        let unpunctuated = String(repeating:"文",count:2400)
        XCTAssertEqual(MacArtGuideDisplay.originalBody("书札", unpunctuated), unpunctuated)
        let sentence = String(repeating:"山水清幽古木苍松",count:3) + "。"
        let long = String(repeating:sentence,count:12)
        let block = String(repeating:sentence,count:4)
        XCTAssertEqual(MacArtGuideDisplay.originalBody("序", long), [block,block,block].joined(separator:"\n\n"))
        XCTAssertEqual(MacArtGuideDisplay.originalBody("序", long + "（原注）"), long + "（原注）")
        XCTAssertEqual(MacArtGuideDisplay.originalBody("书札", long), long)
        XCTAssertEqual(MacArtGuideDisplay.original("作品",nil,"未核实的说明"),"此作品暂无已核实原文。")
    }
}
