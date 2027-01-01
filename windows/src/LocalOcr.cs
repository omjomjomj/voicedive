using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Rectangle=System.Drawing.Rectangle;

namespace VoiceDive
{
    internal static class LocalOcr
    {
        // Use the language components installed with Windows. No OCR service, files or external packages.
        internal static void Read(ScreenFrame frame,Bitmap source,CancellationToken token)
        {
            var languages=OcrEngine.AvailableRecognizerLanguages;
            var preferred=languages.FirstOrDefault(l=>l.LanguageTag.StartsWith("zh-Hant",StringComparison.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault(l=>l.LanguageTag.StartsWith("zh-TW",StringComparison.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault(l=>l.LanguageTag.StartsWith("en-",StringComparison.OrdinalIgnoreCase));
            var engine=preferred==null ? OcrEngine.TryCreateFromUserProfileLanguages() : OcrEngine.TryCreateFromLanguage(preferred);
            if (engine==null) return;
            int limit=Math.Min((int)OcrEngine.MaxImageDimension,2400);
            using(var bmp=ScreenFrame.Resize(source,limit))
            using(var writer=new DataWriter())
            {
                var data=bmp.LockBits(new Rectangle(0,0,bmp.Width,bmp.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                try
                {
                    if (data.Stride!=4*bmp.Width) throw new InvalidDataException("OCR 影像格式不相容。");
                    var bytes=new byte[data.Stride*data.Height];
                    try
                    {
                        Marshal.Copy(data.Scan0,bytes,0,bytes.Length);
                        writer.WriteBytes(bytes);
                    }
                    finally { Array.Clear(bytes,0,bytes.Length); }
                }
                finally { bmp.UnlockBits(data); }
                token.ThrowIfCancellationRequested();
                using(var software=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,bmp.Width,bmp.Height,BitmapAlphaMode.Ignore))
                {
                    var operation=engine.RecognizeAsync(software);
                    try
                    {
                        while(operation.Status==AsyncStatus.Started)
                        {
                            if (token.IsCancellationRequested) { operation.Cancel(); token.ThrowIfCancellationRequested(); }
                            Thread.Sleep(12);
                        }
                        token.ThrowIfCancellationRequested();
                        var result=operation.GetResults();
                        frame.OcrLanguage=engine.RecognizerLanguage.LanguageTag;
                        double sx=source.Width/(double)bmp.Width, sy=source.Height/(double)bmp.Height;
                        foreach(var line in result.Lines)
                        {
                            token.ThrowIfCancellationRequested();
                            if (line.Words.Count==0) continue;
                            string text=System.Text.RegularExpressions.Regex.Replace(ScreenFrame.Clean(line.Text),
                                @"(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])","");
                            if (ScreenSafety.Secret(text)) throw new InvalidDataException("畫面可能含有機密資訊，已停止辨識。");
                            var boxes=line.Words.Select(w=>w.BoundingRect).ToList();
                            var r=Rectangle.FromLTRB((int)(boxes.Min(b=>b.Left)*sx),(int)(boxes.Min(b=>b.Top)*sy),
                                (int)Math.Ceiling(boxes.Max(b=>b.Right)*sx),(int)Math.Ceiling(boxes.Max(b=>b.Bottom)*sy));
                            frame.Add(new ScreenItem { Name=text,Role="OCR",Bounds=r });
                        }
                    }
                    finally { if (operation.Status!=AsyncStatus.Started) operation.Close(); }
                }
            }
        }
    }
}
