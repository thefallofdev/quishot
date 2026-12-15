import AppKit
import CoreImage
import AVFoundation
import ScreenCaptureKit

// Source coordinates and pointer positions are top-left desktop points. Core Image
// uses bottom-left image pixels. Map just once per display, at the compositor.
@available(macOS 15.0, *)
final class VideoSlice {
    let stream: SCStream
    let destination: CGRect
    var desktop: CGRect
    var pixels: CVPixelBuffer?
    init(_ stream: SCStream, _ desktop: CGRect, _ destination: CGRect) {
        self.stream = stream
        self.desktop = desktop
        self.destination = destination
    }
}

@available(macOS 15.0, *)
final class FrameMixer {
    let width: Int, height: Int
    let encoder: AVAssetWriter
    let picture: AVAssetWriterInput
    let audio: AVAssetWriterInput?
    private let adaptor: AVAssetWriterInputPixelBufferAdaptor
    private let context = CIContext(options: [.cacheIntermediates: false])
    private let space = CGColorSpace(name:CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB()
    private let base: CIImage
    private let matte: CIImage?
    private let pad: CGFloat, factor: CGFloat
    private let smooth: Bool
    private let windowID: UInt32
    // Only the explicit, isolated pattern check supplies a repeatable trajectory.
    // It exercises the same compositor without moving the user's real pointer.
    private let checkingMotion = CommandLine.arguments.contains("--check-effects")
    private var previous: CGPoint?
    private var lastSlice: VideoSlice?
    private var exit: (edge: CGPoint, start: Int)?
    private var icons: [Int: CIImage] = [:]
    private var tick = 0
    private var light = false
    private var latest: CVPixelBuffer?
    private var latestTime = CMTime.zero
    var started: CMTime?
    var slices: [VideoSlice] = []

    init(size: CGSize, window: UInt32, flags: Int32, mic: Bool, url: URL) throws {
        windowID = window
        smooth = flags & 2 != 0
        let margin = flags & 1 == 1 && window != 0 ? min(128,max(16,min(size.width,size.height)/8)).rounded() : 0
        let w = size.width+2*margin, h = size.height+2*margin
        factor = min(1,4096/w,2304/h)
        width = Int(w*factor) & ~1
        height = Int(h*factor) & ~1
        pad = (margin*factor).rounded()
        guard width > 0 && height > 0 else { throw CocoaError(.fileWriteUnknown) }
        let extent = CGRect(x:0,y:0,width:width,height:height)
        base = CIImage(color:.black).cropped(to:extent)
        matte = pad > 0 ? DemoMatte.make(width:width,height:height,pad:pad,space:space) : nil
        encoder = try AVAssetWriter(outputURL:url,fileType:.mp4)
        // The low two bits are the demo and smoothing switches. Calculate
        // bitrate from the final padded and scaled pixels, as on Windows.
        let multiplier = max(1, Int(flags >> 2))
        let bitrate = min(32_000_000, max(2_000_000, width * height * 4)) * multiplier
        picture = AVAssetWriterInput(mediaType:.video,outputSettings:[
            AVVideoCodecKey:AVVideoCodecType.h264, AVVideoWidthKey:width, AVVideoHeightKey:height,
            AVVideoColorPropertiesKey:[AVVideoColorPrimariesKey:AVVideoColorPrimaries_ITU_R_709_2,
                AVVideoTransferFunctionKey:AVVideoTransferFunction_ITU_R_709_2,
                AVVideoYCbCrMatrixKey:AVVideoYCbCrMatrix_ITU_R_709_2],
            AVVideoCompressionPropertiesKey:[AVVideoAverageBitRateKey:bitrate,
                AVVideoExpectedSourceFrameRateKey:30, AVVideoMaxKeyFrameIntervalKey:60, AVVideoAllowFrameReorderingKey:false]])
        picture.mediaTimeScale = 60000
        picture.expectsMediaDataInRealTime = true
        adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput:picture,sourcePixelBufferAttributes:[
            kCVPixelBufferPixelFormatTypeKey as String:kCVPixelFormatType_32BGRA,
            kCVPixelBufferWidthKey as String:width, kCVPixelBufferHeightKey as String:height,
            kCVPixelBufferIOSurfacePropertiesKey as String:[:] as [String:Any]])
        guard encoder.canAdd(picture) else { throw CocoaError(.fileWriteUnknown) }
        encoder.add(picture)
        if mic {
            let input = AVAssetWriterInput(mediaType:.audio,outputSettings:[
                AVFormatIDKey:kAudioFormatMPEG4AAC, AVSampleRateKey:48000,
                AVNumberOfChannelsKey:1, AVEncoderBitRateKey:96000])
            input.expectsMediaDataInRealTime = true
            guard encoder.canAdd(input) else { throw CocoaError(.fileWriteUnknown) }
            encoder.add(input)
            audio = input
        } else { audio = nil }
        guard encoder.startWriting() else { throw CocoaError(.fileWriteUnknown) }
    }

    private func place(_ rect: CGRect) -> CGRect {
        let left = (rect.minX*factor).rounded()+pad
        let bottom = CGFloat(height)-pad-(rect.maxY*factor).rounded()
        return CGRect(x:left,y:bottom,width:min(CGFloat(width)-pad,(rect.maxX*factor).rounded()+pad)-left,
            height:CGFloat(height)-pad-(rect.minY*factor).rounded()-bottom)
    }

    private func icon(_ down: Bool) -> CIImage? {
        let id = (light ? 1 : 0)+(down ? 2 : 0)
        if let cached = icons[id] { return cached }
        guard let c = CGContext(data:nil,width:112,height:112,bitsPerComponent:8,bytesPerRow:448,
                                space:space,bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        let white = CGColor(gray:1,alpha:1), black = CGColor(gray:0.08,alpha:1)
        let ring = CGRect(x:20,y:20,width:72,height:72)
        c.setStrokeColor(light ? white : black)
        c.setLineWidth(8)
        c.strokeEllipse(in:ring)
        c.setLineWidth(4)
        c.setStrokeColor(down ? CGColor(red:1,green:0.28,blue:0.26,alpha:1) : light ? black : white)
        c.strokeEllipse(in:ring)
        if down {
            c.setFillColor(CGColor(red:1,green:0.28,blue:0.26,alpha:0.35))
            c.fillEllipse(in:ring)
        }
        if smooth {
            c.move(to:CGPoint(x:56,y:56))
            for p in [CGPoint(x:57,y:22),CGPoint(x:65,y:30),CGPoint(x:71,y:16),CGPoint(x:78,y:19),
                      CGPoint(x:71,y:33),CGPoint(x:84,y:34)] { c.addLine(to:p) }
            c.closePath()
            c.setFillColor(black)
            c.setStrokeColor(white)
            c.setLineJoin(.round)
            c.setLineWidth(2.5)
            c.drawPath(using:.fillStroke)
        }
        guard let bitmap = c.makeImage() else { return nil }
        let result = CIImage(cgImage:bitmap)
        icons[id] = result
        return result
    }

    private func pointer() -> CIImage? {
        guard var mouse = CGEvent(source:nil)?.location else { return nil }
        if windowID != 0 && tick % 3 == 0,
           let windows = CGWindowListCopyWindowInfo(.optionIncludingWindow,windowID) as? [[String:Any]],
           let raw = windows.first?[kCGWindowBounds as String] as? NSDictionary,
           let bounds = CGRect(dictionaryRepresentation:raw) { slices[0].desktop = bounds }
        if checkingMotion, let bounds = slices.first?.desktop {
            mouse = CGPoint(x:bounds.minX + bounds.width*(0.5+0.25*tanh((Double(tick)-48)/28)),
                            y:bounds.minY + bounds.height*0.28)
        }
        let current = slices.first(where:{ $0.desktop.contains(mouse) })
        guard let slice = current ?? lastSlice else { return nil }
        let rect = place(slice.destination)
        let down = current != nil && ((checkingMotion && tick % 45 < 9) ||
            CGEventSource.buttonState(.combinedSessionState,button:.left) ||
            CGEventSource.buttonState(.combinedSessionState,button:.right))
        var p = CGPoint(x:rect.minX+(mouse.x-slice.desktop.minX)/slice.desktop.width*rect.width,
                        y:rect.maxY-(mouse.y-slice.desktop.minY)/slice.desktop.height*rect.height)
        if current == nil {
            // Finish a smoothed exit at the first crossed edge. Freeze the
            // destination so motion outside the selection cannot move the icon.
            guard smooth, let old = previous else { return nil }
            if exit == nil {
                let dx = p.x - old.x, dy = p.y - old.y
                var t: CGFloat = 1
                if dx != 0 { t = min(t, ((dx > 0 ? rect.maxX - 1 : rect.minX) - old.x) / dx) }
                if dy != 0 { t = min(t, ((dy > 0 ? rect.maxY : rect.minY + 1) - old.y) / dy) }
                exit = (CGPoint(x:old.x + dx * max(0,t), y:old.y + dy * max(0,t)), tick)
            }
            guard let ending = exit, tick - ending.start < 6 else {
                previous = nil
                lastSlice = nil
                exit = nil
                return nil
            }
            let t = min(1, CGFloat(tick - ending.start + 1) / 5)
            let rate = t * t * (3 - 2 * t)
            p = CGPoint(x:old.x + (ending.edge.x - old.x) * rate, y:old.y + (ending.edge.y - old.y) * rate)
        } else if smooth {
            if exit == nil, let old = previous, hypot(old.x-p.x,old.y-p.y)<CGFloat(width)*0.5 {
                let rate = down ? 0.8 : 0.45
                p = CGPoint(x:old.x+(p.x-old.x)*rate, y:old.y+(p.y-old.y)*rate)
            }
            exit = nil
            previous = p
            lastSlice = slice
        }
        if tick % 3 == 0, let src = slice.pixels, CVPixelBufferLockBaseAddress(src,.readOnly) == kCVReturnSuccess {
            defer { CVPixelBufferUnlockBaseAddress(src,.readOnly) }
            if let raw = CVPixelBufferGetBaseAddress(src) {
                let w = CVPixelBufferGetWidth(src), h = CVPixelBufferGetHeight(src)
                let x = min(w-1,max(0,Int((p.x-rect.minX)/rect.width*CGFloat(w))))
                let y = min(h-1,max(0,Int((rect.maxY-p.y)/rect.height*CGFloat(h))))
                let c = raw.advanced(by:y*CVPixelBufferGetBytesPerRow(src)+4*x).assumingMemoryBound(to:UInt8.self)
                light = Int(c[0])+Int(c[1])*6+Int(c[2])*3 > 1360
            }
        }
        let scale = max(0.41,min(1.4,rect.width/slice.desktop.width*0.55))
        return icon(down)?.transformed(by:CGAffineTransform(a:scale,b:0,c:0,d:scale,tx:p.x-56*scale,ty:p.y-56*scale))
    }

    // Use the host clock for both audio and video. A separate clocked draw
    // keeps pointer animation running even when a window has no screen damage.
    func draw() throws {
        guard encoder.status == .writing else { throw CocoaError(.fileWriteUnknown) }
        guard !slices.isEmpty, slices.allSatisfy({ $0.pixels != nil }), picture.isReadyForMoreMediaData else { return }
        let now = CMClockGetTime(CMClockGetHostTimeClock())
        if started == nil { encoder.startSession(atSourceTime:now); started = now }
        guard let pool = adaptor.pixelBufferPool else { throw CocoaError(.fileWriteUnknown) }
        var raw: CVPixelBuffer?
        guard CVPixelBufferPoolCreatePixelBuffer(nil,pool,&raw) == kCVReturnSuccess, let buffer = raw else { return }
        var frame = base
        for part in slices {
            guard let pixels = part.pixels else { return }
            let input = CIImage(cvPixelBuffer:pixels)
            let target = place(part.destination)
            let source = input.transformed(by:CGAffineTransform(a:target.width/input.extent.width,b:0,c:0,
                d:target.height/input.extent.height,tx:target.minX,ty:target.minY)).cropped(to:target)
            frame = source.composited(over:frame)
        }
        if let cursor = pointer() { frame = cursor.composited(over:frame) }
        if let matte { frame = matte.composited(over:frame) }
        context.render(frame,to:buffer,bounds:base.extent,colorSpace:space)
        guard adaptor.append(buffer,withPresentationTime:now) else { throw CocoaError(.fileWriteUnknown) }
        if let started { latestTime = CMTimeSubtract(now,started) }
        latest = buffer
        tick += 1
    }

    func mark() -> Data? {
        guard let latest else { return nil }
        guard let png = context.pngRepresentation(of:CIImage(cvPixelBuffer:latest),format:.RGBA8,colorSpace:space) else { return nil }
        // Return the exact PTS of this encoded frame with its PNG. A stopwatch
        // started by the UI can lag the first frame by the encoder warmup time.
        var ticks = CMTimeConvertScale(latestTime,timescale:10_000_000,method:.roundTowardZero).value.littleEndian
        var packet = withUnsafeBytes(of:&ticks) { Data($0) }
        packet.append(png)
        return packet
    }

    func appendSound(_ sample: CMSampleBuffer) throws -> Double {
        guard let audio, let start = started, sample.presentationTimeStamp >= start, audio.isReadyForMoreMediaData else { return 0 }
        guard audio.append(sample) else { throw CocoaError(.fileWriteUnknown) }
        guard let format = sample.formatDescription,
              let spec = CMAudioFormatDescriptionGetStreamBasicDescription(format)?.pointee else { return 0 }
        var peak = 0.0
        try sample.withAudioBufferList { list, _ in
            for buf in list {
                guard let bytes = buf.mData else { continue }
                if spec.mFormatFlags & kAudioFormatFlagIsFloat != 0 && spec.mBitsPerChannel == 32 {
                    let values = bytes.assumingMemoryBound(to:Float.self)
                    for i in 0..<(Int(buf.mDataByteSize)/4) { peak = max(peak,abs(Double(values[i]))) }
                } else if spec.mBitsPerChannel == 16 {
                    let values = bytes.assumingMemoryBound(to:Int16.self)
                    for i in 0..<(Int(buf.mDataByteSize)/2) { peak = max(peak,abs(Double(values[i]))/32768) }
                }
            }
        }
        return min(peak,1)
    }
}
