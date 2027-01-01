using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VoiceDive
{
    internal sealed class ScreenItem
    {
        internal string Name, Role;
        internal Rectangle Bounds;  // Physical client pixels, relative to the top-left of the captured image.
        internal int[] RuntimeId;
        internal int Id;
        internal string State="";
        internal bool Ocr { get { return Role=="OCR"; } }
        internal Point Center { get { return new Point(Bounds.Left+Bounds.Width/2,Bounds.Top+Bounds.Height/2); } }
        internal string Label { get { return Name+(State.Length>0 ? " ("+State+")" : ""); } }
        internal bool Actionable { get { return Role!="Text" && Role!="Image" && !Ocr; } }
    }

    internal sealed class ScreenFrame : IDisposable
    {
        internal readonly Rectangle Area;
        internal readonly List<ScreenItem> Items=new List<ScreenItem>();
        internal readonly IntPtr Window;
        internal readonly int Pid;
        internal readonly string Title;
        internal string OcrLanguage="";
        internal byte[] Jpeg;
        internal byte[] Pixels;
        internal Size ImageSize;
        internal ScreenFrame(Rectangle area,IntPtr window,int pid,string title)
        {
            Area=area; Window=window; Pid=pid; Title=title;
        }
        internal static string Clean(string text)
        {
            return Regex.Replace(text ?? "",@"[\s\p{Cf}\p{Cc}]+"," ").Trim();
        }
        internal static string MatchKey(string text)
        {
            return Regex.Replace(Clean(text),@"\s+","").TrimEnd('。','.','！','!').ToLowerInvariant();
        }
        internal Point PointAt(double x,double y)
        {
            if (!(x>=0 && x<=1000 && y>=0 && y<=1000)) throw new InvalidDataException("視覺座標超出畫面。");
            return new Point(Math.Min(Area.Width-1,(int)(Area.Width*x/1000.0)),
                Math.Min(Area.Height-1,(int)(Area.Height*y/1000.0)));
        }
        internal Point Absolute(Point client)
        {
            if (!new Rectangle(Point.Empty,Area.Size).Contains(client)) throw new InvalidDataException("目標在視窗外。");
            return new Point(checked(client.X+Area.Left),checked(client.Y+Area.Top));
        }
        internal void Add(ScreenItem item)
        {
            item.Name=Clean(item.Name);
            if (item.Name.Length==0 || item.Bounds.Width<2 || item.Bounds.Height<2 ||
                !new Rectangle(Point.Empty,Area.Size).Contains(item.Center)) return;
            if (item.Name.Length>160) item.Name=item.Name.Substring(0,160);
            var key=MatchKey(item.Name);
            if (Items.Any(i=>i.Bounds.Contains(item.Center) && MatchKey(i.Name)==key &&
                (item.Ocr || i.Role==item.Role))) return;
            Items.Add(item);
        }
        internal void Sort()
        {
            Items.Sort((a,b)=>a.Bounds.Y==b.Bounds.Y ? a.Bounds.X.CompareTo(b.Bounds.X) : a.Bounds.Y.CompareTo(b.Bounds.Y));
            for (int i=0;i<Items.Count;i++) Items[i].Id=i+1;
        }
        internal ScreenItem Exact(string text)
        {
            var key=MatchKey(text);
            var hits=Items.Where(i=>MatchKey(i.Name)==key).ToList();
            var controls=hits.Where(i=>i.Actionable).ToList();
            if (controls.Count>0) hits=controls;
            return hits.Count==1 ? hits[0] : null;
        }
        internal string Transcript()
        {
            var seen=new HashSet<string>();
            var lines=Items.Where(i=>seen.Add(MatchKey(i.Name))).Select(i=>i.Label).ToArray();
            if (lines.Length==0) return "找不到可讀文字。可改用「看畫面」詢問支援圖片的模型。";
            string content=String.Join("\r\n",lines);
            if (content.Length>12000) content=content.Substring(0,12000)+"…";
            return content;
        }
        internal ScreenItem[] Candidates(string goal)
        {
            string key=MatchKey(goal);
            return Items.OrderByDescending(i=>key.Contains(MatchKey(i.Name)) && i.Name.Length>=2)
                .ThenByDescending(i=>i.Actionable).ThenBy(i=>i.Id).Take(80).OrderBy(i=>i.Id).ToArray();
        }
        internal void Encode(Bitmap source)
        {
            using(var image=Resize(source,1280))
            using(var buffer=new MemoryStream())
            using(var args=new EncoderParameters(1))
            {
                ImageSize=image.Size;
                Pixels=ReadPixels(image);
                args.Param[0]=new EncoderParameter(Encoder.Quality,75L);
                image.Save(buffer,ImageCodecInfo.GetImageEncoders().First(c=>c.FormatID==ImageFormat.Jpeg.Guid),args);
                if (buffer.Length>1536*1024) throw new InvalidDataException("影像超過傳輸上限。");
                Jpeg=buffer.ToArray();
            }
        }
        internal static Bitmap Resize(Bitmap source,int limit)
        {
            double scale=Math.Min(1.0,limit/(double)Math.Max(source.Width,source.Height));
            var bmp=new Bitmap(Math.Max(1,(int)Math.Round(source.Width*scale)),Math.Max(1,(int)Math.Round(source.Height*scale)),PixelFormat.Format32bppRgb);
            using(var g=Graphics.FromImage(bmp))
            {
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(source,new Rectangle(Point.Empty,bmp.Size),0,0,source.Width,source.Height,GraphicsUnit.Pixel);
            }
            return bmp;
        }
        internal Bitmap Preview(Point? mark=null)
        {
            using(var stream=new MemoryStream(Jpeg,false))
            using(var original=new Bitmap(stream))
            {
                var result=new Bitmap(original);
                if (mark.HasValue)
                {
                    var point=mark.Value;
                    int x=point.X*result.Width/Area.Width, y=point.Y*result.Height/Area.Height;
                    using(var g=Graphics.FromImage(result))
                    using(var dark=new Pen(Color.FromArgb(15,37,60),7))
                    using(var bright=new Pen(Color.FromArgb(255,205,31),4))
                    {
                        g.SmoothingMode=SmoothingMode.AntiAlias;
                        foreach(var pen in new[]{dark,bright})
                        {
                            g.DrawEllipse(pen,x-22,y-22,44,44);
                            g.DrawLine(pen,x-33,y,x-10,y);
                            g.DrawLine(pen,x+10,y,x+33,y);
                            g.DrawLine(pen,x,y-33,x,y-10);
                            g.DrawLine(pen,x,y+10,x,y+33);
                        }
                    }
                }
                return result;
            }
        }
        // Keep a bounded, uncompressed baseline. JPEG chroma artifacts must not look like UI changes.
        static byte[] ReadPixels(Bitmap image)
        {
            var data=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try
            {
                if (data.Stride!=4*image.Width) throw new InvalidDataException("影像格式不相容。");
                var result=new byte[data.Stride*data.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0,result,0,result.Length);
                return result;
            }
            finally { image.UnlockBits(data); }
        }
        internal bool Matches(Bitmap current,Point? mark)
        {
            if (current.Size!=Area.Size) return false;
            using(var b=Resize(current,1280))
            {
                if (b.Size!=ImageSize) return false;
                var pixels=ReadPixels(b);
                try
                {
                    if (mark.HasValue)
                    {
                        int x=mark.Value.X*ImageSize.Width/Area.Width, y=mark.Value.Y*ImageSize.Height/Area.Height;
                        var region=Rectangle.Intersect(new Rectangle(x-28,y-20,56,40),new Rectangle(Point.Empty,ImageSize));
                        if (Different(pixels,region,1)>0.020) return false;
                    }
                    return Different(pixels,new Rectangle(Point.Empty,ImageSize),3)<0.018;
                }
                finally { Array.Clear(pixels,0,pixels.Length); }
            }
        }
        internal bool Unchanged(byte[] previous,Size size)
        {
            return ImageSize==size && Different(previous,new Rectangle(Point.Empty,size),2)<0.00065;
        }
        double Different(byte[] other,Rectangle area,int stride)
        {
            if (other==null || Pixels==null || Pixels.Length!=other.Length) return 1;
            int changed=0,total=0;
            for(int y=area.Top;y<area.Bottom;y+=stride)
                for(int x=area.Left;x<area.Right;x+=stride)
                {
                    int i=(y*ImageSize.Width+x)*4;
                    if (Math.Abs(Pixels[i]-other[i])+Math.Abs(Pixels[i+1]-other[i+1])+Math.Abs(Pixels[i+2]-other[i+2])>68) changed++;
                    total++;
                }
            return total==0 ? 1 : (double)changed/total;
        }
        public void Dispose()
        {
            if (Jpeg!=null) Array.Clear(Jpeg,0,Jpeg.Length);
            if (Pixels!=null) Array.Clear(Pixels,0,Pixels.Length);
            Jpeg=null; Pixels=null; Items.Clear();
        }
    }
}
