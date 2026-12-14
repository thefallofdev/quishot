import CoreImage
import CoreGraphics

// Same seven ribbons and corner treatment as the Windows demo backdrop.
// Bake the shadow and transparent aperture once for the entire recording.
enum DemoMatte {
    static func make(width: Int, height: Int, pad: CGFloat, space: CGColorSpace) -> CIImage? {
        guard let c = CGContext(data:nil,width:width,height:height,bitsPerComponent:8,bytesPerRow:width*4,
            space:space,bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        let w = CGFloat(width), h = CGFloat(height)
        c.saveGState()
        c.translateBy(x:0,y:h)
        c.scaleBy(x:w/960,y:-h/600)
        func fill(_ angle: CGFloat, _ stops: [Int]) {
            let colors = stops.map { rgb in
                CGColor(red:CGFloat((rgb>>16)&255)/255,green:CGFloat((rgb>>8)&255)/255,
                        blue:CGFloat(rgb&255)/255,alpha:1)
            }
            guard let ramp = CGGradient(colorsSpace:space,colors:colors as CFArray,locations:nil) else { return }
            c.saveGState()
            c.closePath()
            c.clip()
            let dx = 480*cos(angle), dy = 300*sin(angle)
            c.drawLinearGradient(ramp,start:CGPoint(x:480-dx,y:300-dy),end:CGPoint(x:480+dx,y:300+dy),
                options:[.drawsBeforeStartLocation,.drawsAfterEndLocation])
            c.restoreGState()
        }
        c.addRect(CGRect(x:0,y:0,width:960,height:600))
        fill(0.45,[0xBBB3FC,0xF2D6E2,0xFFD4BB])
        c.beginPath()
        c.move(to:CGPoint(x:-2,y:0))
        c.addLine(to:CGPoint(x:962,y:0))
        c.addLine(to:CGPoint(x:962,y:48))
        c.addCurve(to:CGPoint(x:314,y:488),control1:CGPoint(x:676,y:23),control2:CGPoint(x:606,y:472))
        c.addCurve(to:CGPoint(x:-2,y:273),control1:CGPoint(x:142,y:499),control2:CGPoint(x:31,y:335))
        fill(0.13,[0x9584E6,0xCAB7F0,0xFAD1CE,0xFFBC9C])
        c.beginPath()
        c.move(to:CGPoint(x:-2,y:0))
        c.addLine(to:CGPoint(x:745,y:0))
        c.addCurve(to:CGPoint(x:228,y:423),control1:CGPoint(x:506,y:60),control2:CGPoint(x:512,y:434))
        c.addCurve(to:CGPoint(x:-2,y:247),control1:CGPoint(x:88,y:415),control2:CGPoint(x:51,y:330))
        fill(0.76,[0xB7A6FC,0xD6B4DE,0xF7CCDB,0xFFF0D6])
        c.beginPath()
        c.move(to:CGPoint(x:-2,y:0))
        c.addLine(to:CGPoint(x:565,y:0))
        c.addCurve(to:CGPoint(x:230,y:278),control1:CGPoint(x:442,y:82),control2:CGPoint(x:417,y:248))
        c.addCurve(to:CGPoint(x:-2,y:213),control1:CGPoint(x:113,y:299),control2:CGPoint(x:44,y:265))
        fill(1.05,[0xE7DAFF,0xF9D8D5,0xFFCAA7])
        c.beginPath()
        c.move(to:CGPoint(x:-2,y:301))
        c.addCurve(to:CGPoint(x:516,y:414),control1:CGPoint(x:116,y:494),control2:CGPoint(x:289,y:549))
        c.addCurve(to:CGPoint(x:962,y:78),control1:CGPoint(x:677,y:318),control2:CGPoint(x:773,y:79))
        c.addLine(to:CGPoint(x:962,y:602))
        c.addLine(to:CGPoint(x:-2,y:602))
        fill(0.9,[0x877CD2,0xB29FE5,0xF5C4D1,0xFB926F])
        c.beginPath()
        c.move(to:CGPoint(x:-2,y:429))
        c.addCurve(to:CGPoint(x:761,y:299),control1:CGPoint(x:236,y:664),control2:CGPoint(x:610,y:474))
        c.addCurve(to:CGPoint(x:962,y:147),control1:CGPoint(x:848,y:198),control2:CGPoint(x:893,y:156))
        c.addLine(to:CGPoint(x:962,y:602))
        c.addLine(to:CGPoint(x:-2,y:602))
        fill(0.68,[0x6858B1,0x8476D4,0xD5AADC,0xFFBAA2])
        c.beginPath()
        c.move(to:CGPoint(x:244,y:602))
        c.addCurve(to:CGPoint(x:962,y:282),control1:CGPoint(x:625,y:570),control2:CGPoint(x:749,y:374))
        c.addLine(to:CGPoint(x:962,y:602))
        fill(0.91,[0x6357AB,0x7465C8,0xB095E8,0xFFD6CD])
        c.beginPath()
        c.move(to:CGPoint(x:590,y:602))
        c.addCurve(to:CGPoint(x:962,y:424),control1:CGPoint(x:674,y:552),control2:CGPoint(x:840,y:444))
        c.addLine(to:CGPoint(x:962,y:602))
        fill(0.64,[0x5F50A4,0x7265CF,0x9B8FEB])
        c.restoreGState()
        let rect = CGRect(x:pad,y:pad,width:w-2*pad,height:h-2*pad)
        let radius = min(26,max(6,min(rect.width,rect.height)*0.018))
        let aperture = CGPath(roundedRect:rect,cornerWidth:radius,cornerHeight:radius,transform:nil)
        c.saveGState()
        c.setShadow(offset:CGSize(width:0,height:-pad*0.11),blur:pad*0.46,
                    color:CGColor(red:0.09,green:0.04,blue:0.21,alpha:0.52))
        c.addPath(aperture)
        c.fillPath()
        c.restoreGState()
        c.setStrokeColor(CGColor(gray:1,alpha:0.52))
        c.setLineWidth(2)
        c.addPath(aperture)
        c.strokePath()
        c.setBlendMode(.clear)
        c.addPath(aperture)
        c.fillPath()
        guard let image = c.makeImage() else { return nil }
        return CIImage(cgImage:image)
    }
}
