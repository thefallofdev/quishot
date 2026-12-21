using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quishot;
using RectI = System.Drawing.Rectangle;

internal static partial class Checks
{
    private const int DemoW = 1920, DemoH = 1080, DemoFps = 30, DemoFrames = 600;

    private static async Task DemoVideo()
    {
        var docsDir = Path.GetFullPath("docs");
        Directory.CreateDirectory(docsDir);
        var mp4Path = Path.Combine(docsDir, "Quishot-Demo.mp4");
        var webpPath = Path.Combine(docsDir, "demo.webp");

        var wallpaper = RenderDemoWallpaper();
        var wordmark = LoadBitmap(Path.GetFullPath("assets/quishot-black.png"));
        var alpine = RenderAlpineScene(1440, 900);

        // Live CaptureBar snapshot (real WPF control, crisp 2x raster).
        var prefs = new Settings { Edit = true, Voice = false, RecordScope = Scope.Window, DemoBackground = true, SmoothPointer = true };
        var bar = new CaptureBar(prefs) { CanCopy = true, Quitting = true };
        await ShowPanel(bar);
        var barShot = SnapshotWindow(bar, 2.0);
        bar.Close();

        // Live QuickMenu snapshots for Scene 2 (Region -> Window) and Scene 8 (Export for agent).
        var menuChoices = QuickMenu.Actions(false);
        var regionIdx = menuChoices.FindIndex(c => c.Action == Command.Region);
        var windowIdx = menuChoices.FindIndex(c => c.Action == Command.Window);
        var exportIdx = menuChoices.FindIndex(c => c.Action == Command.Export);

        var (quickRegionShot, quickRegionPt, quickWindowPt, quickExportPt) = await CaptureQuickMenuStates(menuChoices, regionIdx);
        var (quickWindowShot, _, _, _) = await CaptureQuickMenuStates(menuChoices, windowIdx);
        var (quickExportShot, _, _, _) = await CaptureQuickMenuStates(menuChoices, exportIdx);

        // Live Feedback toast bar snapshot + exact Pin button center.
        var feedback = new Feedback("Screenshot copied", () => { }, () => { }, () => { }, () => { }, () => { });
        await ShowPanel(feedback);
        var pinButtonCenter = FindButtonCenter(feedback, "Pin screenshot");
        var feedbackShot = SnapshotWindow(feedback, 2.0);
        feedback.Close();

        // Live RecordingBar snapshots (00:00, 00:01, 00:02 Mark, 00:02 #1, 00:03).
        var recBars = new Dictionary<string, BitmapSource>
        {
            ["00:00"] = await RenderRecordingBarState("00:00", "Mark", false),
            ["00:01"] = await RenderRecordingBarState("00:01", "Mark", false),
            ["00:02"] = await RenderRecordingBarState("00:02", "Mark", false),
            ["00:02#1"] = await RenderRecordingBarState("00:02", "#1", true),
            ["00:03"] = await RenderRecordingBarState("00:03", "Mark", false),
        };

        // Live Editor window stays open during Scene 4 so real annotations animate frame-by-frame.
        var edit = new Editor(alpine, new RectI(0, 0, 1440, 900));
        await ShowPanel(edit);
        var copySaveCenter = FindButtonCenter(edit, "Copy & save");
        var canvasToEdit = edit.Canvas.TransformToAncestor(edit);
        var boxStart = new Point(265, 215);
        var boxEnd = new Point(545, 365);
        var arrowStart = new Point(620, 620);
        var arrowEnd = new Point(925, 390);

        BitmapSource? editedAlpine = null;
        BitmapSource? editorFinalShot = null;

        // Pre-render the marked frame (sun highlighted with adaptive dark ring) for Scene 8 export card.
        var markedFrame = RenderMarkedFrameCard(alpine);

        var ffmpeg = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] {
            "-y", "-f", "rawvideo", "-vcodec", "rawvideo", "-pix_fmt", "bgra",
            "-s", $"{DemoW}x{DemoH}", "-r", DemoFps.ToString(CultureInfo.InvariantCulture), "-i", "-",
            "-c:v", "libx264", "-preset", "slow", "-crf", "20", "-pix_fmt", "yuv420p",
            "-movflags", "+faststart", mp4Path
        }) ffmpeg.ArgumentList.Add(arg);

        Process? proc = null;
        try
        {
            proc = Process.Start(ffmpeg) ?? throw new InvalidOperationException("Failed to launch ffmpeg");
            var stderrTask = proc.StandardError.ReadToEndAsync();
            var buffer = new byte[DemoW * DemoH * 4];
            var rtb = new RenderTargetBitmap(DemoW, DemoH, 96, 96, PixelFormats.Pbgra32);

            bool boxStarted = false, boxFinished = false;
            bool arrowStarted = false, arrowFinished = false;
            BitmapSource? cachedEditorFrame = null;

            for (int f = 0; f < DemoFrames; f++)
            {
                double t = f / (double)DemoFps;

                // Drive real live WPF Editor annotations during Scene 4 (4.25s - 8.05s).
                if (t >= 4.25 && t < 8.15)
                {
                    if (t >= 4.60 && !boxStarted)
                    {
                        edit.Canvas.Begin(boxStart, MouseButton.Right);
                        boxStarted = true;
                    }
                    if (boxStarted && !boxFinished)
                    {
                        double p = Smooth01((t - 4.60) / 1.05);
                        edit.Canvas.Move(Lerp(boxStart, boxEnd, p));
                        if (t >= 5.65)
                        {
                            edit.Canvas.Move(boxEnd);
                            edit.Canvas.End();
                            boxFinished = true;
                        }
                    }
                    if (t >= 5.95 && !arrowStarted)
                    {
                        edit.Canvas.Tool = Tool.Arrow;
                        edit.Canvas.Begin(arrowStart, MouseButton.Left);
                        arrowStarted = true;
                    }
                    if (arrowStarted && !arrowFinished)
                    {
                        double p = Smooth01((t - 5.95) / 1.05);
                        edit.Canvas.Move(Lerp(arrowStart, arrowEnd, p));
                        if (t >= 7.00)
                        {
                            edit.Canvas.Move(arrowEnd);
                            edit.Canvas.End();
                            arrowFinished = true;
                            editedAlpine = edit.Canvas.Flatten();
                        }
                    }
                    edit.UpdateLayout();
                    cachedEditorFrame = SnapshotWindow(edit, 1.0);
                    if (arrowFinished) editorFinalShot = cachedEditorFrame;
                }

                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                    dc.DrawImage(wallpaper, new Rect(0, 0, DemoW, DemoH));

                    // Scene transitions use crisp 0.22s crossfades on exact story beats.
                    DrawWithFade(dc, t, 0.00, 1.90, 0.00, 0.22, () =>
                        DrawSceneIntro(dc, t, wordmark, barShot));

                    DrawWithFade(dc, t, 1.90, 3.55, 0.22, 0.20, () =>
                        DrawSceneQuickMenu(dc, t, quickRegionShot, quickWindowShot, quickRegionPt, quickWindowPt));

                    DrawWithFade(dc, t, 3.55, 4.25, 0.18, 0.18, () =>
                        DrawSceneWindowPick(dc, t, alpine));

                    DrawWithFade(dc, t, 4.25, 8.05, 0.18, 0.20, () =>
                        DrawSceneEditor(dc, t, cachedEditorFrame ?? editorFinalShot!, canvasToEdit,
                            boxStart, boxEnd, arrowStart, arrowEnd, copySaveCenter, edit.Width, edit.Height));

                    DrawWithFade(dc, t, 8.05, 9.30, 0.20, 0.22, () =>
                        DrawSceneFeedback(dc, t, feedbackShot, pinButtonCenter, feedback.Width, feedback.Height));

                    DrawWithFade(dc, t, 9.30, 11.00, 0.22, 0.22, () =>
                        DrawScenePin(dc, t, editedAlpine ?? alpine));

                    DrawWithFade(dc, t, 11.00, 15.05, 0.22, 0.22, () =>
                        DrawSceneRecord(dc, t, alpine, recBars));

                    DrawWithFade(dc, t, 15.05, 18.00, 0.22, 0.25, () =>
                        DrawSceneExport(dc, t, quickRegionShot, quickExportShot, quickExportPt, markedFrame));

                    DrawWithFade(dc, t, 18.00, 20.00, 0.25, 0.00, () =>
                        DrawSceneOutro(dc, wordmark));
                }

                rtb.Render(visual);
                rtb.CopyPixels(buffer, DemoW * 4, 0);
                await proc.StandardInput.BaseStream.WriteAsync(buffer);
            }
            proc.StandardInput.Close();
            await proc.WaitForExitAsync();
            var err = await stderrTask;
            if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg mp4 encode failed ({proc.ExitCode}):\n{err}");
        }
        finally
        {
            edit.Close();
            proc?.Dispose();
        }
        Console.WriteLine($"OK  {mp4Path} ({new FileInfo(mp4Path).Length:N0} bytes)");

        // Encode 960x540 @ 15fps animated WebP directly from the 1080p master MP4.
        var webpInfo = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] {
            "-y", "-i", mp4Path,
            "-vf", "fps=15,scale=960:540:flags=lanczos",
            "-c:v", "libwebp", "-lossless", "0", "-quality", "76", "-compression_level", "5",
            "-loop", "0", "-an", webpPath
        }) webpInfo.ArgumentList.Add(arg);

        using var webpProc = Process.Start(webpInfo) ?? throw new InvalidOperationException("Failed to launch ffmpeg for webp");
        var webpErr = await webpProc.StandardError.ReadToEndAsync();
        await webpProc.WaitForExitAsync();
        if (webpProc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg webp encode failed ({webpProc.ExitCode}):\n{webpErr}");
        Console.WriteLine($"OK  {webpPath} ({new FileInfo(webpPath).Length:N0} bytes)");
        Console.WriteLine("PASS");
    }

    private static void DrawWithFade(DrawingContext dc, double t, double start, double end, double fadeIn, double fadeOut, Action draw)
    {
        if (t < start - 0.001 || t >= end + fadeOut) return;
        double alpha = 1.0;
        if (fadeIn > 0 && t < start + fadeIn) alpha = Math.Min(alpha, Smooth01((t - start) / fadeIn));
        if (fadeOut > 0 && t >= end) alpha = Math.Min(alpha, 1.0 - Smooth01((t - end) / fadeOut));
        if (alpha <= 0.005) return;
        if (alpha < 0.999) dc.PushOpacity(alpha);
        draw();
        if (alpha < 0.999) dc.Pop();
    }

    // Scene 1: 0.00s - 1.90s — Wordmark + live CaptureBar
    private static void DrawSceneIntro(DrawingContext dc, double t, BitmapSource wordmark, BitmapSource barShot)
    {
        double wmW = 430;
        double wmH = wmW * wordmark.PixelHeight / wordmark.PixelWidth;
        dc.DrawImage(wordmark, new Rect(190, 396, wmW, wmH));
        DrawText(dc, "Screen capture for Windows & Mac", 33, FontWeights.Medium, Color.FromRgb(42, 46, 56), 194, 540);

        double bw = barShot.PixelWidth * 0.96;
        double bh = barShot.PixelHeight * 0.96;
        var barRect = new Rect(885, (DemoH - bh) / 2, bw, bh);
        DrawSoftShadow(dc, barRect, 24, 0.24);
        dc.DrawImage(barShot, barRect);

        // Subtle cursor glide onto the Capture bar.
        double p = Smooth01((t - 0.35) / 1.10);
        var cur = Lerp(new Point(barRect.Left + 150, barRect.Top + 185), new Point(barRect.Left + 118, barRect.Top + 156), p);
        DrawCursor(dc, cur, 0);
    }

    // Scene 2: 1.90s - 3.55s — One shortcut + live QuickMenu
    private static void DrawSceneQuickMenu(DrawingContext dc, double t, BitmapSource regionShot, BitmapSource windowShot,
        Point regionPt, Point windowPt)
    {
        double lt = t - 1.90;
        DrawText(dc, "One shortcut.", 64, FontWeights.SemiBold, Color.FromRgb(17, 21, 28), 265, 405);
        DrawKeycaps(dc, ["Ctrl", "Shift", "3"], 268, 512, pressed: lt is >= 0.08 and <= 0.35);

        double scale = 1.50;
        double mw = regionShot.PixelWidth / 2.0 * scale;
        double mh = regionShot.PixelHeight / 2.0 * scale;
        var rect = new Rect(1165, (DemoH - mh) / 2, mw, mh);
        DrawSoftShadow(dc, rect, 22, 0.26);

        bool onWindow = lt >= 0.52;
        dc.DrawImage(onWindow ? windowShot : regionShot, rect);

        var p0 = new Point(rect.Left + regionPt.X * scale + 54, rect.Top + regionPt.Y * scale);
        var p1 = new Point(rect.Left + windowPt.X * scale + 54, rect.Top + windowPt.Y * scale);
        var cur = Lerp(p0, p1, Smooth01((lt - 0.22) / 0.55));
        double click = ClickPulse(lt, 1.18, 0.32);
        DrawCursor(dc, cur, click);
    }

    // Scene 3: 3.55s - 4.25s — Window hover highlight & click
    private static void DrawSceneWindowPick(DrawingContext dc, double t, BitmapSource alpine)
    {
        double lt = t - 3.55;
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(94, 0, 0, 0)), null, new Rect(0, 0, DemoW, DemoH));
        var winRect = new Rect(336, 152, 1248, 776);
        DrawSoftShadow(dc, winRect, 14, 0.36);
        DrawRoundedImage(dc, alpine, winRect, 12);
        var outline = new Pen(new SolidColorBrush(Color.FromRgb(222, 222, 228)), 3);
        dc.DrawRoundedRectangle(null, outline, winRect, 12, 12);

        // Minimal bottom pill matching Picker.cs
        var pillRect = new Rect((DemoW - 252) / 2, winRect.Bottom - 44, 252, 30);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0, 0, 0)),
            new Pen(new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)), 1), pillRect, 8, 8);
        DrawCenteredText(dc, "Alpine dusk  ·  Esc to cancel", 13.5, FontWeights.Medium, Color.FromRgb(234, 234, 238), pillRect);

        var cur = Lerp(new Point(1190, 410), new Point(985, 590), Smooth01(lt / 0.42));
        DrawCursor(dc, cur, ClickPulse(lt, 0.44, 0.26));
    }

    // Scene 4: 4.25s - 8.05s — Live WPF Editor drawing box & arrow
    private static void DrawSceneEditor(DrawingContext dc, double t, BitmapSource editorShot, GeneralTransform canvasToEdit,
        Point boxStart, Point boxEnd, Point arrowStart, Point arrowEnd, Point copySaveCenter, double editW, double editH)
    {
        double scale = Math.Min((DemoW - 140) / editW, (DemoH - 80) / editH);
        double dw = editW * scale, dh = editH * scale;
        var rect = new Rect((DemoW - dw) / 2, (DemoH - dh) / 2, dw, dh);
        DrawSoftShadow(dc, rect, 18, 0.32);
        dc.DrawImage(editorShot, rect);

        Point MapImg(Point imgPt)
        {
            var ePt = canvasToEdit.Transform(imgPt);
            return new Point(rect.Left + ePt.X * scale, rect.Top + ePt.Y * scale);
        }

        Point b0 = MapImg(boxStart), b1 = MapImg(boxEnd);
        Point a0 = MapImg(arrowStart), a1 = MapImg(arrowEnd);
        Point savePt = new(rect.Left + copySaveCenter.X * scale, rect.Top + copySaveCenter.Y * scale);

        Point cur;
        double click = 0;
        if (t < 4.60)
            cur = Lerp(new Point(985, 590), b0, Smooth01((t - 4.25) / 0.35));
        else if (t < 5.65)
            cur = Lerp(b0, b1, Smooth01((t - 4.60) / 1.05));
        else if (t < 5.95)
            cur = Lerp(b1, a0, Smooth01((t - 5.65) / 0.30));
        else if (t < 7.00)
            cur = Lerp(a0, a1, Smooth01((t - 5.95) / 1.05));
        else if (t < 7.58)
            cur = Lerp(a1, savePt, Smooth01((t - 7.00) / 0.55));
        else
        {
            cur = savePt;
            click = ClickPulse(t, 7.60, 0.32);
        }
        DrawCursor(dc, cur, click);
    }

    // Scene 5: 8.05s - 9.30s — Live Feedback toast bar + click Pin
    private static void DrawSceneFeedback(DrawingContext dc, double t, BitmapSource feedbackShot,
        Point pinCenter, double fbW, double fbH)
    {
        double lt = t - 8.05;
        double scale = 2.15;
        double dw = fbW * scale, dh = fbH * scale;
        var rect = new Rect((DemoW - dw) / 2, (DemoH - dh) / 2, dw, dh);
        DrawSoftShadow(dc, rect, 22, 0.28);
        dc.DrawImage(feedbackShot, rect);

        var target = new Point(rect.Left + pinCenter.X * scale, rect.Top + pinCenter.Y * scale);
        var start = new Point(target.X - 115, target.Y + 72);
        var cur = Lerp(start, target, Smooth01((lt - 0.15) / 0.55));
        DrawCursor(dc, cur, ClickPulse(lt, 0.80, 0.32));
    }

    // Scene 6: 9.30s - 11.00s — Pin it. Keep it in view.
    private static void DrawScenePin(DrawingContext dc, double t, BitmapSource editedAlpine)
    {
        double lt = t - 9.30;
        DrawText(dc, "Pin it.", 68, FontWeights.SemiBold, Color.FromRgb(17, 21, 28), 235, 430);
        DrawText(dc, "Keep it in view.", 35, FontWeights.Regular, Color.FromRgb(58, 63, 74), 238, 524);

        double move = Smooth01((lt - 0.25) / 0.95);
        double w = Lerp(760, 835, move);
        double h = w * 900.0 / 1440.0;
        double x = Lerp(840, 790, move);
        double y = Lerp(295, 268, move);
        var rect = new Rect(x, y, w, h);
        DrawSoftShadow(dc, rect, 14, 0.32);
        DrawRoundedImage(dc, editedAlpine, rect, 12);
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.5), rect, 12, 12);

        var cur = new Point(rect.Left + rect.Width * 0.58, rect.Top + rect.Height * 0.56);
        DrawCursor(dc, cur, ClickPulse(lt, 0.18, 0.30));
    }

    // Scene 7: 11.00s - 15.05s — Record with a smooth pointer & Mark a moment
    private static void DrawSceneRecord(DrawingContext dc, double t, BitmapSource alpine, Dictionary<string, BitmapSource> recBars)
    {
        double lt = t - 11.00;
        bool markPhase = lt >= 1.95;

        // Heading crossfade between the two recording beats.
        if (!markPhase)
        {
            double fade = lt > 1.70 ? 1.0 - Smooth01((lt - 1.70) / 0.25) : 1.0;
            dc.PushOpacity(fade);
            DrawCenteredText(dc, "Record with a smooth pointer.", 48, FontWeights.SemiBold,
                Color.FromRgb(17, 21, 28), new Rect(0, 64, DemoW, 68));
            dc.Pop();
        }
        else
        {
            double fade = Smooth01((lt - 1.95) / 0.25);
            dc.PushOpacity(fade);
            DrawCenteredText(dc, "Mark a moment.", 48, FontWeights.SemiBold,
                Color.FromRgb(17, 21, 28), new Rect(0, 64, DemoW, 68));
            dc.Pop();
        }

        // Framed recording window.
        var winRect = new Rect((DemoW - 1072) / 2, 162, 1072, 670);
        DrawSoftShadow(dc, winRect, 14, 0.30);
        DrawRoundedImage(dc, alpine, winRect, 12);
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), 1.5), winRect, 12, 12);

        // Adaptive monochrome pointer halo gliding smoothly across dark trees -> bright sky -> sun -> lake.
        var (pt, onLightBg) = SamplePointerPath(winRect, lt);
        double markFlash = ClickPulse(lt, 2.55, 0.40);
        DrawAdaptiveHalo(dc, pt, onLightBg, markFlash);

        // Live RecordingBar centered below (shifts left smoothly when Ctrl Shift 8 appears).
        string barKey = lt < 1.0 ? "00:00"
            : lt < 2.0 ? "00:01"
            : lt < 2.55 ? "00:02"
            : lt < 3.45 ? "00:02#1"
            : "00:03";
        var barShot = recBars[barKey];
        double scale = 1.66;
        double bw = barShot.PixelWidth / 2.0 * scale;
        double bh = barShot.PixelHeight / 2.0 * scale;
        double shift = markPhase ? Smooth01((lt - 1.95) / 0.30) * 165 : 0;
        var barRect = new Rect((DemoW - bw) / 2 - shift, 878, bw, bh);
        DrawSoftShadow(dc, barRect, 20, 0.26);
        dc.DrawImage(barShot, barRect);

        if (markPhase)
        {
            double keyAlpha = Smooth01((lt - 2.00) / 0.25);
            dc.PushOpacity(keyAlpha);
            DrawKeycaps(dc, ["Ctrl", "Shift", "8"], barRect.Right + 26, barRect.Top + (bh - 66) / 2,
                pressed: lt is >= 2.52 and <= 2.82, compact: true);
            dc.Pop();
        }
    }

    // Scene 8: 15.05s - 18.00s — Export for agent (QuickMenu -> marked frame card)
    private static void DrawSceneExport(DrawingContext dc, double t, BitmapSource quickIdle, BitmapSource quickExport,
        Point exportPt, BitmapSource markedFrame)
    {
        double lt = t - 15.05;
        DrawText(dc, "Export for agent", 60, FontWeights.SemiBold, Color.FromRgb(17, 21, 28), 235, 405);
        DrawText(dc, "One ZIP with the video,\nframes and timestamps.", 32, FontWeights.Regular,
            Color.FromRgb(54, 59, 70), 238, 498);

        double swap = Smooth01((lt - 1.25) / 0.40);
        if (swap < 0.995)
        {
            dc.PushOpacity(1.0 - swap);
            double scale = 1.50;
            double mw = quickExport.PixelWidth / 2.0 * scale;
            double mh = quickExport.PixelHeight / 2.0 * scale;
            var rect = new Rect(1165, (DemoH - mh) / 2, mw, mh);
            DrawSoftShadow(dc, rect, 22, 0.26);
            bool hovered = lt >= 0.35;
            dc.DrawImage(hovered ? quickExport : quickIdle, rect);

            var target = new Point(rect.Left + exportPt.X * scale + 54, rect.Top + exportPt.Y * scale);
            var start = new Point(target.X - 35, target.Y - 110);
            var cur = Lerp(start, target, Smooth01((lt - 0.12) / 0.48));
            DrawCursor(dc, cur, ClickPulse(lt, 0.92, 0.32));
            dc.Pop();
        }

        if (swap > 0.005)
        {
            dc.PushOpacity(swap);
            double cardW = 680, cardH = cardW * 900.0 / 1440.0;
            double scaleIn = Lerp(0.95, 1.0, swap);
            double w = cardW * scaleIn, h = cardH * scaleIn;
            var rect = new Rect(1000 + (cardW - w) / 2, 295 + (cardH - h) / 2, w, h);
            DrawSoftShadow(dc, rect, 14, 0.30);
            DrawRoundedImage(dc, markedFrame, rect, 12);
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), 1.5), rect, 12, 12);
            DrawCenteredText(dc, "00:02.152", 30, FontWeights.SemiBold, Color.FromRgb(26, 30, 38),
                new Rect(rect.Left, rect.Bottom + 24, rect.Width, 42), tabular: true);
            dc.Pop();
        }
    }

    // Scene 9: 18.00s - 20.00s — Outro
    private static void DrawSceneOutro(DrawingContext dc, BitmapSource wordmark)
    {
        double wmW = 470;
        double wmH = wmW * wordmark.PixelHeight / wordmark.PixelWidth;
        dc.DrawImage(wordmark, new Rect((DemoW - wmW) / 2, 340, wmW, wmH));
        DrawCenteredText(dc, "Free and open source for Windows & macOS", 32, FontWeights.Medium,
            Color.FromRgb(46, 51, 61), new Rect(0, 526, DemoW, 46));
        DrawCenteredText(dc, "github.com/thefallofdev/quishot", 29, FontWeights.SemiBold,
            Color.FromRgb(17, 21, 28), new Rect(0, 590, DemoW, 44));
    }

    private static (Point Pos, bool OnLightBackground) SamplePointerPath(Rect win, double lt)
    {
        // Waypoints in normalized window coords (0..1): dark forest -> birds -> bright sun -> lake
        var p0 = new Point(0.16, 0.78); // dark pines (light ring)
        var p1 = new Point(0.32, 0.28); // bright sky over birds (dark ring)
        var p2 = new Point(0.68, 0.30); // bright sun (dark ring, marked!)
        var p3 = new Point(0.55, 0.74); // dark mountain / lake (light ring)

        Point n;
        if (lt < 1.35)
            n = QuadBezier(p0, new Point(0.14, 0.42), p1, Smooth01(lt / 1.35));
        else if (lt < 2.45)
            n = QuadBezier(p1, new Point(0.50, 0.16), p2, Smooth01((lt - 1.35) / 1.10));
        else if (lt < 2.95)
            n = p2;
        else
            n = QuadBezier(p2, new Point(0.70, 0.60), p3, Smooth01((lt - 2.95) / 0.95));

        bool lightBg = n.Y < 0.56;
        return (new Point(win.Left + n.X * win.Width, win.Top + n.Y * win.Height), lightBg);
    }

    private static void DrawAdaptiveHalo(DrawingContext dc, Point center, bool onLightBg, double markFlash)
    {
        // Monochrome adaptive pointer halo matching PointerHalo.cs (#141418 on light, #F3F3F5 on dark).
        var ringColor = onLightBg ? Color.FromRgb(20, 20, 24) : Color.FromRgb(243, 243, 245);
        var edgeColor = onLightBg ? Color.FromArgb(215, 255, 255, 255) : Color.FromArgb(200, 14, 14, 18);
        double r = 20 + markFlash * 10;

        if (markFlash > 0.01)
        {
            byte a = (byte)Math.Clamp((1 - markFlash) * 145, 0, 255);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(a, 255, 119, 122)), null, center, r + 8, r + 8);
        }

        dc.DrawEllipse(null, new Pen(new SolidColorBrush(edgeColor), 7.5), center, r, r);
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(ringColor), 4.0), center, r, r);

        // Crisp pointer arrow inside the ring.
        DrawCursor(dc, center, 0, scale: 0.85);
    }

    private static void DrawCursor(DrawingContext dc, Point tip, double clickPulse, double scale = 1.0)
    {
        if (clickPulse > 0.01)
        {
            double r = 10 + clickPulse * 24;
            byte fillA = (byte)Math.Clamp((1 - clickPulse) * 95, 0, 255);
            byte strokeA = (byte)Math.Clamp((1 - clickPulse) * 210, 0, 255);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(fillA, 255, 255, 255)),
                new Pen(new SolidColorBrush(Color.FromArgb(strokeA, 20, 20, 24)), 2), tip, r, r);
        }

        var arrow = Geometry.Parse("M 0,0 L 0,24 L 6.2,18.6 L 10.6,27.5 L 14.3,25.7 L 9.8,16.8 L 17.6,16.8 Z");
        dc.PushTransform(new TranslateTransform(tip.X, tip.Y));
        if (Math.Abs(scale - 1.0) > 0.001) dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(16, 16, 20)),
            new Pen(Brushes.White, 2.2) { LineJoin = PenLineJoin.Round }, arrow);
        if (Math.Abs(scale - 1.0) > 0.001) dc.Pop();
        dc.Pop();
    }

    private static void DrawKeycaps(DrawingContext dc, string[] labels, double x, double y, bool pressed, bool compact = false)
    {
        double h = compact ? 66 : 78;
        double padX = compact ? 22 : 28;
        double gap = compact ? 14 : 16;
        double fontSize = compact ? 24 : 28;
        double dy = pressed ? 3 : 0;

        foreach (var label in labels)
        {
            var ft = MakeText(label, fontSize, FontWeights.SemiBold, Color.FromRgb(17, 21, 28));
            double w = Math.Max(h, ft.Width + padX * 2);
            var rect = new Rect(x, y + dy, w, h);
            if (!pressed)
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(40, 17, 21, 28)), null,
                    new Rect(x, y + 4, w, h), 12, 12);
            }
            dc.DrawRoundedRectangle(
                new SolidColorBrush(pressed ? Color.FromRgb(226, 229, 236) : Color.FromRgb(249, 250, 252)),
                new Pen(new SolidColorBrush(Color.FromRgb(186, 192, 206)), 1.5),
                rect, 12, 12);
            dc.DrawText(ft, new Point(rect.Left + (w - ft.Width) / 2, rect.Top + (h - ft.Height) / 2 - 1));
            x += w + gap;
        }
    }

    private static void DrawSoftShadow(DrawingContext dc, Rect rect, double radius, double opacity)
    {
        for (int i = 3; i >= 1; i--)
        {
            double spread = i * 8;
            byte a = (byte)Math.Clamp(opacity * 255 / (i + 1.2), 4, 80);
            var r = new Rect(rect.Left - spread * 0.5, rect.Top + i * 6, rect.Width + spread, rect.Height + spread * 0.6);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(a, 8, 10, 16)), null, r, radius + spread * 0.35, radius + spread * 0.35);
        }
    }

    private static void DrawRoundedImage(DrawingContext dc, BitmapSource img, Rect rect, double radius)
    {
        dc.PushClip(new RectangleGeometry(rect, radius, radius));
        dc.DrawImage(img, rect);
        dc.Pop();
    }

    private static FormattedText MakeText(string text, double size, FontWeight weight, Color color, bool tabular = false)
    {
        var tf = new Typeface(UI.UiFont, FontStyles.Normal, weight, FontStretches.Normal);
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            tf, size, new SolidColorBrush(color), 1.0);
        if (tabular) ft.SetFontFamily(UI.UiFont);
        return ft;
    }

    private static void DrawText(DrawingContext dc, string text, double size, FontWeight weight, Color color, double x, double y) =>
        dc.DrawText(MakeText(text, size, weight, color), new Point(x, y));

    private static void DrawCenteredText(DrawingContext dc, string text, double size, FontWeight weight, Color color, Rect box, bool tabular = false)
    {
        var ft = MakeText(text, size, weight, color, tabular);
        dc.DrawText(ft, new Point(box.Left + (box.Width - ft.Width) / 2, box.Top + (box.Height - ft.Height) / 2));
    }

    private static async Task<(BitmapSource Shot, Point RegionPt, Point WindowPt, Point ExportPt)> CaptureQuickMenuStates(List<Choice> choices, int selectedIndex)
    {
        var menu = new QuickMenu(choices, selectedIndex);
        await ShowPanel(menu);
        var regionPt = FindMenuChoiceCenter(menu, "Region");
        var windowPt = FindMenuChoiceCenter(menu, "Window");
        var exportPt = FindMenuChoiceCenter(menu, "Export for agent");
        var shot = SnapshotWindow(menu, 2.0);
        menu.Close();
        return (shot, regionPt, windowPt, exportPt);
    }

    private static Point FindMenuChoiceCenter(Window window, string labelText)
    {
        foreach (var text in Descendants(window).OfType<TextBlock>())
        {
            if (text.Text == labelText)
            {
                var p = text.TransformToAncestor(window).Transform(new Point(text.ActualWidth * 0.5, text.ActualHeight * 0.5));
                return new Point(window.Width * 0.5, p.Y);
            }
        }
        return new Point(window.Width * 0.5, window.Height * 0.25);
    }

    private static Point FindButtonCenter(Window window, string tooltipOrText)
    {
        foreach (var b in Descendants(window).OfType<Button>())
        {
            var tip = b.ToolTip?.ToString() ?? "";
            var txt = b.Content as string ?? string.Join(" ", Descendants(b).OfType<TextBlock>().Select(t => t.Text));
            if (tip.Contains(tooltipOrText, StringComparison.OrdinalIgnoreCase) ||
                txt.Contains(tooltipOrText, StringComparison.OrdinalIgnoreCase))
                return b.TransformToAncestor(window).Transform(new Point(b.ActualWidth * 0.5, b.ActualHeight * 0.5));
        }
        return new Point(window.Width * 0.5, window.Height * 0.5);
    }

    private static async Task<BitmapSource> RenderRecordingBarState(string elapsedText, string markText, bool markedAccent)
    {
        var bar = new DemoRecordingPill(elapsedText, markText, markedAccent);
        await ShowPanel(bar);
        var shot = SnapshotWindow(bar, 2.0);
        bar.Close();
        return shot;
    }

    private sealed class DemoRecordingPill : PanelWindow
    {
        public DemoRecordingPill(string elapsedText, string markText, bool markedAccent)
            : base("Recording", 237, 54, ThemeTokens.RadiusCompact)
        {
            ShowActivated = false;
            var time = UI.Label(elapsedText, 13.5, UI.White, bold: true, tabular: true);
            var mark = UI.Label(markText, 12.5, markedAccent ? UI.White : UI.Text, bold: markedAccent, tabular: true);
            if (!markedAccent) mark.FontWeight = FontWeights.Medium;
            var counter = UI.Row(new Border { Background = UI.Coral, Width = 8, Height = 8, CornerRadius = new CornerRadius(4) }, UI.Gap(8), time);
            counter.Width = 75;
            var marker = UI.Button(UI.Row(UI.Icon("mark", 14, markedAccent ? UI.White : UI.IconColor), UI.Gap(5), mark), "Mark", () => { }, 77);
            marker.Background = markedAccent ? UI.Active : UI.SelectedTile;
            marker.BorderBrush = UI.Hairline;
            marker.Height = 34;
            var finish = UI.Button(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2.5), Background = UI.Ink },
                "Stop", () => { }, 34, true);
            finish.Height = 34;
            finish.Padding = new Thickness(2);
            var group = UI.Row(counter, UI.Gap(7), marker, UI.Gap(9), finish);
            group.HorizontalAlignment = HorizontalAlignment.Center;
            Body.Child = group;
        }
    }

    private static BitmapSource SnapshotWindow(Window window, double scale)
    {
        window.UpdateLayout();
        int pw = Math.Max(1, (int)Math.Round(window.Width * scale));
        int ph = Math.Max(1, (int)Math.Round(window.Height * scale));
        var visual = new DrawingVisual();
        VisualBrush brush;
        using (var dc = visual.RenderOpen())
        {
            brush = new VisualBrush(window)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, window.Width, window.Height),
                Stretch = Stretch.Fill
            };
            dc.DrawRectangle(brush, null, new Rect(0, 0, window.Width, window.Height));
        }
        var bmp = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(visual);
        brush.Visual = null;
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource RenderDemoWallpaper()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(DemoW / 960.0, DemoH / 600.0));
            DemoBackdrop.Wallpaper(dc);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(DemoW, DemoH, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource RenderMarkedFrameCard(BitmapSource alpine)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(alpine, new Rect(0, 0, alpine.PixelWidth, alpine.PixelHeight));
            var sunCenter = new Point(alpine.PixelWidth * 0.68, alpine.PixelHeight * 0.30);
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), 9), sunCenter, 26, 26);
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(20, 20, 24)), 5), sunCenter, 26, 26);
        }
        var bmp = new RenderTargetBitmap(alpine.PixelWidth, alpine.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource RenderAlpineScene(int w, int h)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Warm twilight sky gradient with bright sun, birds, layered alpine ridges, lake, and pine trees.
            var sky = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(94, 83, 146), 0.0),
                    new(Color.FromRgb(176, 134, 168), 0.38),
                    new(Color.FromRgb(245, 184, 152), 0.72),
                    new(Color.FromRgb(249, 208, 174), 1.0),
                },
                new Point(0.15, 0.0), new Point(0.85, 0.85));
            dc.DrawRectangle(sky, null, new Rect(0, 0, w, h));

            // Soft sun halo + crisp sun disc
            var sunCenter = new Point(w * 0.68, h * 0.30);
            var glow = new RadialGradientBrush(Color.FromArgb(140, 255, 242, 208), Color.FromArgb(0, 255, 232, 188));
            dc.DrawEllipse(glow, null, sunCenter, w * 0.16, w * 0.16);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 244, 212)), null, sunCenter, w * 0.072, w * 0.072);

            // Soaring birds silhouette (target of the editor box)
            var birdPen = new Pen(new SolidColorBrush(Color.FromRgb(56, 46, 86)), 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            foreach (var (bx, by, bs) in new[] { (315.0, 252.0, 26.0), (382.0, 238.0, 22.0), (446.0, 278.0, 24.0), (354.0, 312.0, 20.0), (492.0, 256.0, 18.0) })
            {
                var g = Geometry.Parse(string.Format(CultureInfo.InvariantCulture,
                    "M {0},{1} Q {2},{3} {4},{5} Q {6},{7} {8},{9}",
                    bx - bs, by + bs * 0.12, bx - bs * 0.45, by - bs * 0.38, bx, by + bs * 0.05,
                    bx + bs * 0.45, by - bs * 0.38, bx + bs, by + bs * 0.12));
                dc.DrawGeometry(null, birdPen, g);
            }

            // Layered alpine ridges (scaled cleanly to 1440x900)
            dc.PushTransform(new ScaleTransform(w / 800.0, h / 500.0));
            foreach (var (shape, color) in new[]
            {
                ("M0,262 L112,196 226,248 310,192 465,296 635,205 800,240 800,500 0,500Z", "#B985A8"),
                ("M0,295 L146,246 292,298 444,244 610,308 800,242 800,500 0,500Z", "#875D90"),
                ("M0,335 Q180,305 380,362 Q580,318 800,348 L800,500 0,500Z", "#554576"),
            })
            {
                dc.DrawGeometry((Brush)new BrushConverter().ConvertFromString(color)!, null, Geometry.Parse(shape));
            }

            // Calm twilight lake reflection band
            var lake = new LinearGradientBrush(Color.FromRgb(236, 174, 152), Color.FromRgb(94, 72, 122), 90);
            dc.DrawGeometry(lake, null, Geometry.Parse("M110,378 Q390,356 690,382 Q520,425 220,426 Z"));
            var shimmer = new SolidColorBrush(Color.FromArgb(145, 255, 236, 200));
            for (int i = 0; i < 6; i++)
                dc.DrawRoundedRectangle(shimmer, null, new Rect(460 - i * 16, 376 + i * 8, 120 - i * 14, 2.4), 1, 1);

            // Foreground ridges with crisp dark pine silhouettes (high contrast for light pointer ring!)
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(38, 34, 66)), null,
                Geometry.Parse("M0,342 Q220,392 430,442 Q630,385 800,346 L800,500 0,500Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(24, 23, 48)), null,
                Geometry.Parse("M0,382 Q280,455 540,428 Q690,410 800,425 L800,500 0,500Z"));

            var pineBrush = new SolidColorBrush(Color.FromRgb(22, 20, 44));
            for (int i = 0; i < 46; i++)
            {
                double px = i * 18.0 + (i % 3) * 3.5;
                double distCenter = Math.Abs(px - 420) / 420.0;
                double baseY = 448 - distCenter * 78 + Math.Sin(i * 1.7) * 8;
                double treeH = 38 + (i % 5) * 10 + distCenter * 24;
                double treeW = 9 + (i % 3) * 3;
                var tree = Geometry.Parse(string.Format(CultureInfo.InvariantCulture,
                    "M {0},{1} L {2},{3} L {4},{3} Z",
                    px, baseY - treeH, px - treeW, baseY + 14, px + treeW));
                dc.DrawGeometry(pineBrush, null, tree);
            }
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource LoadBitmap(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static double Smooth01(double x)
    {
        double c = Math.Clamp(x, 0, 1);
        return c * c * (3 - 2 * c);
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static Point Lerp(Point a, Point b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    private static Point QuadBezier(Point a, Point ctrl, Point b, double t)
    {
        double u = 1 - t;
        return new(u * u * a.X + 2 * u * t * ctrl.X + t * t * b.X,
                   u * u * a.Y + 2 * u * t * ctrl.Y + t * t * b.Y);
    }

    private static double ClickPulse(double t, double at, double duration) =>
        t < at || t > at + duration ? 0 : (t - at) / duration;
}
