import AppKit
import AVFoundation
import CoreImage
import ScreenCaptureKit

public typealias MovieEvent = @convention(c) (Int32, Int32, Int32, Int32) -> Void

// ScreenCaptureKit delivers independent display or window samples. Serialize
// their composition, microphone samples, marks and encoder finalization.
@available(macOS 15.0, *)
// Only the main queue manages current, streams and stopping. All mutable
// encoder state (including the timer) is confined to the frames queue.
private final class Movie: NSObject, SCStreamDelegate, SCStreamOutput, @unchecked Sendable {
    static var current: Movie?
    let token: Int32, report: MovieEvent
    private let frames = DispatchQueue(label:"Quishot.video",qos:.userInitiated)
    private var streams: [SCStream] = []
    private var stopping = false
    private var mixer: FrameMixer?
    private var timer: DispatchSourceTimer?
    private var started = false
    private var peak: Double = 0
    private var levelTicks = 0

    init(_ token: Int32, _ report: @escaping MovieEvent) {
        self.token = token
        self.report = report
    }

    @MainActor func start(_ window: UInt32, _ pid: Int32, _ rect: CGRect, _ microphone: Bool, _ input: String?,
                         _ flags: Int32, _ layout: [[Int]], _ url: URL) async {
        do {
            if microphone {
                guard await AVCaptureDevice.requestAccess(for:.audio),
                      (input.map { AVCaptureDevice(uniqueID:$0)?.isConnected == true } ??
                       (AVCaptureDevice.default(for:.audio) != nil)) else { finish(4); return }
            }
            guard !stopping else { return }
            // The panel is hidden while the source is chosen. Include offscreen
            // owners so the exclusion survives showing the controls again.
            let content = try await SCShareableContent.excludingDesktopWindows(false,onScreenWindowsOnly:window != 0)
            guard !stopping else { return }
            let own = content.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
            guard window != 0 || !own.isEmpty else { finish(8); return }
            var parts: [VideoSlice] = []
            var size = rect.size
            let tiles = window == 0 ? layout : [[]]
            guard !tiles.isEmpty else { finish(3); return }
            for tile in tiles {
                let config = SCStreamConfiguration()
                let filter: SCContentFilter
                let bounds: CGRect
                let dest: CGRect
                if window != 0 {
                    guard let item = content.windows.first(where: {
                        $0.windowID == window && $0.owningApplication?.processID == pid
                    }) else { finish(3); return }
                    filter = SCContentFilter(desktopIndependentWindow:item)
                    config.ignoreShadowsSingleWindow = true
                    let scale = CGFloat(filter.pointPixelScale)
                    size = CGSize(width:(filter.contentRect.width*scale).rounded(),height:(filter.contentRect.height*scale).rounded())
                    bounds = item.frame
                    dest = CGRect(origin:.zero,size:size)
                    config.width = Int(size.width)
                    config.height = Int(size.height)
                } else {
                    guard tile.count == 9, let display = content.displays.first(where:{ Int($0.displayID) == tile[0] })
                        else { finish(3); return }
                    filter = SCContentFilter(display:display,excludingApplications:own,exceptingWindows:[])
                    let scale = CGFloat(filter.pointPixelScale)
                    let crop = CGRect(x:CGFloat(tile[1])/scale,y:CGFloat(tile[2])/scale,
                                      width:CGFloat(tile[3])/scale,height:CGFloat(tile[4])/scale)
                    config.sourceRect = crop
                    config.width = tile[3]
                    config.height = tile[4]
                    let displayBounds = CGDisplayBounds(display.displayID)
                    bounds = crop.offsetBy(dx:displayBounds.minX,dy:displayBounds.minY)
                    dest = layout.count == 1 ? CGRect(origin:.zero,size:size) :
                        CGRect(x:tile[5],y:tile[6],width:tile[7],height:tile[8])
                }
                config.minimumFrameInterval = CMTime(value:1,timescale:30)
                config.colorSpaceName = CGColorSpace.sRGB
                config.pixelFormat = kCVPixelFormatType_32BGRA
                config.showsCursor = flags & 2 == 0
                config.capturesAudio = false
                config.captureMicrophone = microphone && parts.isEmpty
                if config.captureMicrophone, let input { config.microphoneCaptureDeviceID = input }
                let source = SCStream(filter:filter,configuration:config,delegate:self)
                try source.addStreamOutput(self,type:.screen,sampleHandlerQueue:frames)
                if config.captureMicrophone { try source.addStreamOutput(self,type:.microphone,sampleHandlerQueue:frames) }
                parts.append(VideoSlice(source,bounds,dest))
            }
            let compositor = try FrameMixer(size:size,window:window,flags:flags,mic:microphone,url:url)
            compositor.slices = parts
            frames.sync { mixer = compositor }
            for part in parts {
                if stopping { return }
                streams.append(part.stream)
                try await part.stream.startCapture()
            }
            if stopping { return }
            frames.async { [self] in
                guard mixer != nil else { return }
                let clock = DispatchSource.makeTimerSource(queue:frames)
                clock.schedule(deadline:.now(),repeating:.nanoseconds(33_333_333),leeway:.milliseconds(2))
                clock.setEventHandler { [weak self] in autoreleasepool { self?.draw() } }
                timer = clock
                clock.resume()
            }
        } catch { stop(CGPreflightScreenCaptureAccess() ? 2 : 5) }
    }

    private func draw() {
        guard let mixer else { return }
        do {
            try mixer.draw()
            if !started && mixer.started != nil {
                started = true
                report(token,0,Int32(mixer.width),Int32(mixer.height))
            }
            if mixer.audio != nil {
                levelTicks += 1
                if levelTicks == 6 {
                    report(token,7,Int32(peak*100000),0)
                    peak = 0
                    levelTicks = 0
                }
            }
        } catch { DispatchQueue.main.async { self.stop(2) } }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        guard let mixer, sample.isValid else { return }
        if type == .microphone {
            do { peak = max(peak,try mixer.appendSound(sample)) }
            catch { DispatchQueue.main.async { self.stop(2) } }
            return
        }
        guard type == .screen,
              let fields = CMSampleBufferGetSampleAttachmentsArray(sample,createIfNecessary:false) as? [[SCStreamFrameInfo:Any]],
              let status = fields.first?[.status] as? Int, status == SCFrameStatus.complete.rawValue,
              let pixels = sample.imageBuffer else { return }
        mixer.slices.first(where:{ $0.stream === stream })?.pixels = pixels
    }

    func mark(_ context: Int, _ receive: @escaping Receive) {
        frames.async { [self] in
            guard let data = mixer?.mark() else { receive(context,nil,0,6); return }
            data.withUnsafeBytes { receive(context,$0.baseAddress,Int32(data.count),0) }
        }
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        DispatchQueue.main.async { self.stop(2) }
    }

    func stop(_ code: Int32 = 1) {
        guard !stopping else { return }
        stopping = true
        for stream in streams { stream.stopCapture { _ in } }
        streams.removeAll()
        frames.async { [self] in
            timer?.cancel()
            timer = nil
            guard let stage = mixer else { DispatchQueue.main.async { self.finish(code) }; return }
            mixer = nil
            guard started && stage.encoder.status == .writing else {
                if stage.encoder.status == .writing { stage.encoder.cancelWriting() }
                DispatchQueue.main.async { self.finish(code == 1 ? 2 : code) }
                return
            }
            stage.picture.markAsFinished()
            stage.audio?.markAsFinished()
            stage.encoder.finishWriting {
                let saved = stage.encoder.status == .completed
                DispatchQueue.main.async { self.finish(saved ? code : 2) }
            }
        }
    }

    private func finish(_ code: Int32) {
        guard Movie.current === self else { return }
        Movie.current = nil
        stopping = true
        report(token,code,0,0)
    }
}

@_cdecl("quishot_start_movie")
public func startMovie(_ token: Int32, _ path: UnsafePointer<CChar>, _ display: UInt32, _ window: UInt32, _ pid: Int32,
                       _ x: Int32, _ y: Int32, _ w: Int32, _ h: Int32, _ mic: Int32, _ inputId: UnsafePointer<CChar>?,
                       _ flags: Int32, _ json: UnsafePointer<CChar>, _ report: @escaping MovieEvent) {
    guard #available(macOS 15.0, *) else { report(token, 6, 0, 0); return }
    let url = URL(fileURLWithPath: String(cString: path))
    let input = inputId.map { String(cString: $0) }
    let tiles = (try? JSONDecoder().decode([[Int]].self,from:Data(String(cString:json).utf8))) ?? []
    let rect = CGRect(x: Int(x), y: Int(y), width: Int(w), height: Int(h))
    DispatchQueue.main.async {
        guard Movie.current == nil else { report(token, 2, 0, 0); return }
        let movie = Movie(token, report)
        Movie.current = movie
        Task { await movie.start(window, pid, rect, mic != 0, input, flags, tiles, url) }
    }
}

@_cdecl("quishot_mark_movie")
public func markMovie(_ token: Int32, _ context: Int, _ receive: @escaping Receive) {
    DispatchQueue.main.async {
        guard #available(macOS 15.0, *), let movie = Movie.current, movie.token == token
            else { receive(context, nil, 0, 6); return }
        movie.mark(context, receive)
    }
}

@_cdecl("quishot_stop_movie")
public func stopMovie(_ token: Int32) {
    DispatchQueue.main.async {
        if #available(macOS 15.0, *), let movie = Movie.current, movie.token == token { movie.stop() }
    }
}
