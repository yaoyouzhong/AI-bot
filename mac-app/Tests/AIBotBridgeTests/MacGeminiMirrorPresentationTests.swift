import XCTest
@testable import AIBotBridge

final class MacGeminiMirrorPresentationTests: XCTestCase {
    private let epoch:Int64=1796774400
    private func window(_ seconds:Int, percent:Double?=nil,count:Double?=nil,reset:Int?=nil,disabled:Bool?=nil)->AntigravityQuotaWindow {
        .init(durationSeconds:seconds,remainingPercent:percent,remainingCount:count,
              resetAt:reset.map { Date(timeIntervalSince1970:Double(epoch)+Double($0)) },disabled:disabled)
    }
    private func group(_ windows:[AntigravityQuotaWindow],id:String="gemini")->AntigravityQuotaGroup {
        .init(id:id,name:id,windows:windows)
    }
    private func sample(_ groups:[AntigravityQuotaGroup],status:String="ok",stale:Bool=false,source:String="agy_usage")->AntigravityQuotaSnapshot {
        .init(source:source,status:status,updatedAt:Date(timeIntervalSince1970:Double(epoch)),stale:stale,groups:groups)
    }
    func testGeminiWindowsUseTheirOwnRealValuesAndReset() {
        let five=window(18000,percent:94.679,reset:61),weekly=window(604800,percent:98.67,reset:3*86400+4*3600)
        let quota=sample([group([window(18000,percent:99)],id:"claude_gpt"),group([weekly,five])])
        for english in [true,false] {
            let page=MacGeminiMirrorPresentation(quota,english:english)
            XCTAssertEqual(page.status,"");XCTAssertFalse(page.cached)
            XCTAssertEqual(page.five.amount,"95%");XCTAssertEqual(page.weekly.amount,"99%")
            XCTAssertEqual(page.ringPixels,12);XCTAssertEqual(page.five.pixels(186),176)
            XCTAssertEqual(page.weekly.pixels(186),183)
            XCTAssertEqual(page.five.countdown(epoch),"2m");XCTAssertEqual(page.weekly.countdown(epoch),"3d 4h")
            XCTAssertEqual(page.five.countdown(epoch+61),"0m")
        }
    }
    func testWeeklyPerimeterHasNoFiveHourFallback() {
        let cases:[(Double?,Int)]=[(100,0),(95,46),(5,881),(0,928),(nil,0),(92.5,69)]
        for (weekly,span) in cases {
            for stale in [false,true] {
                let rows=[window(18000,percent:92.497),window(604800,percent:weekly)]
                let page=MacGeminiMirrorPresentation(sample([group(rows)],stale:stale),english:true)
                XCTAssertEqual(page.ringPixels,span)
                XCTAssertEqual(page.five.amount,"92%")
                if weekly==92.5 { XCTAssertEqual(page.weekly.amount,"93%") }
            }
        }
    }
    func testTrueZeroCountsDisabledAndUnusableDataAreDistinct() {
        let zero=MacGeminiMirrorPresentation(sample([group([window(18000,percent:0,reset:3600)])]),english:true)
        XCTAssertEqual(zero.five.amount,"0%");XCTAssertEqual(zero.ringPixels,0)
        XCTAssertTrue(zero.five.hasValue);XCTAssertEqual(zero.five.countdown(epoch),"1h 0m")
        XCTAssertEqual(zero.weekly.amount,"--");XCTAssertEqual(zero.weekly.countdown(epoch),"--")
        let count=MacGeminiMirrorPresentation(sample([group([window(18000,count:17,reset:1),window(604800,percent:92,reset:1,disabled:true)])]),english:true)
        XCTAssertEqual(count.five.amount,"17#");XCTAssertEqual(count.ringPixels,0)
        XCTAssertEqual(count.five.countdown(epoch),"1m")
        XCTAssertEqual(count.weekly.amount,"Off");XCTAssertEqual(count.weekly.pixels(186),0);XCTAssertEqual(count.weekly.countdown(epoch),"--")
        let invalid=MacGeminiMirrorPresentation(sample([group([window(18000,percent:80,count:2,reset:1),window(604800,percent:Double.infinity)])]),english:true)
        XCTAssertEqual(invalid.five.amount,"--");XCTAssertEqual(invalid.five.countdown(epoch),"--")
        XCTAssertEqual(invalid.weekly.amount,"--");XCTAssertEqual(invalid.status,"")
        let other=MacGeminiMirrorPresentation(sample([group([window(18000,percent:90)],id:"gemini_argon")]),english:true)
        XCTAssertEqual(other.five.amount,"--");XCTAssertEqual(other.status,"")
    }
    func testOnlyGeminiCacheAndSupportedStatusAreShown() {
        let gemini=group([window(18000,percent:12,reset:1)])
        for english in [true,false] {
            let stale=MacGeminiMirrorPresentation(sample([gemini],status:"unavailable",stale:true),english:english)
            XCTAssertTrue(stale.cached);XCTAssertEqual(stale.status,english ? "Cached":"缓存")
            let unavailable=MacGeminiMirrorPresentation(sample([gemini],status:"unavailable"),english:english)
            XCTAssertFalse(unavailable.cached);XCTAssertEqual(unavailable.status,english ? "Unavailable":"不可用")
            XCTAssertEqual(unavailable.five.amount,"--")
            let other=MacGeminiMirrorPresentation(sample([group([window(18000,percent:90)],id:"claude_gpt")],status:"unavailable",stale:true),english:english)
            XCTAssertFalse(other.cached);XCTAssertEqual(other.status,english ? "Unavailable":"不可用")
            let unknown=MacGeminiMirrorPresentation(sample([gemini],source:"different"),english:english)
            XCTAssertEqual(unknown.status,"");XCTAssertEqual(unknown.five.amount,"--")
            let duplicate=MacGeminiMirrorPresentation(sample([gemini,gemini]),english:english)
            XCTAssertEqual(duplicate.five.amount,"--")
            let excessive=MacGeminiMirrorPresentation(sample([gemini,gemini,gemini,gemini]),english:english)
            XCTAssertEqual(excessive.status,english ? "Format?":"格式不可用");XCTAssertEqual(excessive.five.amount,"--")
        }
    }
}
