import AppKit
import Foundation

enum MacDeviceAscii {
    private struct Glyph { let width: Int;let bits: [UInt8] }
    private struct Face { let height: Int;let glyphs: [Glyph] }
    private static let fonts: [Int:Face] = {
        guard let url=MacAppResources.bundle.url(forResource:"DeviceDisplayAscii",withExtension:"json"),
              let bytes=try? Data(contentsOf:url),let root=try? JSONSerialization.jsonObject(with:bytes) as? [String:Any],
              let tables=root["fonts"] as? [String:[String:Any]] else { preconditionFailure("Device ASCII font missing") }
        var result: [Int:Face]=[:]
        for (key,value) in tables {
            guard let id=Int(key),let height=value["height"] as? Int,let glyphs=value["glyphs"] as? [[String:Any]] else { preconditionFailure("Device ASCII font invalid") }
            result[id]=Face(height:height,glyphs:glyphs.map { glyph in
                let hex=Array((glyph["bits"] as! String).utf8);var bytes: [UInt8]=[]
                for index in stride(from:0,to:hex.count,by:2) { bytes.append(UInt8(String(decoding:hex[index..<(index+2)],as:UTF8.self),radix:16)!) }
                return Glyph(width:glyph["w"] as! Int,bits:bytes)
            })
        }
        return result
    }()
    static func width(_ text: String,_ font: Int) -> Int { text.unicodeScalars.reduce(0) { $0+fonts[font]!.glyphs[Int((32...126).contains($1.value) ? $1.value:63)-32].width } }
    static func raster(_ text: String,_ font: Int,_ color: UInt16) -> [UInt16] {
        let face=fonts[font]!,width=width(text,font);var pixels=Array(repeating:UInt16(0),count:width*face.height),left=0
        for scalar in text.unicodeScalars {
            let glyph=face.glyphs[Int((32...126).contains(scalar.value) ? scalar.value:63)-32]
            for y in 0..<face.height { for x in 0..<glyph.width { let bit=y*glyph.width+x;if glyph.bits[bit/8] & (1 << (bit%8)) != 0 { pixels[y*width+left+x]=color } } }
            left+=glyph.width
        }
        return pixels
    }
    static func text(_ text: String,_ x: Int,_ y: Int,_ font: Int,_ color: UInt16=0xC618) {
        let pixels=raster(text,font,color),w=width(text,font)
        guard w>0 else { return }
        NSGraphicsContext.saveGraphicsState();defer{NSGraphicsContext.restoreGraphicsState()};NSGraphicsContext.current?.shouldAntialias=false
        NSColor(srgbRed:CGFloat((color>>11)&31)/31,green:CGFloat((color>>5)&63)/63,blue:CGFloat(color&31)/31,alpha:1).setFill()
        for row in 0..<fonts[font]!.height { for col in 0..<w where pixels[row*w+col] != 0 { NSRect(x:CGFloat(x+col),y:CGFloat(y+row),width:1,height:1).fill() } }
    }
    static func condition(_ code: Int) -> String {
        switch code {
        case 0:return "Clear";case 1:return "Mostly clear";case 2:return "Partly cloudy";case 3:return "Overcast";case 45,48:return "Fog"
        case 51,53,55:return "Drizzle";case 56,57:return "Freezing drizzle";case 61,63,65:return "Rain";case 66,67:return "Freezing rain"
        case 71,73,75,77:return "Snow";case 80,81,82:return "Rain showers";case 85,86:return "Snow showers";case 95,96,99:return "Thunderstorm";default:return "Unknown"
        }
    }
    static func weekday(_ day: Int) -> String { ["Sun","Mon","Tue","Wed","Thu","Fri","Sat"][day] }
}
